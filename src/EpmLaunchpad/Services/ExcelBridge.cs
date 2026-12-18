using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using EpmLaunchpad.Interop;
using Microsoft.Win32;

namespace EpmLaunchpad.Services;

public sealed class LaunchRequest
{
    public required string EnvId { get; init; }
    public required string EnvName { get; init; }
    public required string SmartViewUrl { get; init; }
    public required string ServerCandidates { get; init; }
    public required string App { get; init; }
    public required string Cube { get; init; }
    public required string User { get; init; }
    public required string Password { get; init; }
    public string FriendlyName => $"LP {EnvName} {App} {Cube}";
    public string GridTsv { get; init; } = "";
    public string PovList { get; init; } = "";
    public bool NewWorkbook { get; init; } = true;
    public string Key => $"{EnvId}|{App}|{Cube}|{GridTsv}|{PovList}".ToLowerInvariant();
}

public sealed class BridgeMissingException : Exception
{
    public BridgeMissingException() : base("The Excel bridge add-in is not installed yet. Open Settings and click 'Install Excel bridge'.") { }
}

/// <summary>Runs every COM call on one STA thread with a message filter, so Excel's "busy" replies are retried.</summary>
internal sealed class StaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();

    public StaWorker(string name)
    {
        var t = new Thread(Loop) { IsBackground = true, Name = name };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private void Loop()
    {
        MessageFilter.Register();
        try { foreach (var a in _queue.GetConsumingEnumerable()) a(); }
        finally { MessageFilter.Revoke(); }
    }

    public Task<T> Run<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}

/// <summary>Drives Excel and Smart View through late-bound COM and the bridge add-in.</summary>
public sealed class ExcelBridge : IDisposable
{
    private const int XlMinimized = -4140, XlNormal = -4143;
    private readonly StaWorker _sta = new("ExcelBridge");

    // Warm start: a hidden Excel with a sheet already connected and retrieved.
    private dynamic? _warmApp;
    private dynamic? _warmWb;
    private string? _warmKey;
    public string? WarmKey => _warmKey;

    public Task<string> LaunchAsync(LaunchRequest r) => _sta.Run(() => { var res = LaunchCore(r); Cleanup(); return res; });
    public Task<bool> PrepareWarmAsync(LaunchRequest r) => _sta.Run(() => { var ok = PrepareWarmCore(r); Cleanup(); return ok; });
    public Task<bool> DropWarmAsync() => _sta.Run(() => { DropWarm(); Cleanup(); return true; });
    public Task<string> CaptureActiveSheetAsync() => _sta.Run(() => { var res = CaptureCore(); Cleanup(); return res; });
    public Task<string> RetrieveActiveSheetAsync() => _sta.Run(() => { var res = RetrieveCore(); Cleanup(); return res; });
    public Task<bool> InstallBridgeAsync() => _sta.Run(() => { BridgeInstaller.InstallCore(); Cleanup(); return true; });

    // ------------------------------------------------------------------------------------------

    // ---- Launch pipeline ------------------------------------------------------------------
    //  1. Pick the Excel to use: warm one > the one we used last > the running one > a new one.
    //  2. Make sure it is responsive, Smart View is loaded and the bridge add-in is open.
    //  3. Know whether this Excel is already signed in to this pod (sessions we have seen succeed).
    //  4. Connect. If Oracle's sign-in page appears, LoginAutofill fills it in.
    //  5. If Smart View fails hard inside a busy Excel, mark that Excel and retry once in a fresh one.

