using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EpmLaunchpad.Models;
using EpmLaunchpad.Services;

namespace EpmLaunchpad.Views;

/// <summary>Base for workspace documents: knows its host window and can close itself.</summary>
public abstract class EditorBase : UserControl
{
    protected readonly MainWindow Host;
    public string DocKey { get; protected set; } = "";
    protected EditorBase(MainWindow host) { Host = host; }
    protected void CloseMe() => Host.CloseDoc(DocKey);
    protected static void Save() => App.Current.SaveSettings();
}

// =====================================================================================
// Environment
// =====================================================================================
public sealed class EnvironmentEditor : EditorBase
{
    private readonly EpmEnvironment _env;
    private bool _isNew;
    private readonly TextBox _name = new(), _url = new(), _user = new(), _server = new(), _svPath = new(), _hostMatch = new();
    private readonly PasswordBox _pwd = new();
    private readonly TextBlock _pwdHint;
    private readonly ComboBox _app = new() { IsEditable = true }, _cube = new() { IsEditable = true };
    private readonly TextBlock _metaInfo;

    public EnvironmentEditor(MainWindow host, EpmEnvironment env, bool isNew) : base(host)
    {
        _env = env;
        _isNew = isNew;
        DocKey = "env:" + env.Id;

        _name.Text = env.Name;
        _url.Text = env.BaseUrl;
        _user.Text = env.Username;
        _server.Text = env.ServerName;
        _svPath.Text = env.SmartViewPath;
        _hostMatch.Text = env.HostMatch;

        bool hasPwd = !isNew && CredentialStore.Exists(env.CredentialTarget);
        _pwdHint = Ui.Hint(hasPwd
            ? "A password is saved in Windows Credential Manager. Leave this blank to keep it."
            : "Saved in Windows Credential Manager, never in a file.");
        _metaInfo = Ui.Hint("");
        FillAppCombos();
        _app.SelectionChanged += (_, _) => FillCubes((_app.SelectedItem as string) ?? _app.Text);
        _app.LostFocus += (_, _) => FillCubes(_app.Text);

        var advanced = new Expander
        {
            Header = new TextBlock { Text = "Advanced", Foreground = Ui.B("MutedBrush") },
            Foreground = Ui.B("TextBrush"),
            Margin = new Thickness(0, 14, 0, 0),
            Content = Ui.Stack(
                Ui.Label("Smart View server name (optional)"), _server,
                Ui.Hint("Used in the URL|server|app|cube connection. Leave blank to try the host name and 'Planning'. If Smart View's panel shows a different server for this pod, put it here."),
                Ui.Label("Smart View path"), _svPath,
                Ui.Hint("/HyperionPlanning/SmartView for Planning, FCCS, EPCM, Tax Reporting. /aps/SmartView for Essbase-based PCM."),
                Ui.Label("Browser host match"), _hostMatch,
                Ui.Hint("Comma separated hosts that mean 'this environment', wildcards allowed, for example acme-test.epm.*.oraclecloud.com. Blank = the host of the URL above."))
        };

        var form = Ui.Stack(
            Ui.H1(isNew ? "New environment" : env.Name),
            Ui.Hint("One EPM Cloud pod, such as Dev, Test or Prod."),
            Ui.Card(Ui.Stack(
                Ui.TwoColumns(
                    Ui.Stack(Ui.Label("Display name"), _name),
                    Ui.Stack(Ui.Label("User name"), _user)),
                Ui.Label("EPM URL"), _url,
                Ui.Hint("Paste any address from your EPM browser tab. Only https://host is kept."),
                Ui.Label("Password"), _pwd, _pwdHint,
                advanced)),
            Ui.Card(Ui.Stack(
                Ui.H2("Quick launch defaults"),
                Ui.TwoColumns(
                    Ui.Stack(Ui.Label("Application"), _app),
                    Ui.Stack(Ui.Label("Cube"), _cube)),
                _metaInfo,
                Ui.Row(Ui.Btn("Test connection and load apps", () => _ = TestAsync(), glyph: "\uE895")))),
            Ui.Row(
                Ui.Btn("Save", SaveClicked, "AccentButton", "\uE74E"),
                Ui.Btn("Launch ad hoc", () => { if (SaveCore()) App.Current.QuickLaunch(new LaunchSpec { EnvId = _env.Id, Explicit = true }); }, glyph: "\uE768"),
                Ui.Btn("Delete", DeleteClicked, "DangerButton", "\uE74D")));

        Content = Ui.Page(form);
        UpdateMetaInfo();
    }

