using System.Diagnostics;
using EpmLaunchpad.Models;

namespace EpmLaunchpad.Services;

/// <summary>What to launch. Anything left empty is filled from the browser, then from the defaults.</summary>
public sealed class LaunchSpec
{
    public string? EnvId { get; set; }
    public string? Url { get; set; }
    public string? App { get; set; }
    public string? Cube { get; set; }
    public string? TemplateId { get; set; }
    public string? PovId { get; set; }
    public bool? NewWorkbook { get; set; }
    /// <summary>True when the user picked everything on the Launch page: skip browser detection.</summary>
    public bool Explicit { get; set; }
}

public sealed record NeedsInput(string Reason, EpmEnvironment? Env, LaunchSpec Spec);

public sealed class LaunchService
{
    private readonly Func<AppSettings> _settings;
    private readonly ExcelBridge _excel;
    private readonly ForegroundTracker _tracker;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action<string, string, bool>? Notify;      // title, text, isError
    public event Action<NeedsInput>? InputNeeded;
    public event Action? Changed;
    public event Action<bool>? BusyChanged;

    public LaunchService(Func<AppSettings> settings, ExcelBridge excel, ForegroundTracker tracker)
    {
        _settings = settings;
        _excel = excel;
        _tracker = tracker;
    }

    public EpmEnvironment? MatchUrl(string url)
    {
        var host = BrowserUrlReader.HostOf(url);
        return _settings().Environments.FirstOrDefault(e => e.MatchesHost(host));
    }

    /// <summary>Finds the pod from the EPM tab in the browser, if any.</summary>
    public async Task<EpmEnvironment?> DetectFromBrowserAsync()
    {
        var hwnd = _tracker.CurrentOrLastBrowser();
        if (hwnd == IntPtr.Zero) return null;
        var url = await Task.Run(() => BrowserUrlReader.TryRead(hwnd));
        if (url == null) return null;
        var env = MatchUrl(url);
        var host = BrowserUrlReader.HostOf(url);
        if (env != null) Log.Info($"Browser is on {host}: using {env.Name}.");
        else if (host.Contains("oraclecloud", StringComparison.OrdinalIgnoreCase))
            Log.Info($"Browser is on {host}, which doesn't match a saved environment. Add it, or set 'Browser host match'.");
        return env;
    }

    public async Task QuickLaunchAsync(LaunchSpec? spec = null)
    {
        spec ??= new LaunchSpec();
        if (!await _gate.WaitAsync(0))
        {
            Log.Warn("A launch is already running.");
            return;
        }
        BusyChanged?.Invoke(true);
        try
        {
            var s = _settings();

            // 1) Environment
            EpmEnvironment? env = s.FindEnv(spec.EnvId);
            if (env == null && !string.IsNullOrEmpty(spec.Url)) env = MatchUrl(spec.Url);
            if (env == null && !spec.Explicit && s.DetectFromBrowser) env = await DetectFromBrowserAsync();
            if (env == null && s.FindEnv(s.DefaultEnvId) is { } fallback) Log.Info($"Using the default environment, {fallback.Name}.");
            env ??= s.FindEnv(s.DefaultEnvId) ?? (s.Environments.Count == 1 ? s.Environments[0] : null);
            if (env == null)
            {
                InputNeeded?.Invoke(new NeedsInput(s.Environments.Count == 0
                    ? "Add your first EPM environment to get started."
                    : "Pick an environment (or set a default one).", null, spec));
                return;
            }

            // 2) App and cube
            var app = spec.App ?? env.DefaultApp ?? (env.Apps.Count == 1 ? env.Apps[0].Name : null);
            var appObj = env.FindApp(app);
            var cube = spec.Cube ?? (string.Equals(app, env.DefaultApp, StringComparison.OrdinalIgnoreCase) ? env.DefaultCube : null)
                       ?? (appObj?.Cubes.Count == 1 ? appObj.Cubes[0].Name : null);
            if (string.IsNullOrEmpty(app) || string.IsNullOrEmpty(cube))
            {
                InputNeeded?.Invoke(new NeedsInput($"Pick the application and cube for {env.Name}, then set them as the default.", env, spec));
                return;
            }

            // 3) Password
            var pwd = CredentialStore.ReadPassword(env.CredentialTarget);
            if (pwd == null)
            {
                InputNeeded?.Invoke(new NeedsInput($"Save the password for {env.Name} once. It goes into Windows Credential Manager.", env, spec));
                return;
            }

            if (!BridgeInstaller.IsInstalled)
            {
                InputNeeded?.Invoke(new NeedsInput("Install the Excel bridge once (Settings > Install Excel bridge).", env, spec));
                return;
            }

            // 4) Template and POV
            var template = s.FindTemplate(spec.TemplateId ?? env.DefaultTemplateId);
            var pov = s.FindPov(spec.PovId ?? env.DefaultPovId);

            var req = new LaunchRequest
            {
                EnvId = env.Id,
                EnvName = env.Name,
                SmartViewUrl = env.SmartViewUrl,
                ServerCandidates = env.ServerCandidates(),
                App = app,
                Cube = cube,
                User = env.Username,
                Password = pwd,
                GridTsv = template?.Grid ?? "",
                PovList = pov?.PovList ?? "",
                NewWorkbook = spec.NewWorkbook ?? s.NewWorkbookPerLaunch
            };

            var what = $"{env.Name} · {app}.{cube}" + (template != null ? $" · {template.Name}" : "") + (pov != null ? $" · POV {pov.Name}" : "");
            Log.Info($"Launching ad hoc: {what}");
            if (s.ShowNotifications) Notify?.Invoke("Preparing your sheet", what, false);

            var bridgeLog = System.IO.Path.Combine(Paths.Logs, "bridge.log");
            long logStart = System.IO.File.Exists(bridgeLog) ? new System.IO.FileInfo(bridgeLog).Length : 0;
            var sw = Stopwatch.StartNew();
            string result;
            try { result = await _excel.LaunchAsync(req); }
            finally { EchoBridgeLog(bridgeLog, logStart); }
            sw.Stop();

            var parts = result.Split('|');
            switch (parts[0])
            {
                case "OK":
                    var auth = parts.FirstOrDefault(x => x.StartsWith("auth="))?.Substring(5);
                    if (auth != null && auth != "0")
                        Log.Warn($"Basic-auth sign-in was refused (code {auth}), so Smart View used its own sign-in page. " +
                                 "Check the saved user name and password. SSO-only accounts can't sign in silently; see 'SSO accounts' in the guide.");
                    Log.Ok($"Ready in {sw.Elapsed.TotalSeconds:0.0}s{(parts.Length > 1 && parts[1] == "warm" ? " (warm start)" : "")}: {what}");
                    break;
                case "WARN":
                    Log.Warn($"Sheet is connected, but the {Part(parts, 1)} step returned {Part(parts, 2)}. Check the POV member names.");
                    break;
                default:
                    var step = Part(parts, 1);
                    var detail = Part(parts, 2);
                    var hint = step switch
                    {
                        "connect" => " Check the URL, user name and saved password (use the same user name you type on Oracle's sign-in page). If your tenant only allows SSO sign-in, see 'SSO accounts' in the setup guide.",
                        "retrieve" => " The connection worked but the retrieve failed. Try without a template, or check the template's member names.",
                        _ => ""
                    };
                    Log.Error($"Smart View {step} failed ({detail}).{hint}");
                    Notify?.Invoke("Launch failed", $"Smart View {step} failed ({detail}). See the Output panel.", true);
                    return;
            }

            s.AddRecent(new RecentLaunch { EnvId = env.Id, App = app, Cube = cube, TemplateId = template?.Id, PovId = pov?.Id });
            SettingsStore.Save(s);
            Changed?.Invoke();
        }
        catch (BridgeMissingException ex)
        {
            Log.Error(ex.Message);
            InputNeeded?.Invoke(new NeedsInput(ex.Message, null, spec));
        }
        catch (Exception ex)
        {
            Log.Error("Launch failed: " + ex.Message);
            Notify?.Invoke("Launch failed", ex.Message, true);
        }
        finally
        {
            _gate.Release();
            BusyChanged?.Invoke(false);
        }
    }

