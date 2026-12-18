using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using EpmLaunchpad.Interop;
using EpmLaunchpad.Models;
using EpmLaunchpad.Services;
using EpmLaunchpad.Views;

namespace EpmLaunchpad;

public partial class MainWindow : Window
{
    private enum NodeKind { Env, App, Cube, Dim }
    private sealed record Node(NodeKind Kind, EpmEnvironment Env, EpmApp? App = null, EpmCube? Cube = null, string? Dim = null);

    private bool _suppressCombo;

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = Log.Entries;
        Log.Added += _ =>
        {
            if (LogList.Items.Count > 0) LogList.ScrollIntoView(LogList.Items[^1]);
        };
        SourceInitialized += (_, _) =>
        {
            // Dark title bar on Windows 10 2004+ / 11.
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = 1;
            if (Native.DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                Native.DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
        };
        RefreshAll();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing the window keeps the app in the tray. Exit from the tray menu.
        if (!App.IsExiting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    // =====================================================================================
    // Refresh
    // =====================================================================================

    public void RefreshAll()
    {
        BuildTree();
        BindLaunchPage();
        PovList.ItemsSource = null;
        PovList.ItemsSource = App.Settings.Povs.ToList();
        TemplateList.ItemsSource = null;
        TemplateList.ItemsSource = App.Settings.Templates.ToList();
        UpdateSetup();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var s = App.Settings;
        var def = s.FindEnv(s.DefaultEnvId);
        StatusText.Text = def == null
            ? "No default environment"
            : $"Default: {def.Name} · {def.DefaultApp ?? "?"}.{def.DefaultCube ?? "?"}";
        StatusBridge.Text = BridgeInstaller.IsInstalled ? "Excel bridge ready" : "Excel bridge not installed";
        StatusHotkey.Text = $"Quick launch: {s.QuickLaunchHotkey}";
        LaunchToolText.Text = $"Quick launch  ({s.QuickLaunchHotkey})";
        HowToText.Text =
            $"• Press {s.QuickLaunchHotkey} anywhere, even while you are in the EPM browser tab. The pod is picked from the tab's address.\n" +
            "• Click the EPM Launchpad icon in the tray.\n" +
            "• Add the browser bookmark below and click it on any EPM page.\n" +
            "• Desktop shortcut: EpmLaunchpad.exe --launch";
    }

    public void SetBusy(bool busy)
    {
        BusyText.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        LaunchButton.IsEnabled = !busy;
        LaunchToolButton.IsEnabled = !busy;
        Cursor = busy ? Cursors.AppStarting : null;
    }

    // =====================================================================================
    // Explorer tree
    // =====================================================================================

    private void BuildTree()
    {
        var expanded = new HashSet<string>();
        foreach (TreeViewItem envItem in Tree.Items)
        {
            if (envItem.IsExpanded && envItem.Tag is Node n) expanded.Add(n.Env.Id);
            foreach (TreeViewItem appItem in envItem.Items)
                if (appItem.IsExpanded && appItem.Tag is Node an) expanded.Add(an.Env.Id + "/" + an.App?.Name);
        }

        Tree.Items.Clear();
        var s = App.Settings;
        if (s.Environments.Count == 0)
        {
            Tree.Items.Add(new TreeViewItem { Header = new TextBlock { Text = "Add an environment with +", Foreground = Ui.B("MutedBrush"), Margin = new Thickness(4) }, IsEnabled = false });
            return;
        }

        foreach (var env in s.Environments)
        {
            bool isDefault = env.Id == s.DefaultEnvId;
            var envItem = MakeItem("\uE774", env.Name, isDefault ? "default" : env.Host, new Node(NodeKind.Env, env), "AccentBrush");
            envItem.IsExpanded = expanded.Contains(env.Id) || s.Environments.Count == 1;
            foreach (var app in env.Apps)
            {
                var appItem = MakeItem("\uE71D", app.Name, app.Type, new Node(NodeKind.App, env, app), "WarnBrush");
                appItem.IsExpanded = expanded.Contains(env.Id + "/" + app.Name);
                foreach (var cube in app.Cubes)
                {
                    bool isDefCube = string.Equals(env.DefaultApp, app.Name, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(env.DefaultCube, cube.Name, StringComparison.OrdinalIgnoreCase);
                    var cubeItem = MakeItem("\uE8A9", cube.Name, (cube.IsAso ? "ASO" : "BSO") + (isDefCube ? " · default" : ""),
                                            new Node(NodeKind.Cube, env, app, cube), "OkBrush");
                    foreach (var d in cube.Dimensions)
                        cubeItem.Items.Add(MakeItem("\uE8EC", d, null, new Node(NodeKind.Dim, env, app, cube, d), "MutedBrush"));
                    appItem.Items.Add(cubeItem);
                }
                envItem.Items.Add(appItem);
            }
            if (env.Apps.Count == 0)
                envItem.Items.Add(new TreeViewItem { Header = new TextBlock { Text = "Right-click > Load apps and cubes", Foreground = Ui.B("MutedBrush"), FontSize = 12 }, IsEnabled = false });
            Tree.Items.Add(envItem);
        }
    }

    private static TreeViewItem MakeItem(string glyph, string text, string? sub, Node node, string glyphBrush)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var ic = Ui.Icon(glyph, glyphBrush, 12);
        ic.Margin = new Thickness(0, 0, 7, 0);
        sp.Children.Add(ic);
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrEmpty(sub))
            sp.Children.Add(new TextBlock { Text = sub, Foreground = Ui.B("MutedBrush"), FontSize = 11, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return new TreeViewItem { Header = sp, Tag = node };
    }

    private Node? SelectedNode => (Tree.SelectedItem as TreeViewItem)?.Tag as Node;

    private void Tree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (SelectedNode is not { } n) return;
        // Mirror the selection on the Launch page.
        SelectLaunch(n.Env, n.App?.Name, n.Cube?.Name);
    }

    private void Tree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedNode is not { } n) return;
        switch (n.Kind)
        {
            case NodeKind.Env: OpenEnvEditor(n.Env); break;
            case NodeKind.Cube:
                e.Handled = true;
                App.Current.QuickLaunch(new LaunchSpec { EnvId = n.Env.Id, App = n.App!.Name, Cube = n.Cube!.Name, Explicit = true });
                break;
        }
    }

