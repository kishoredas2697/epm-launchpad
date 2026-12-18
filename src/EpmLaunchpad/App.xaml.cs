using System.Windows;
using System.Windows.Interop;
using EpmLaunchpad.Interop;
using EpmLaunchpad.Models;
using EpmLaunchpad.Services;

namespace EpmLaunchpad;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();
    public static ExcelBridge Excel { get; private set; } = null!;
    public static LaunchService Launcher { get; private set; } = null!;
    public static ForegroundTracker Tracker { get; private set; } = null!;
    public static bool IsExiting { get; private set; }
    public static new App Current => (App)Application.Current;

    private HotkeyService? _hotkeys;
    private TrayIcon? _tray;
    private MainWindow? _main;
    private readonly CancellationTokenSource _cts = new();
    private System.Windows.Threading.DispatcherTimer? _housekeeping;

    protected override void OnStartup(StartupEventArgs e)
    {
        Paths.Ensure();
        if (!SingleInstance.TryAcquire())
        {
            // Let the running copy take the foreground, then hand it our arguments.
            Native.AllowSetForegroundWindow(-1);
            SingleInstance.SendToPrimary(e.Args.Length == 0 ? new[] { "--show" } : e.Args);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Unexpected error: " + ex.Exception.Message);
            ex.Handled = true;
        };

        Settings = SettingsStore.Load();
        Excel = new ExcelBridge();
        Tracker = new ForegroundTracker();
        Launcher = new LaunchService(() => Settings, Excel, Tracker);

        try { ShellIntegration.RegisterProtocol(); }
        catch (Exception ex) { Log.Warn("Could not register epmlaunchpad:// links: " + ex.Message); }

        _main = new MainWindow();
        MainWindow = _main;
        _tray = new TrayIcon(this);

        Launcher.Notify += (title, text, err) => Dispatcher.BeginInvoke(() => _tray?.Balloon(title, text, err));
        Launcher.InputNeeded += n => Dispatcher.BeginInvoke(() => { ShowMain(); _main.HandleNeedsInput(n); });
        Launcher.Changed += () => Dispatcher.BeginInvoke(() => _main.RefreshAll());
        Launcher.BusyChanged += b => Dispatcher.BeginInvoke(() => _main.SetBusy(b));

        _housekeeping = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _housekeeping.Tick += (_, _) => Excel.Housekeeping();
        _housekeeping.Start();

        _hotkeys = new HotkeyService();
        ApplyHotkeys();

        SingleInstance.Listen(args => Dispatcher.BeginInvoke(() => HandleArgs(args)), _cts.Token);

        Log.Info($"EPM Launchpad started. Data folder: {Paths.Root}");
        var svv = ShellIntegration.SmartViewVersion();
        Log.Info(svv != null ? $"Smart View version {svv}" : "Smart View folder not found in the usual places (version unknown).");
        if (!ShellIntegration.SmartViewInstalled())
            Log.Warn("Smart View was not found in the registry. Install Oracle Smart View for Office before launching.");

        bool toTray = e.Args.Contains("--tray") || (Settings.StartMinimized && Settings.Environments.Count > 0 && BridgeInstaller.IsInstalled);
        if (toTray)
        {
            if (Settings.ShowNotifications)
                _tray.Balloon("EPM Launchpad is running", $"Press {Settings.QuickLaunchHotkey} or click this icon to open a ready ad hoc sheet.", false);
        }
        else ShowMain();

        _ = StartupAsync(e.Args.Where(a => a != "--tray").ToArray());
    }

    private async Task StartupAsync(string[] args)
    {
        if (BridgeInstaller.NeedsUpgrade)
        {
            Log.Info($"Updating the Excel bridge to {BridgeInstaller.Version} (a hidden Excel opens for a few seconds)…");
            try { await Excel.InstallBridgeAsync(); }
            catch (Exception ex) { Log.Error("Bridge update failed: " + ex.Message + " Use Settings > Install Excel bridge."); }
            _main?.RefreshAll();
        }
        HandleArgs(args);
        await Launcher.PrepareWarmAsync();
    }

    public void ApplyHotkeys()
    {
        if (_hotkeys == null) return;
        _hotkeys.UnregisterAll();
        if (_hotkeys.Register(Settings.QuickLaunchHotkey, () => QuickLaunch(), out var e1))
            Log.Info($"Quick launch hotkey: {Settings.QuickLaunchHotkey}");
        else if (e1 != "empty") Log.Warn($"Quick launch hotkey not set: {e1}. Pick another one in Settings.");
        if (_hotkeys.Register(Settings.ShowWindowHotkey, ShowMain, out var e2))
            Log.Info($"Show window hotkey: {Settings.ShowWindowHotkey}");
        else if (e2 != "empty") Log.Warn($"Show window hotkey not set: {e2}.");
    }

    public void QuickLaunch(LaunchSpec? spec = null) => _ = Launcher.QuickLaunchAsync(spec);

    public void HandleArgs(string[] args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith(ShellIntegration.Scheme + ":", StringComparison.OrdinalIgnoreCase))
            {
                QuickLaunch(ParseLink(a));
                return;
            }
            switch (a.ToLowerInvariant())
            {
                case "--launch": QuickLaunch(); return;
                case "--show": ShowMain(); return;
            }
        }
    }

    /// <summary>epmlaunchpad://launch?url=…&amp;env=…&amp;app=…&amp;cube=…&amp;template=…&amp;pov=…</summary>
    private static LaunchSpec ParseLink(string link)
    {
        var spec = new LaunchSpec();
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u)) return spec;
        var q = System.Web.HttpUtility.ParseQueryString(u.Query);
        spec.Url = q["url"];
        var env = q["env"];
        if (!string.IsNullOrEmpty(env))
            spec.EnvId = Settings.Environments.FirstOrDefault(x => x.Id == env || string.Equals(x.Name, env, StringComparison.OrdinalIgnoreCase))?.Id;
        spec.App = NullIfEmpty(q["app"]);
        spec.Cube = NullIfEmpty(q["cube"]);
        var t = q["template"];
        if (!string.IsNullOrEmpty(t))
            spec.TemplateId = Settings.Templates.FirstOrDefault(x => x.Id == t || string.Equals(x.Name, t, StringComparison.OrdinalIgnoreCase))?.Id;
        var p = q["pov"];
        if (!string.IsNullOrEmpty(p))
            spec.PovId = Settings.Povs.FirstOrDefault(x => x.Id == p || string.Equals(x.Name, p, StringComparison.OrdinalIgnoreCase))?.Id;
        return spec;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    public void ShowMain()
    {
        if (_main == null) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        Native.ForceForeground(new WindowInteropHelper(_main).Handle);
    }

    public void ShowSettings()
    {
        ShowMain();
        _main?.OpenSettings();
    }

    public void SaveSettings()
    {
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { Log.Error("Could not save settings: " + ex.Message); }
    }

    public void ExitApp()
    {
        IsExiting = true;
        _cts.Cancel();
        _housekeeping?.Stop();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        Tracker?.Dispose();
        Excel?.Dispose();
        _main?.Close();
        Shutdown();
    }
}