    private void FillAppCombos()
    {
        _app.ItemsSource = _env.Apps.Select(a => a.Name).ToList();
        _app.Text = _env.DefaultApp ?? "";
        FillCubes(_env.DefaultApp);
        _cube.Text = _env.DefaultCube ?? "";
    }

    private void FillCubes(string? app)
    {
        var keep = _cube.Text;
        _cube.ItemsSource = _env.FindApp(app)?.Cubes.Select(c => c.Name).ToList() ?? new List<string>();
        _cube.Text = keep;
    }

    private void UpdateMetaInfo()
    {
        _metaInfo.Text = _env.MetadataRefreshed is { } t
            ? $"{_env.Apps.Count} application(s), {_env.Apps.Sum(a => a.Cubes.Count)} cube(s), loaded {t:g}."
            : "Apps and cubes are not loaded yet. You can type them, or use Test connection.";
    }

    private bool SaveCore()
    {
        var url = EpmEnvironment.NormalizeBaseUrl(_url.Text);
        if (string.IsNullOrWhiteSpace(_name.Text) || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(_user.Text))
        {
            Ui.Info("Name, EPM URL and user name are required.");
            return false;
        }
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            Log.Warn("The URL is not https. EPM Cloud always uses https.");

        _env.Name = _name.Text.Trim();
        _env.BaseUrl = url;
        _env.Username = _user.Text.Trim();
        _env.ServerName = _server.Text.Trim();
        _env.SmartViewPath = string.IsNullOrWhiteSpace(_svPath.Text) ? "/HyperionPlanning/SmartView" : _svPath.Text.Trim();
        _env.HostMatch = _hostMatch.Text.Trim();
        _env.DefaultApp = string.IsNullOrWhiteSpace(_app.Text) ? null : _app.Text.Trim();
        _env.DefaultCube = string.IsNullOrWhiteSpace(_cube.Text) ? null : _cube.Text.Trim();
        _url.Text = url;

        if (_pwd.Password.Length > 0)
        {
            try
            {
                CredentialStore.Save(_env.CredentialTarget, _env.Username, _pwd.Password);
                _pwd.Clear();
                _pwdHint.Text = "A password is saved in Windows Credential Manager. Leave this blank to keep it.";
            }
            catch (Exception ex) { Ui.Info(ex.Message); return false; }
        }

        var s = App.Settings;
        if (_isNew)
        {
            s.Environments.Add(_env);
            _isNew = false;
        }
        s.DefaultEnvId ??= _env.Id;
        Save();
        Host.SetDocTitle(DocKey, _env.Name);
        Host.RefreshAll();
        return true;
    }

    private void SaveClicked()
    {
        if (!SaveCore()) return;
        Log.Ok($"Saved environment {_env.Name}.");
        if (!CredentialStore.Exists(_env.CredentialTarget)) Log.Warn($"No password saved for {_env.Name} yet.");
    }

    private async Task TestAsync()
    {
        if (!SaveCore()) return;
        if (await Host.RefreshEnvAsync(_env))
        {
            FillAppCombos();
            if (string.IsNullOrEmpty(_app.Text) && _env.Apps.Count == 1)
            {
                _app.Text = _env.Apps[0].Name;
                FillCubes(_app.Text);
            }
            UpdateMetaInfo();
        }
    }

    private void DeleteClicked()
    {
        if (_isNew) { CloseMe(); return; }
        if (!Ui.Confirm($"Delete {_env.Name} and its saved password?")) return;
        var s = App.Settings;
        s.Environments.Remove(_env);
        s.Recent.RemoveAll(r => r.EnvId == _env.Id);
        if (s.DefaultEnvId == _env.Id) s.DefaultEnvId = s.Environments.FirstOrDefault()?.Id;
        CredentialStore.Delete(_env.CredentialTarget);
        Save();
        Log.Info($"Deleted environment {_env.Name}.");
        CloseMe();
        Host.RefreshAll();
    }
}

// =====================================================================================
// Template
// =====================================================================================
public sealed class TemplateEditor : EditorBase
{
    private readonly GridTemplate _t;
    private bool _isNew;
    private readonly TextBox _name = new(), _desc = new(), _cube = new();
    private readonly TextBox _grid = new()
    {
        AcceptsReturn = true,
        AcceptsTab = true,
        Height = 300,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        TextWrapping = TextWrapping.NoWrap
    };