    private dynamic? _preferred;                       // the Excel we last launched into
    private int _preferredPid;
    private readonly HashSet<string> _sessions = new(); // "pid|smartViewUrl" known to be signed in
    private readonly HashSet<int> _badPids = new();     // Excels where Smart View failed hard

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string LaunchCore(LaunchRequest r)
    {
        if (_warmApp != null && _warmKey == r.Key)
        {
            try
            {
                dynamic wa = _warmApp!;
                wa.Visible = true;
                wa.UserControl = true;
                _warmWb!.Activate();
                BringToFront(wa);
                Prefer(wa);
                ForgetWarm();
                Log.Info("Excel: warm instance, already connected.");
                return "OK|warm";
            }
            catch (Exception ex)
            {
                Log.Warn("Warm Excel was not usable, starting normally: " + ex.Message);
                DropWarm();
            }
        }

        var (app, how) = PickExcel();
        try
        {
            return LaunchInto(app, how, r);
        }
        catch (COMException ex) when (IsHardSmartViewFailure(ex))
        {
            int pid = PidOf(app);
            _badPids.Add(pid);
            _sessions.RemoveWhere(k => k.StartsWith(pid + "|"));
            Log.Warn($"Smart View failed inside this Excel ({ex.Message.Trim()}). Retrying once in a fresh Excel window…");
            try { app.DisplayAlerts = false; app.ActiveWorkbook?.Close(false); app.DisplayAlerts = true; } catch { }
            ReleasePreferred(quitIfHidden: false);
            dynamic fresh = NewExcel();
            Prefer(fresh);
            return LaunchInto(fresh, "new window (retry)", r);
        }
        catch (COMException ex) when ((uint)ex.HResult == 0x80010001)
        {
            throw new InvalidOperationException("Excel is busy: a cell is being edited or a dialog is open. Press Esc in Excel, then launch again.");
        }
    }

    private string LaunchInto(dynamic app, string how, LaunchRequest r)
    {
        int pid = PidOf(app);
        app.Visible = true;
        app.UserControl = true;
        EnsureSmartView(app);
        string bridge = EnsureBridgeOpen(app);

        var sessionKey = $"{pid}|{r.SmartViewUrl}".ToLowerInvariant();
        bool signedIn = _sessions.Contains(sessionKey);
        Log.Info($"Excel: {how} (pid {pid}) · Sign-in: " +
                 (signedIn ? "not needed, this Excel is already signed in to this pod" : "may be needed, it will be filled in automatically"));

        dynamic ws = PrepareSheet(app, r);
        BringToFront(app);
        string sheetName = ws.Name;
        Log.Info($"Connecting sheet '{sheetName}' to {r.App}.{r.Cube}…");
        string result = RunLaunch(app, bridge, sheetName, r);
        if (result.StartsWith("OK") || result.StartsWith("WARN")) _sessions.Add(sessionKey);
        else if (result.Contains("|connect|")) _sessions.Remove(sessionKey);
        Prefer(app);
        try { ws.Activate(); } catch { }
        BringToFront(app);
        return result;
    }

    private static bool IsHardSmartViewFailure(COMException ex) =>
        (uint)ex.HResult is 0x80020009 or 0x800706BE or 0x80010108 or 0x800706BA;

    /// <summary>Chooses which Excel to launch into and says why.</summary>
    private (dynamic app, string how) PickExcel()
    {
        if (_preferred != null)
        {
            try
            {
                if ((bool)_preferred.Visible && !_badPids.Contains(_preferredPid)) return (_preferred, "already open");
            }
            catch { }
            ReleasePreferred(quitIfHidden: true);
        }

        var running = ComHelper.TryGetActiveObject("Excel.Application");
        if (running != null)
        {
            dynamic ra = running;
            if (!_badPids.Contains(PidOf(ra))) return (ra, "already open");
            Log.Info("The open Excel had a Smart View failure earlier, so a new window is used.");
        }
        Log.Info("Starting Excel…");
        return (NewExcel(), "new window");
    }

    private static dynamic NewExcel()
    {
        var t = Type.GetTypeFromProgID("Excel.Application")
                ?? throw new InvalidOperationException("Excel is not installed (Excel.Application is not registered).");
        dynamic app = Activator.CreateInstance(t)!;
        app.Visible = true;
        app.UserControl = true;
        return app;
    }

    private void Prefer(dynamic app)
    {
        _preferred = app;
        _preferredPid = PidOf(app);
    }

    /// <summary>Drops our hold on the last-used Excel. If the user closed its window, it is hidden but alive: quit it.</summary>
    private void ReleasePreferred(bool quitIfHidden)
    {
        if (_preferred == null) return;
        try { if (quitIfHidden && !(bool)_preferred.Visible) _preferred.Quit(); } catch { }
        _preferred = null;
        _preferredPid = 0;
    }

