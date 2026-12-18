using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using EpmLaunchpad.Interop;
using Microsoft.Win32;

namespace EpmLaunchpad.Services;

/// <summary>Passwords live in Windows Credential Manager (Generic credentials, "EPMLaunchpad/&lt;id&gt;").</summary>
public static class CredentialStore
{
    public static void Save(string target, string user, string password)
    {
        var bytes = System.Text.Encoding.Unicode.GetBytes(password);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var cred = new Native.CREDENTIAL
            {
                Type = Native.CRED_TYPE_GENERIC,
                TargetName = target,
                UserName = user,
                CredentialBlob = blob,
                CredentialBlobSize = (uint)bytes.Length,
                Persist = Native.CRED_PERSIST_LOCAL_MACHINE,
                Comment = "EPM Launchpad - Smart View sign-in"
            };
            if (!Native.CredWrite(ref cred, 0))
                throw new InvalidOperationException($"Could not save to Windows Credential Manager (error {Marshal.GetLastWin32Error()}).");
        }
        finally
        {
            Array.Clear(bytes);
            Marshal.FreeHGlobal(blob);
        }
    }

    public static string? ReadPassword(string target)
    {
        if (!Native.CredRead(target, Native.CRED_TYPE_GENERIC, 0, out var ptr)) return null;
        try
        {
            var c = Marshal.PtrToStructure<Native.CREDENTIAL>(ptr);
            return c.CredentialBlobSize == 0 ? "" : Marshal.PtrToStringUni(c.CredentialBlob, (int)c.CredentialBlobSize / 2);
        }
        finally { Native.CredFree(ptr); }
    }

    public static bool Exists(string target) => ReadPassword(target) != null;

    public static void Delete(string target) => Native.CredDelete(target, Native.CRED_TYPE_GENERIC, 0);
}

/// <summary>System-wide hotkeys through a message-only window.</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _src;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 0xB000;

    public HotkeyService()
    {
        var p = new HwndSourceParameters("EPMLaunchpadHotkeys") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 };
        _src = new HwndSource(p);
        _src.AddHook(WndProc);
    }

    public bool Register(string gesture, Action action, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(gesture)) { error = "empty"; return false; }
        if (!TryParse(gesture, out var mods, out var vk)) { error = $"'{gesture}' is not a valid shortcut"; return false; }
        int id = _nextId++;
        if (!Native.RegisterHotKey(_src.Handle, id, mods | 0x4000 /* MOD_NOREPEAT */, vk))
        {
            error = $"{gesture} is already used by another app";
            return false;
        }
        _actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_src.Handle, id);
        _actions.Clear();
    }

    public static bool TryParse(string gesture, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        Key? key = null;
        foreach (var raw in gesture.Split('+'))
        {
            var t = raw.Trim();
            switch (t.ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= 0x2; break;
                case "alt": mods |= 0x1; break;
                case "shift": mods |= 0x4; break;
                case "win": case "windows": mods |= 0x8; break;
                default:
                    if (t.Length == 1 && char.IsDigit(t[0])) key = Key.D0 + (t[0] - '0');
                    else if (Enum.TryParse<Key>(t, true, out var k)) key = k;
                    else return false;
                    break;
            }
        }
        if (key == null || mods == 0) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key.Value);
        return vk != 0;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && _actions.TryGetValue(wParam.ToInt32(), out var a))
        {
            handled = true;
            a();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _src.Dispose();
    }
}

/// <summary>Remembers the last browser window that had focus, so the tray icon can still find it.</summary>
public sealed class ForegroundTracker : IDisposable
{
    private static readonly string[] Browsers = { "msedge", "chrome", "firefox", "brave", "opera", "vivaldi", "iexplore" };
    private readonly Native.WinEventDelegate _proc;
    private readonly IntPtr _hook;
    public IntPtr LastBrowserWindow { get; private set; }

    public ForegroundTracker()
    {
        _proc = OnForeground;
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        var fg = Native.GetForegroundWindow();
        if (IsBrowser(fg)) LastBrowserWindow = fg;
    }

    private void OnForeground(IntPtr hook, uint evt, IntPtr hwnd, int idObj, int idChild, uint thread, uint time)
    {
        if (IsBrowser(hwnd)) LastBrowserWindow = hwnd;
    }

    public static bool IsBrowser(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            Native.GetWindowThreadProcessId(hwnd, out var pid);
            using var p = Process.GetProcessById((int)pid);
            return Browsers.Contains(p.ProcessName.ToLowerInvariant());
        }
        catch { return false; }
    }

    public IntPtr CurrentOrLastBrowser()
    {
        var fg = Native.GetForegroundWindow();
        if (IsBrowser(fg)) return fg;
        return Native.IsWindow(LastBrowserWindow) ? LastBrowserWindow : IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
    }
}