    public TemplateEditor(MainWindow host, GridTemplate t, bool isNew) : base(host)
    {
        _t = t;
        _isNew = isNew;
        DocKey = "tpl:" + t.Id;
        _grid.FontFamily = (FontFamily)Application.Current.FindResource("MonoFont");
        _grid.Text = t.Grid.Replace("\n", Environment.NewLine);
        _name.Text = t.Name;
        _desc.Text = t.Description;
        _cube.Text = t.Cube ?? "";

        var form = Ui.Stack(
            Ui.H1(isNew ? "New template" : t.Name),
            Ui.Hint("A starting grid that is placed on the sheet before the first retrieve."),
            Ui.Card(Ui.Stack(
                Ui.TwoColumns(Ui.Stack(Ui.Label("Name"), _name), Ui.Stack(Ui.Label("Only for cube (optional)"), _cube)),
                Ui.Label("Description"), _desc,
                Ui.Label("Grid (Tab between cells, one line per row)"), _grid,
                Ui.Hint("Lay it out like a Smart View free-form sheet: column members across the top rows, row members down the left. " +
                        "Dimensions you leave out go to the POV. Tip: build the layout in Excel, then use 'Capture active sheet'."))),
            Ui.Row(
                Ui.Btn("Save", SaveClicked, "AccentButton", "\uE74E"),
                Ui.Btn("Capture active sheet", () => _ = CaptureAsync(), glyph: "\uE722"),
                Ui.Btn("Launch with this template", LaunchClicked, glyph: "\uE768"),
                Ui.Btn("Delete", DeleteClicked, "DangerButton", "\uE74D")));
        Content = Ui.Page(form);
    }

    private bool SaveCore()
    {
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Info("Give the template a name."); return false; }
        _t.Name = _name.Text.Trim();
        _t.Description = _desc.Text.Trim();
        _t.Cube = string.IsNullOrWhiteSpace(_cube.Text) ? null : _cube.Text.Trim();
        _t.Grid = _grid.Text.Replace("\r\n", "\n").TrimEnd('\n');
        if (_isNew) { App.Settings.Templates.Add(_t); _isNew = false; }
        Save();
        Host.SetDocTitle(DocKey, _t.Name);
        Host.RefreshAll();
        return true;
    }

    private void SaveClicked()
    {
        if (SaveCore()) Log.Ok($"Saved template {_t.Name}.");
    }

    private async Task CaptureAsync()
    {
        try
        {
            var tsv = await App.Excel.CaptureActiveSheetAsync();
            if (string.IsNullOrWhiteSpace(tsv)) { Ui.Info("The active sheet is empty."); return; }
            _grid.Text = tsv.Replace("\n", Environment.NewLine);
            Log.Info("Captured the active sheet's member layout (numbers were left out).");
        }
        catch (Exception ex) { Ui.Info("Could not read Excel: " + ex.Message); }
    }

    private void LaunchClicked()
    {
        if (!SaveCore()) return;
        var spec = Host.CurrentLaunchSpec();
        spec.TemplateId = _t.Id;
        App.Current.QuickLaunch(spec);
    }

    private void DeleteClicked()
    {
        if (_isNew) { CloseMe(); return; }
        if (!Ui.Confirm($"Delete template {_t.Name}?")) return;
        App.Settings.Templates.Remove(_t);
        foreach (var e in App.Settings.Environments.Where(e => e.DefaultTemplateId == _t.Id)) e.DefaultTemplateId = null;
        Save();
        CloseMe();
        Host.RefreshAll();
    }
}