    private void Tree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var item = FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
        if (item == null) return;
        item.IsSelected = true;
        if (item.Tag is not Node n) return;

        var menu = new ContextMenu();
        void Add(string text, Action a, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }

        switch (n.Kind)
        {
            case NodeKind.Env:
                Add("Launch ad hoc (defaults)", () => App.Current.QuickLaunch(new LaunchSpec { EnvId = n.Env.Id, Explicit = true }));
                Add("Load apps and cubes", () => _ = RefreshEnvAsync(n.Env));
                Add("Set as default environment", () => { App.Settings.DefaultEnvId = n.Env.Id; App.Current.SaveSettings(); RefreshAll(); });
                menu.Items.Add(new Separator());
                Add("Edit…", () => OpenEnvEditor(n.Env));
                Add("Open in browser", () => Process.Start(new ProcessStartInfo(n.Env.BaseUrl.TrimEnd('/') + "/epmcloud") { UseShellExecute = true }));
                break;
            case NodeKind.App:
                Add("Load apps and cubes", () => _ = RefreshEnvAsync(n.Env));
                break;
            case NodeKind.Cube:
                Add("Launch ad hoc here", () => App.Current.QuickLaunch(new LaunchSpec { EnvId = n.Env.Id, App = n.App!.Name, Cube = n.Cube!.Name, Explicit = true }));
                Add("Set as quick launch default", () =>
                {
                    n.Env.DefaultApp = n.App!.Name;
                    n.Env.DefaultCube = n.Cube!.Name;
                    App.Settings.DefaultEnvId = n.Env.Id;
                    App.Current.SaveSettings();
                    Log.Ok($"Quick launch now opens {n.Env.Name} · {n.App.Name}.{n.Cube.Name}.");
                    RefreshAll();
                });
                Add("New POV for this cube", () => OpenPovEditor(new PovPreset { EnvId = n.Env.Id, App = n.App!.Name, Cube = n.Cube!.Name }, true));
                break;
            case NodeKind.Dim:
                Add("Copy name", () => Clipboard.SetText(n.Dim!));
                break;
        }
        item.ContextMenu = menu;
        menu.PlacementTarget = item;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    public async Task<bool> RefreshEnvAsync(EpmEnvironment env)
    {
        var pwd = CredentialStore.ReadPassword(env.CredentialTarget);
        if (pwd == null)
        {
            Ui.Info($"Save a password for {env.Name} first.");
            OpenEnvEditor(env);
            return false;
        }
        SetBusy(true);
        Log.Info($"Loading applications and cubes from {env.Host}…");
        try
        {
            using var client = new EpmRestClient(env, pwd);
            var apps = await client.LoadTreeAsync();
            env.Apps = apps;
            env.MetadataRefreshed = DateTime.Now;
            if (env.DefaultApp == null && apps.Count == 1) env.DefaultApp = apps[0].Name;
            if (env.DefaultCube == null && env.FindApp(env.DefaultApp) is { Cubes.Count: > 0 } a) env.DefaultCube = a.Cubes[0].Name;
            App.Current.SaveSettings();
            Log.Ok($"{env.Name}: {apps.Count} application(s), {apps.Sum(x => x.Cubes.Count)} cube(s).");
            RefreshAll();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load from {env.Name}: {ex.Message}");
            return false;
        }
        finally { SetBusy(false); }
    }