    /// <summary>Starts a hidden Excel already connected to the default cube, so the next launch only has to show it.</summary>
    public async Task PrepareWarmAsync()
    {
        var s = _settings();
        if (!s.WarmStart) return;
        var env = s.FindEnv(s.DefaultEnvId) ?? (s.Environments.Count == 1 ? s.Environments[0] : null);
        if (env?.DefaultApp == null || env.DefaultCube == null || !BridgeInstaller.IsInstalled) return;
        var pwd = CredentialStore.ReadPassword(env.CredentialTarget);
        if (pwd == null) return;
        if (System.Diagnostics.Process.GetProcessesByName("EXCEL").Length > 0)
        {
            Log.Info("Warm start skipped: Excel is already open.");
            return;
        }
        var req = new LaunchRequest
        {
            EnvId = env.Id, EnvName = env.Name, SmartViewUrl = env.SmartViewUrl, ServerCandidates = env.ServerCandidates(),
            App = env.DefaultApp, Cube = env.DefaultCube, User = env.Username, Password = pwd,
            GridTsv = s.FindTemplate(env.DefaultTemplateId)?.Grid ?? "",
            PovList = s.FindPov(env.DefaultPovId)?.PovList ?? "",
            NewWorkbook = true
        };
        try
        {
            Log.Info($"Warm start: preparing {env.Name} · {env.DefaultApp}.{env.DefaultCube} in the background…");
            await _excel.PrepareWarmAsync(req);
            Log.Ok("Warm start ready. Your next launch for this cube opens instantly.");
        }
        catch (Exception ex)
        {
            Log.Warn("Warm start failed, launches will still work normally: " + ex.Message);
        }
    }

    /// <summary>Copies what the bridge wrote during this launch into the Output panel.</summary>
    private static void EchoBridgeLog(string path, long from)
    {
        try
        {
            if (!System.IO.File.Exists(path)) return;
            using var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite);
            if (fs.Length <= from) return;
            fs.Seek(from, System.IO.SeekOrigin.Begin);
            using var r = new System.IO.StreamReader(fs, System.Text.Encoding.Default);
            string? line;
            while ((line = r.ReadLine()) != null)
                if (line.Length > 21) Log.Info("Bridge: " + line[21..]);
        }
        catch { }
    }

    private static string Part(string[] p, int i) => p.Length > i ? p[i] : "";
}