/// <summary>Reads the address bar of Edge, Chrome or Firefox through UI Automation.</summary>
public static class BrowserUrlReader
{
    public static string? TryRead(IntPtr hwnd, int timeoutMs = 2500)
    {
        if (hwnd == IntPtr.Zero) return null;
        var t = Task.Run(() => Read(hwnd));
        return t.Wait(timeoutMs) ? t.Result : null;
    }

    private static string? Read(IntPtr hwnd)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            // Firefox
            var ff = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "urlbar-input"));
            var v = ValueOf(ff);
            if (LooksLikeUrl(v)) return v;
            // Chromium: the omnibox is the first Edit in the tree.
            var edit = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            v = ValueOf(edit);
            if (LooksLikeUrl(v)) return v;
        }
        catch { }
        return null;
    }

    private static string? ValueOf(AutomationElement? e)
    {
        if (e == null) return null;
        return e.TryGetCurrentPattern(ValuePattern.Pattern, out var p) ? ((ValuePattern)p).Current.Value : null;
    }

    private static bool LooksLikeUrl(string? v) => !string.IsNullOrWhiteSpace(v) && v.Contains('.') && !v.Contains(' ');

    public static string HostOf(string url)
    {
        var s = url.Trim();
        if (!s.Contains("://")) s = "https://" + s;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) ? u.Host : "";
    }
}

/// <summary>One running copy. Later copies (shortcut, epmlaunchpad:// link) pass their arguments to it.</summary>
public static class SingleInstance
{
    private static Mutex? _mutex;
    private static string PipeName => "EPMLaunchpad.Pipe." + Environment.UserName;

    public static bool TryAcquire()
    {
        _mutex = new Mutex(true, @"Local\EPMLaunchpad.SingleInstance", out bool created);
        return created;
    }

    public static bool SendToPrimary(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(3000);
            using var w = new StreamWriter(c);
            w.WriteLine(JsonSerializer.Serialize(args));
            w.Flush();
            return true;
        }
        catch { return false; }
    }

    public static void Listen(Action<string[]> onArgs, CancellationToken ct)
    {
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await s.WaitForConnectionAsync(ct);
                    using var r = new StreamReader(s);
                    var line = await r.ReadLineAsync(ct);
                    var args = line == null ? null : JsonSerializer.Deserialize<string[]>(line);
                    if (args != null) onArgs(args);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Log.Warn("Pipe: " + ex.Message); await Task.Delay(500); }
            }
        }, ct);
    }
}

/// <summary>HKCU registrations: epmlaunchpad:// links and start with Windows. No admin rights needed.</summary>
public static class ShellIntegration
{
    public const string Scheme = "epmlaunchpad";
    private static string Exe => Environment.ProcessPath ?? "";

    public static void RegisterProtocol()
    {
        using var k = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Scheme}");
        k.SetValue("", "URL:EPM Launchpad");
        k.SetValue("URL Protocol", "");
        using (var icon = k.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{Exe}\",0");
        using var cmd = k.CreateSubKey(@"shell\open\command");
        cmd.SetValue("", $"\"{Exe}\" \"%1\"");
    }

    public static void SetStartWithWindows(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (on) k.SetValue("EPMLaunchpad", $"\"{Exe}\" --tray");
        else k.DeleteValue("EPMLaunchpad", false);
    }

    public static bool SmartViewInstalled()
    {
        string[] paths =
        {
            @"Software\Microsoft\Office\Excel\Addins\Hyperion.CommonAddin",
            @"Software\WOW6432Node\Microsoft\Office\Excel\Addins\Hyperion.CommonAddin"
        };
        foreach (var p in paths)
        {
            using var a = Registry.CurrentUser.OpenSubKey(p);
            if (a != null) return true;
            using var b = Registry.LocalMachine.OpenSubKey(p);
            if (b != null) return true;
        }
        return false;
    }

    /// <summary>Version of HsAddin.dll, if Smart View is in one of its usual folders.</summary>
    public static string? SmartViewVersion()
    {
        var roots = new[]
        {
            @"C:\Oracle\SmartView\bin",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Oracle\SmartView\bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Oracle\SmartView\bin"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Oracle\SmartView\bin")
        };
        foreach (var r in roots)
        {
            var f = Path.Combine(r, "HsAddin.dll");
            if (File.Exists(f)) return FileVersionInfo.GetVersionInfo(f).FileVersion + " (" + r + ")";
        }
        return null;
    }

    public const string Bookmarklet =
        "javascript:(function(){location.href='epmlaunchpad://launch?url='+encodeURIComponent(location.href);})();";
}