    private async void RefreshSelected_Click(object sender, RoutedEventArgs e)
    {
        var env = SelectedNode?.Env ?? SelectedLaunchEnv();
        if (env == null) { Ui.Info("Select an environment first."); return; }
        await RefreshEnvAsync(env);
    }

    // =====================================================================================
    // Launch page
    // =====================================================================================

    private void BindLaunchPage()
    {
        _suppressCombo = true;
        try
        {
            var s = App.Settings;
            var prevEnv = SelectedLaunchEnv()?.Id ?? s.DefaultEnvId;
            var prevApp = AppCombo.Text;
            var prevCube = CubeCombo.Text;
            var prevTpl = (TemplateCombo.SelectedItem as Choice)?.Id;
            var prevPov = (PovCombo.SelectedItem as Choice)?.Id;

            EnvCombo.ItemsSource = s.Environments.ToList();
            var env = s.FindEnv(prevEnv) ?? s.Environments.FirstOrDefault();
            EnvCombo.SelectedItem = env;

            var tpls = new List<Choice> { new(null, "Smart View default grid") };
            tpls.AddRange(s.Templates.Select(t => new Choice(t.Id, t.Name)));
            TemplateCombo.ItemsSource = tpls;
            var povs = new List<Choice> { new(null, "Cube default POV") };
            povs.AddRange(s.Povs.Select(p => new Choice(p.Id, p.Name)));
            PovCombo.ItemsSource = povs;

            NewWorkbookCheck.IsChecked = s.NewWorkbookPerLaunch;

            if (env != null)
            {
                FillApps(env);
                AppCombo.Text = string.IsNullOrEmpty(prevApp) ? env.DefaultApp ?? "" : prevApp;
                FillCubes(env, AppCombo.Text);
                CubeCombo.Text = string.IsNullOrEmpty(prevCube) ? env.DefaultCube ?? "" : prevCube;
                SelectChoice(TemplateCombo, prevTpl ?? env.DefaultTemplateId);
                SelectChoice(PovCombo, prevPov ?? env.DefaultPovId);
            }
            else
            {
                SelectChoice(TemplateCombo, null);
                SelectChoice(PovCombo, null);
            }
        }
        finally { _suppressCombo = false; }
    }

    private static void SelectChoice(ComboBox combo, string? id)
    {
        var items = combo.ItemsSource as List<Choice>;
        combo.SelectedItem = items?.FirstOrDefault(c => c.Id == id) ?? items?.FirstOrDefault();
    }

    private void FillApps(EpmEnvironment env) => AppCombo.ItemsSource = env.Apps.Select(a => a.Name).ToList();

    private void FillCubes(EpmEnvironment env, string? app)
        => CubeCombo.ItemsSource = env.FindApp(app)?.Cubes.Select(c => c.Name).ToList() ?? new List<string>();

    private void SelectLaunch(EpmEnvironment env, string? app, string? cube)
    {
        _suppressCombo = true;
        try
        {
            EnvCombo.SelectedItem = env;
            FillApps(env);
            AppCombo.Text = app ?? env.DefaultApp ?? "";
            FillCubes(env, AppCombo.Text);
            CubeCombo.Text = cube ?? (app == null || string.Equals(app, env.DefaultApp, StringComparison.OrdinalIgnoreCase) ? env.DefaultCube ?? "" : "");
        }
        finally { _suppressCombo = false; }
    }