// =====================================================================================
// POV
// =====================================================================================
public sealed class PovEditor : EditorBase
{
    private readonly PovPreset _p;
    private bool _isNew;
    private readonly TextBox _name = new();
    private readonly TextBox _members = new() { AcceptsReturn = true, Height = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ComboBox _dims = new() { Width = 220 };

    public PovEditor(MainWindow host, PovPreset p, bool isNew) : base(host)
    {
        _p = p;
        _isNew = isNew;
        DocKey = "pov:" + p.Id;
        _name.Text = p.Name;
        _members.FontFamily = (FontFamily)Application.Current.FindResource("MonoFont");
        _members.Text = string.Join(Environment.NewLine, p.Members);

        // Dimension names from the cube this POV is for, or the one picked on the Launch page.
        var env = App.Settings.FindEnv(p.EnvId) ?? Host.SelectedLaunchEnv();
        var app = p.App ?? Host.SelectedLaunchApp();
        var cube = p.Cube ?? Host.SelectedLaunchCube();
        var dims = env?.FindApp(app)?.FindCube(cube)?.Dimensions ?? new List<string>();
        _dims.ItemsSource = dims;
        if (isNew && env != null) { _p.EnvId = env.Id; _p.App = app; _p.Cube = cube; }

        var scope = _p.Cube != null ? $"For {env?.Name ?? "?"} · {_p.App}.{_p.Cube}" : "For any cube";
        var form = Ui.Stack(
            Ui.H1(isNew ? "New POV" : p.Name),
            Ui.Hint(scope + ". Applied with HypSetPOV after the first retrieve."),
            Ui.Card(Ui.Stack(
                Ui.Label("Name"), _name,
                Ui.Label("Members, one per line as Dimension#Member"), _members,
                Ui.Hint("Example:  Scenario#Actual   Years#FY25   Version#Working"),
                Ui.Row(_dims, Ui.Btn("Insert dimension", InsertDim, glyph: "\uE710")),
                Ui.Hint(dims.Count == 0 ? "Load apps and cubes for the environment to get dimension names here." : $"{dims.Count} dimensions in this cube."))),
            Ui.Row(
                Ui.Btn("Save", SaveClicked, "AccentButton", "\uE74E"),
                Ui.Btn("Launch with this POV", LaunchClicked, glyph: "\uE768"),
                Ui.Btn("Delete", DeleteClicked, "DangerButton", "\uE74D")));
        Content = Ui.Page(form);
    }

    private void InsertDim()
    {
        if (_dims.SelectedItem is not string d) return;
        var line = d + "#";
        _members.Text = string.IsNullOrWhiteSpace(_members.Text) ? line : _members.Text.TrimEnd() + Environment.NewLine + line;
        _members.Focus();
        _members.CaretIndex = _members.Text.Length;
    }

    private bool SaveCore()
    {
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Info("Give the POV a name."); return false; }
        var lines = _members.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var bad = lines.Where(l => !l.Contains('#') || l.EndsWith('#')).ToList();
        if (bad.Count > 0) { Ui.Info("Each line needs Dimension#Member. Check: " + string.Join(", ", bad)); return false; }
        _p.Name = _name.Text.Trim();
        _p.Members = lines;
        if (_isNew) { App.Settings.Povs.Add(_p); _isNew = false; }
        Save();
        Host.SetDocTitle(DocKey, _p.Name);
        Host.RefreshAll();
        return true;
    }

    private void SaveClicked()
    {
        if (SaveCore()) Log.Ok($"Saved POV {_p.Name}.");
    }

    private void LaunchClicked()
    {
        if (!SaveCore()) return;
        var spec = Host.CurrentLaunchSpec();
        spec.PovId = _p.Id;
        if (_p.EnvId != null) { spec.EnvId = _p.EnvId; spec.App = _p.App ?? spec.App; spec.Cube = _p.Cube ?? spec.Cube; }
        App.Current.QuickLaunch(spec);
    }

    private void DeleteClicked()
    {
        if (_isNew) { CloseMe(); return; }
        if (!Ui.Confirm($"Delete POV {_p.Name}?")) return;
        App.Settings.Povs.Remove(_p);
        foreach (var e in App.Settings.Environments.Where(e => e.DefaultPovId == _p.Id)) e.DefaultPovId = null;
        Save();
        CloseMe();
        Host.RefreshAll();
    }
}

// =====================================================================================
// Settings
// =====================================================================================
public sealed class SettingsView : EditorBase
{
    private readonly TextBlock _bridgeStatus = new() { TextWrapping = TextWrapping.Wrap };