    /// <summary>Runs every 20 s: lets go of an Excel the user has closed, so no hidden Excel stays behind.</summary>
    public void Housekeeping() => _sta.Run(() =>
    {
        if (_preferred != null)
        {
            bool alive;
            try { alive = (bool)_preferred.Visible; } catch { alive = false; }
            if (!alive) { ReleasePreferred(quitIfHidden: true); Cleanup(); }
        }
        _sessions.RemoveWhere(k => !ProcessAlive(int.Parse(k.Split('|')[0])));
        _badPids.RemoveWhere(p => !ProcessAlive(p));
        return true;
    });

    private static bool ProcessAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    private static int PidOf(dynamic app)
    {
        try
        {
            var hwnd = new IntPtr((long)app.Hwnd);
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            return (int)pid;
        }
        catch { return 0; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool PrepareWarmCore(LaunchRequest r)
    {
        DropWarm();
        var t = Type.GetTypeFromProgID("Excel.Application") ?? throw new InvalidOperationException("Excel is not installed.");
        dynamic app = Activator.CreateInstance(t)!;
        try
        {
            app.Visible = false;
            EnsureSmartView(app);
            string bridge = EnsureBridgeOpen(app);
            dynamic wb = app.Workbooks.Add();
            dynamic ws = wb.Worksheets.Item(1);
            ws.Name = SheetBaseName(r);
            string res = RunLaunch(app, bridge, (string)ws.Name, r);
            if (!res.StartsWith("OK") && !res.StartsWith("WARN"))
                throw new InvalidOperationException(res);
            _warmApp = app;
            _warmWb = wb;
            _warmKey = r.Key;
            _sessions.Add($"{PidOf(app)}|{r.SmartViewUrl}".ToLowerInvariant());
            return true;
        }
        catch
        {
            try { app.DisplayAlerts = false; app.Quit(); } catch { }
            throw;
        }
    }

    private void ForgetWarm()
    {
        _warmApp = null;
        _warmWb = null;
        _warmKey = null;
    }

    private void DropWarm()
    {
        if (_warmApp == null) return;
        try
        {
            _warmApp.DisplayAlerts = false;
            _warmWb?.Close(false);
            if (!(bool)_warmApp.Visible) _warmApp.Quit();
        }
        catch { }
        ForgetWarm();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string CaptureCore()
    {
        var o = ComHelper.TryGetActiveObject("Excel.Application") ?? throw new InvalidOperationException("Excel is not running.");
        dynamic app = o;
        dynamic ws = app.ActiveSheet ?? throw new InvalidOperationException("No active sheet in Excel.");
        dynamic ur = ws.UsedRange;
        int lastRow = Math.Min((int)ur.Row + (int)ur.Rows.Count - 1, 300);
        int lastCol = Math.Min((int)ur.Column + (int)ur.Columns.Count - 1, 60);
        dynamic rng = ws.Range(ws.Cells(1, 1), ws.Cells(lastRow, lastCol));
        object? v = rng.Value2;

        var lines = new List<string>();
        if (v is object[,] arr)
        {
            for (int r = arr.GetLowerBound(0); r <= arr.GetUpperBound(0); r++)
            {
                var cells = new List<string>();
                for (int c = arr.GetLowerBound(1); c <= arr.GetUpperBound(1); c++)
                    cells.Add(arr[r, c] is string s ? s.Replace("\t", " ").Replace("\n", " ") : ""); // numbers are data, not members
                while (cells.Count > 0 && cells[^1].Length == 0) cells.RemoveAt(cells.Count - 1);
                lines.Add(string.Join("\t", cells));
            }
        }
        else if (v is string single) lines.Add(single);

        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private string RetrieveCore()
    {
        var o = ComHelper.TryGetActiveObject("Excel.Application") ?? throw new InvalidOperationException("Excel is not running.");
        dynamic app = o;
        string bridge = EnsureBridgeOpen(app);
        object res = app.Run($"'{bridge}'!LP_Retrieve");
        return res?.ToString() ?? "ERR|retrieve|no result";
    }

    // ------------------------------------------------------------------------------------------

    /// <summary>Excel started through COM may skip COM add-ins. Make sure Smart View is connected.</summary>
    private static void EnsureSmartView(dynamic app)
    {
        try
        {
            dynamic addins = app.COMAddIns;
            int n = addins.Count;
            bool found = false;
            for (int i = 1; i <= n; i++)
            {
                dynamic a = addins.Item(i);
                string pid = a.ProgId;
                if (pid.Contains("Hyperion", StringComparison.OrdinalIgnoreCase) || pid.Contains("SmartView", StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    if (!(bool)a.Connect)
                    {
                        a.Connect = true;
                        Log.Info("Loaded the Smart View add-in in Excel.");
                    }
                }
            }
            if (!found) Log.Warn("Smart View was not found in Excel's COM add-ins. Is Smart View installed for this user?");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not check the Smart View add-in: " + ex.Message);
        }
    }

    private static string EnsureBridgeOpen(dynamic app)
    {
        if (!File.Exists(Paths.BridgeAddin)) throw new BridgeMissingException();
        string name = Path.GetFileName(Paths.BridgeAddin);
        try
        {
            dynamic wb = app.Workbooks.Item(name);
            return (string)wb.Name;
        }
        catch { }
        dynamic opened = app.Workbooks.Open(Paths.BridgeAddin, 0, true);
        return (string)opened.Name;
    }

    private static string SheetBaseName(LaunchRequest r)
    {
        var raw = $"{r.Cube} adhoc";
        foreach (var ch in new[] { '[', ']', ':', '*', '?', '/', '\\', '\'' }) raw = raw.Replace(ch, '_');
        return raw.Length > 28 ? raw[..28] : raw;
    }

    private static dynamic PrepareSheet(dynamic app, LaunchRequest r)
    {
        dynamic? wb = null;
        bool newWb = r.NewWorkbook;
        if (!newWb)
        {
            try { wb = app.ActiveWorkbook; } catch { wb = null; }
            if (wb == null) newWb = true;
        }

        dynamic ws;
        if (newWb)
        {
            wb = app.Workbooks.Add();
            ws = wb.Worksheets.Item(1);
        }
        else
        {
            dynamic sheets = wb!.Worksheets;
            ws = sheets.Add(Type.Missing, sheets.Item(sheets.Count));
        }

        var baseName = SheetBaseName(r);
        var name = baseName;
        for (int i = 2; SheetExists(wb!, name) && i < 100; i++) name = $"{baseName} {i}";
        try { ws.Name = name; } catch { /* keep Excel's default name */ }
        return ws;
    }

    private static bool SheetExists(dynamic wb, string name)
    {
        try { dynamic s = wb.Worksheets.Item(name); return s != null; }
        catch { return false; }
    }

    private static string RunLaunch(dynamic app, string bridge, string sheetName, LaunchRequest r)
    {
        // While Smart View connects, fill in Oracle's sign-in page if it appears.
        using var cts = new CancellationTokenSource();
        Task? watcher = null;
        try
        {
            var hwnd = new IntPtr((long)app.Hwnd);
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid != 0) watcher = LoginAutofill.Watch((int)pid, r.User, r.Password, cts.Token);
        }
        catch (Exception ex) { Log.Info("Sign-in helper not started: " + ex.Message); }

        try
        {
            object res = app.Run($"'{bridge}'!LP_Launch", sheetName, r.SmartViewUrl, r.ServerCandidates, r.App, r.Cube,
                                 r.User, r.Password, r.FriendlyName, r.GridTsv, r.PovList);
            return res?.ToString() ?? "ERR|run|no result from the bridge";
        }
        finally
        {
            cts.Cancel();
            try { watcher?.Wait(2000); } catch { }
        }
    }

    private static void BringToFront(dynamic app)
    {
        try { if ((int)app.WindowState == XlMinimized) app.WindowState = XlNormal; } catch { }
        try
        {
            var hwnd = new IntPtr((long)app.Hwnd);
            Native.ForceForeground(hwnd);
        }
        catch { }
    }

    private static void Cleanup()
    {
        // Releases COM references held by finished calls so Excel can close normally later.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    public void Dispose()
    {
        try { DropWarmAsync().Wait(5000); } catch { }
        _sta.Dispose();
    }
}

/// <summary>
/// Builds %APPDATA%\EPMLaunchpad\bridge\EPMLaunchpad.xlam from the embedded VBA module.
/// Excel only lets a program add VBA when "Trust access to the VBA project object model" is on,
/// so it is switched on for the few seconds the build takes and then put back as it was.
/// </summary>
public static class BridgeInstaller
{
    public const string Version = "1.4.0";

    /// <summary>True when the add-in file is in place (built by the app or installed by hand).</summary>
    public static bool IsInstalled => File.Exists(Paths.BridgeAddin);

    /// <summary>An older bridge built by the app is on disk, but not the current one: rebuild it.</summary>
    public static bool NeedsUpgrade => File.Exists(Paths.BridgeVersionFile) && !File.Exists(Paths.BridgeAddinVersioned);

    public static string ExportBas(string dir)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "EPMLaunchpadBridge.bas");
        using var s = typeof(BridgeInstaller).Assembly.GetManifestResourceStream("EPMLaunchpadBridge.bas")
                      ?? throw new InvalidOperationException("Bridge module missing from the app.");
        using var reader = new StreamReader(s);
        var text = reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
        File.WriteAllText(path, text, Encoding.ASCII);
        return path;
    }

    internal static void InstallCore()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "EPMLaunchpad");
        var bas = ExportBas(tempDir);
        var restore = EnableVbomTemporarily();
        dynamic? app = null;
        try
        {
            var t = Type.GetTypeFromProgID("Excel.Application") ?? throw new InvalidOperationException("Excel is not installed.");
            app = Activator.CreateInstance(t)!;
            app.Visible = false;
            app.DisplayAlerts = false;
            dynamic wb = app.Workbooks.Add();
            try
            {
                dynamic comps = wb.VBProject.VBComponents;
                comps.Import(bas);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Excel did not allow the bridge to be added. In Excel go to File > Options > Trust Center > Trust Center Settings > Macro Settings, " +
                    "tick 'Trust access to the VBA project object model', then try again. (Your IT policy may block this; see the setup guide for the manual route.) " +
                    "Details: " + ex.Message, ex);
            }

            var target = Paths.BridgeAddinVersioned;
            if (File.Exists(target))
            {
                try { File.Delete(target); }
                catch { throw new InvalidOperationException("The bridge add-in is in use. Close all Excel windows and try again."); }
            }
            wb.SaveAs(target, 55); // xlOpenXMLAddIn
            wb.Close(false);
            File.WriteAllText(Paths.BridgeVersionFile, Version);
            Log.Ok($"Excel bridge {Version} installed at {target}");
        }
        finally
        {
            try { app?.Quit(); } catch { }
            app = null;
            restore();
            try { File.Delete(bas); } catch { }
        }
    }

    private static Action EnableVbomTemporarily()
    {
        var changes = new List<(string path, object? old)>();
        var versions = new List<string>();
        using (var office = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office"))
        {
            if (office != null)
                versions.AddRange(office.GetSubKeyNames().Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^\d+\.\d$")));
        }
        if (!versions.Contains("16.0")) versions.Add("16.0");

        foreach (var ver in versions)
        {
            using var excelKey = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Office\{ver}\Excel");
            if (excelKey == null && ver != "16.0") continue;
            var path = $@"Software\Microsoft\Office\{ver}\Excel\Security";
            using var k = Registry.CurrentUser.CreateSubKey(path);
            changes.Add((path, k.GetValue("AccessVBOM")));
            k.SetValue("AccessVBOM", 1, RegistryValueKind.DWord);
        }

        return () =>
        {
            foreach (var (path, old) in changes)
            {
                try
                {
                    using var k = Registry.CurrentUser.CreateSubKey(path);
                    if (old == null) k.DeleteValue("AccessVBOM", false);
                    else k.SetValue("AccessVBOM", old, RegistryValueKind.DWord);
                }
                catch { }
            }
        };
    }
}