    private void EnvCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressCombo || EnvCombo.SelectedItem is not EpmEnvironment env) return;
        SelectLaunch(env, null, null);
        SelectChoice(TemplateCombo, env.DefaultTemplateId);
        SelectChoice(PovCombo, env.DefaultPovId);
    }

    private void AppCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressCombo || EnvCombo.SelectedItem is not EpmEnvironment env) return;
        var app = AppCombo.SelectedItem as string ?? AppCombo.Text;
        FillCubes(env, app);
        var cubes = env.FindApp(app)?.Cubes;
        CubeCombo.Text = cubes?.Count == 1 ? cubes[0].Name : "";
    }

    public EpmEnvironment? SelectedLaunchEnv() => EnvCombo.SelectedItem as EpmEnvironment;
    public string? SelectedLaunchApp() => string.IsNullOrWhiteSpace(AppCombo.Text) ? null : AppCombo.Text.Trim();
    public string? SelectedLaunchCube() => string.IsNullOrWhiteSpace(CubeCombo.Text) ? null : CubeCombo.Text.Trim();

    public LaunchSpec CurrentLaunchSpec() => new()
    {
        EnvId = SelectedLaunchEnv()?.Id,
        App = SelectedLaunchApp(),
        Cube = SelectedLaunchCube(),
        TemplateId = (TemplateCombo.SelectedItem as Choice)?.Id,
        PovId = (PovCombo.SelectedItem as Choice)?.Id,
        NewWorkbook = NewWorkbookCheck.IsChecked == true,
        Explicit = true
    };

    private void LaunchSelected_Click(object sender, RoutedEventArgs e)
    {
        NeedsInputBanner.Visibility = Visibility.Collapsed;
        var spec = CurrentLaunchSpec();
        if (spec.EnvId == null) { NewEnv_Click(sender, e); return; }
        // An explicit "none" on the Launch page should override the environment's default template / POV.
        var env = SelectedLaunchEnv()!;
        if (spec.TemplateId == null && env.DefaultTemplateId != null) spec.TemplateId = "__none__";
        if (spec.PovId == null && env.DefaultPovId != null) spec.PovId = "__none__";
        App.Current.QuickLaunch(spec);
    }

    private void QuickLaunch_Click(object sender, RoutedEventArgs e) => App.Current.QuickLaunch();

    private void SaveDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedLaunchEnv() is not { } env) return;
        env.DefaultApp = SelectedLaunchApp();
        env.DefaultCube = SelectedLaunchCube();
        env.DefaultTemplateId = (TemplateCombo.SelectedItem as Choice)?.Id;
        env.DefaultPovId = (PovCombo.SelectedItem as Choice)?.Id;
        App.Settings.DefaultEnvId = env.Id;
        App.Settings.NewWorkbookPerLaunch = NewWorkbookCheck.IsChecked == true;
        App.Current.SaveSettings();
        Log.Ok($"Quick launch default: {env.Name} · {env.DefaultApp}.{env.DefaultCube}" +
               (App.Settings.FindTemplate(env.DefaultTemplateId) is { } t ? $" · {t.Name}" : "") +
               (App.Settings.FindPov(env.DefaultPovId) is { } p ? $" · POV {p.Name}" : ""));
        NeedsInputBanner.Visibility = Visibility.Collapsed;
        RefreshAll();
    }

    public void HandleNeedsInput(NeedsInput n)
    {
        Workspace.SelectedItem = LaunchTab;
        NeedsInputText.Text = n.Reason;
        NeedsInputBanner.Visibility = Visibility.Visible;
        Log.Warn(n.Reason);
        if (n.Env != null)
        {
            SelectLaunch(n.Env, n.Spec.App, n.Spec.Cube);
            if (!CredentialStore.Exists(n.Env.CredentialTarget)) OpenEnvEditor(n.Env);
        }
        else if (App.Settings.Environments.Count == 0) NewEnv_Click(this, new RoutedEventArgs());
        else if (!BridgeInstaller.IsInstalled) OpenSettings();
    }

    private void UpdateSetup()
    {
        SetupList.Children.Clear();
        var s = App.Settings;
        var def = s.FindEnv(s.DefaultEnvId) ?? s.Environments.FirstOrDefault();

        void Row(bool ok, string text, string? action = null, Action? onClick = null)
        {
            var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var ic = Ui.Icon(ok ? "\uE73E" : "\uE7BA", ok ? "OkBrush" : "WarnBrush", 13);
            ic.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(ic, Dock.Left);
            dp.Children.Add(ic);
            if (!ok && action != null && onClick != null)
            {
                var b = new Button { Content = action, Padding = new Thickness(10, 3, 10, 3), FontSize = 12 };
                b.Click += (_, _) => onClick();
                DockPanel.SetDock(b, Dock.Right);
                dp.Children.Add(b);
            }
            dp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            SetupList.Children.Add(dp);
        }

        Row(ShellIntegration.SmartViewInstalled(), "Oracle Smart View is installed");
        Row(BridgeInstaller.IsInstalled, "Excel bridge add-in", "Install", OpenSettings);
        Row(s.Environments.Count > 0, "At least one environment", "Add", () => NewEnv_Click(this, new RoutedEventArgs()));
        Row(def != null && CredentialStore.Exists(def.CredentialTarget), "Password saved for the default environment", "Open",
            () => { if (def != null) OpenEnvEditor(def); });
        Row(def?.DefaultApp != null && def.DefaultCube != null, "Default application and cube picked", "Pick",
            () => { if (def != null) OpenEnvEditor(def); });
    }

    private void CopyBookmarklet_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(ShellIntegration.Bookmarklet);
        Ui.Info("Copied. In Edge or Chrome, add a new bookmark (Ctrl+Shift+O > Add), name it 'Ad hoc' and paste this as the URL. " +
                "Click it on any EPM page; the first time, tick 'Always allow' when the browser asks to open EPM Launchpad.");
    }

    // =====================================================================================
    // Documents (workspace tabs)
    // =====================================================================================

    private TabItem? FindDoc(string key) => Workspace.Items.OfType<TabItem>().FirstOrDefault(t => (t.Tag as string) == key);

    public void OpenDoc(string key, string title, string glyph, UIElement content)
    {
        var existing = FindDoc(key);
        if (existing != null) { Workspace.SelectedItem = existing; return; }

        var titleBlock = new TextBlock { Text = title, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        var close = new Button { Style = Ui.S("ToolButton"), Padding = new Thickness(3), Content = Ui.Icon("\uE711", "MutedBrush", 9), ToolTip = "Close" };
        close.Click += (_, _) => CloseDoc(key);
        var icon = Ui.Icon(glyph, null, 11);
        icon.Margin = new Thickness(0, 0, 6, 0);
        icon.ClearValue(TextBlock.ForegroundProperty);
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(icon);
        header.Children.Add(titleBlock);
        header.Children.Add(close);

        var tab = new TabItem { Header = header, Content = content, Tag = key };
        tab.MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseDoc(key); };
        Workspace.Items.Add(tab);
        Workspace.SelectedItem = tab;
    }

    public void CloseDoc(string key)
    {
        var tab = FindDoc(key);
        if (tab == null) return;
        Workspace.Items.Remove(tab);
        if (Workspace.SelectedItem == null) Workspace.SelectedItem = LaunchTab;
    }

    public void SetDocTitle(string key, string title)
    {
        if (FindDoc(key)?.Header is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock tb) tb.Text = title;
    }

    private void OpenEnvEditor(EpmEnvironment env, bool isNew = false)
        => OpenDoc("env:" + env.Id, isNew ? "New environment" : env.Name, "\uE774", new EnvironmentEditor(this, env, isNew));

    private void OpenTemplateEditor(GridTemplate t, bool isNew = false)
        => OpenDoc("tpl:" + t.Id, isNew ? "New template" : t.Name, "\uE80A", new TemplateEditor(this, t, isNew));

    private void OpenPovEditor(PovPreset p, bool isNew = false)
        => OpenDoc("pov:" + p.Id, isNew ? "New POV" : p.Name, "\uE71C", new PovEditor(this, p, isNew));

    public void OpenSettings() => OpenDoc("settings", "Settings", "\uE713", new SettingsView(this));

    // =====================================================================================
    // Toolbar and panels
    // =====================================================================================

    private void NewEnv_Click(object sender, RoutedEventArgs e) => OpenEnvEditor(new EpmEnvironment { Name = "" }, true);

    private void NewTemplate_Click(object sender, RoutedEventArgs e) => OpenTemplateEditor(new GridTemplate(), true);

    private void NewPov_Click(object sender, RoutedEventArgs e) => OpenPovEditor(new PovPreset(), true);

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private async void Capture_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var tsv = await App.Excel.CaptureActiveSheetAsync();
            if (string.IsNullOrWhiteSpace(tsv)) { Ui.Info("The active Excel sheet is empty."); return; }
            var t = new GridTemplate { Name = $"Captured {DateTime.Now:MMM d HH:mm}", Grid = tsv, Cube = SelectedLaunchCube() };
            OpenTemplateEditor(t, true);
            Log.Info("Captured the active sheet. Name the template and click Save.");
        }
        catch (Exception ex) { Ui.Info("Could not read Excel: " + ex.Message); }
    }

    private async void Retrieve_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var r = await App.Excel.RetrieveActiveSheetAsync();
            if (r.StartsWith("OK")) Log.Ok("Retrieved the active sheet.");
            else Log.Error("Retrieve: " + r);
        }
        catch (Exception ex) { Log.Error("Retrieve: " + ex.Message); }
    }

    private void PovList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PovList.SelectedItem is PovPreset p) OpenPovEditor(p);
    }

    private void TemplateList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TemplateList.SelectedItem is GridTemplate t) OpenTemplateEditor(t);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => Log.Entries.Clear();

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => Process.Start("explorer.exe", Paths.Logs);
}