    public SettingsView(MainWindow host) : base(host)
    {
        DocKey = "settings";
        var s = App.Settings;

        var quick = new TextBox { Text = s.QuickLaunchHotkey };
        var show = new TextBox { Text = s.ShowWindowHotkey };

        CheckBox Check(string text, bool value, Action<bool> set, string? tip = null)
        {
            var c = new CheckBox { Content = text, IsChecked = value, ToolTip = tip };
            c.Checked += (_, _) => { set(true); Save(); };
            c.Unchecked += (_, _) => { set(false); Save(); };
            return c;
        }

        var bookmark = new TextBox { Text = ShellIntegration.Bookmarklet, IsReadOnly = true, FontFamily = (FontFamily)Application.Current.FindResource("MonoFont"), TextWrapping = TextWrapping.Wrap };

        var form = Ui.Stack(
            Ui.H1("Settings"),
            Ui.Card(Ui.Stack(
                Ui.H2("Excel bridge"),
                _bridgeStatus,
                Ui.Hint("The bridge is a small Excel add-in (EPMLaunchpad.xlam) that calls Smart View's VBA functions. It is built on this PC from the app's own code. " +
                        "During the build, 'Trust access to the VBA project object model' is switched on for a few seconds and then set back."),
                Ui.Row(
                    Ui.Btn("Install Excel bridge", () => _ = InstallAsync(), "AccentButton", "\uE896"),
                    Ui.Btn("Export VBA module (manual install)", ExportBas, glyph: "\uE74E")))),
            Ui.Card(Ui.Stack(
                Ui.H2("Hotkeys"),
                Ui.TwoColumns(
                    Ui.Stack(Ui.Label("Quick launch"), quick),
                    Ui.Stack(Ui.Label("Show this window"), show)),
                Ui.Hint("Examples: Ctrl+Alt+E, Ctrl+Shift+F12, Win+Alt+X"),
                Ui.Row(Ui.Btn("Apply hotkeys", () =>
                {
                    s.QuickLaunchHotkey = quick.Text.Trim();
                    s.ShowWindowHotkey = show.Text.Trim();
                    Save();
                    App.Current.ApplyHotkeys();
                    Host.RefreshAll();
                })))),
            Ui.Card(Ui.Stack(
                Ui.H2("Behaviour"),
                Check("Detect the environment from the browser tab", s.DetectFromBrowser, v => s.DetectFromBrowser = v,
                      "Reads the address bar of Edge, Chrome or Firefox when you launch"),
                Check("Open each launch in a new workbook (otherwise a new sheet in the active workbook)", s.NewWorkbookPerLaunch, v => s.NewWorkbookPerLaunch = v),
                Check("Clicking the tray icon launches (otherwise it opens this window)", s.TrayClickLaunches, v => s.TrayClickLaunches = v),
                Check("Show notifications", s.ShowNotifications, v => s.ShowNotifications = v),
                Check("Start with Windows", s.StartWithWindows, v =>
                {
                    s.StartWithWindows = v;
                    try { ShellIntegration.SetStartWithWindows(v); } catch (Exception ex) { Log.Error(ex.Message); }
                }),
                Check("Start in the tray", s.StartMinimized, v => s.StartMinimized = v),
                Check("Warm start (experimental): keep a hidden Excel signed in to the default cube", s.WarmStart, v =>
                {
                    s.WarmStart = v;
                    if (v) _ = App.Launcher.PrepareWarmAsync(); else _ = App.Excel.DropWarmAsync();
                }, "The first quick launch then only has to show Excel. Uses memory while idle."))),
            Ui.Card(Ui.Stack(
                Ui.H2("Browser bookmark"),
                Ui.Hint("Create a bookmark in Edge or Chrome and paste this as its URL. Clicking it on any EPM page launches a sheet for that pod. " +
                        "The first time, the browser asks to open EPM Launchpad: tick 'Always allow'."),
                bookmark,
                Ui.Row(Ui.Btn("Copy", () => { Clipboard.SetText(ShellIntegration.Bookmarklet); Log.Info("Bookmark copied."); }, glyph: "\uE8C8")))),
            Ui.Card(Ui.Stack(
                Ui.H2("Data"),
                Ui.Hint($"Settings, templates and logs: {Paths.Root}. Passwords: Windows Credential Manager, entries named EPMLaunchpad/…"),
                Ui.Row(Ui.Btn("Open data folder", () => Process.Start("explorer.exe", Paths.Root), glyph: "\uE838")))));

        Content = Ui.Page(form);
        UpdateBridge();
    }

    private void UpdateBridge()
    {
        bool ok = BridgeInstaller.IsInstalled;
        _bridgeStatus.Text = ok ? $"Installed: {Paths.BridgeAddin}" : "Not installed yet.";
        _bridgeStatus.Foreground = ok ? Ui.B("OkBrush") : Ui.B("WarnBrush");
        _bridgeStatus.Margin = new Thickness(0, 0, 0, 6);
    }

    private async Task InstallAsync()
    {
        Host.SetBusy(true);
        try
        {
            Log.Info("Building the Excel bridge (a hidden Excel opens for a few seconds)…");
            await App.Excel.InstallBridgeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex.Message);
            Ui.Info(ex.Message);
        }
        finally
        {
            Host.SetBusy(false);
            UpdateBridge();
            Host.RefreshAll();
        }
    }

    private void ExportBas()
    {
        var dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var path = BridgeInstaller.ExportBas(dir);
        Log.Info($"Exported {path}. See the setup guide for the manual install steps.");
        Process.Start("explorer.exe", $"/select,\"{path}\"");
    }
}
