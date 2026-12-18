using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

namespace EpmLaunchpad.Services;

/// <summary>
/// Watches Excel while Smart View connects. When Smart View shows Oracle's web sign-in page
/// (its "Login" window), fills in the saved user name and password and clicks Sign In.
/// Only acts on windows owned by the Excel process being driven, and only on Oracle pages.
/// </summary>
public static class LoginAutofill
{
    public static Task Watch(int excelPid, string user, string password, CancellationToken ct) => Task.Run(async () =>
    {
        var lastFill = new Dictionary<IntPtr, DateTime>();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var hwnd in TopWindows(excelPid))
                {
                    if (lastFill.TryGetValue(hwnd, out var t) && DateTime.Now - t < TimeSpan.FromSeconds(8)) continue;
                    if (TryFill(hwnd, user, password)) lastFill[hwnd] = DateTime.Now;
                }
            }
            catch (Exception ex) { Log.Info("Sign-in helper: " + ex.Message); }
            try { await Task.Delay(400, ct); } catch (OperationCanceledException) { break; }
        }
    }, ct);

    private static List<IntPtr> TopWindows(int pid)
    {
        var list = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p == pid && IsWindowVisible(h))
            {
                var sb = new StringBuilder(256);
                GetWindowText(h, sb, sb.Capacity);
                var title = sb.ToString();
                if (title.Contains("Login", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Sign", StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Oracle", StringComparison.OrdinalIgnoreCase))
                    list.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static bool TryFill(IntPtr hwnd, string user, string password)
    {
        var root = AutomationElement.FromHandle(hwnd);

        var pwd = root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsPasswordProperty, true)));
        if (pwd == null) return false;              // page not loaded yet, or not a sign-in page

        if (!IsOraclePage(root)) { Log.Warn("A sign-in window opened that is not an Oracle page, so it was left alone."); return true; }

        // The user name box is the last plain text box before the password box.
        AutomationElement? userBox = null;
        var edits = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        foreach (AutomationElement e in edits)
        {
            if (Automation.Compare(e, pwd)) break;
            if (!e.Current.IsPassword && e.Current.IsEnabled) userBox = e;
        }

        if (userBox != null) SetText(userBox, user);
        SetText(pwd, password);

        var signIn = root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, "Sign In", PropertyConditionFlags.IgnoreCase)));
        if (signIn != null && signIn.TryGetCurrentPattern(InvokePattern.Pattern, out var inv))
            ((InvokePattern)inv).Invoke();
        else
        {
            pwd.SetFocus();
            SendKey(0x0D); // Enter
        }
        Log.Info("Filled in Oracle's sign-in page with the saved credentials.");
        return true;
    }

    /// <summary>The page must be on an oraclecloud.com host (checked through the document address when the browser exposes it).</summary>
    private static bool IsOraclePage(AutomationElement root)
    {
        var docs = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        foreach (AutomationElement d in docs)
        {
            if (!d.TryGetCurrentPattern(ValuePattern.Pattern, out var vp)) continue;
            var url = ((ValuePattern)vp).Current.Value;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) continue;
            return u.Scheme == "https" && (u.Host.EndsWith(".oraclecloud.com", StringComparison.OrdinalIgnoreCase)
                                           || u.Host.EndsWith(".oracle.com", StringComparison.OrdinalIgnoreCase));
        }
        // Address not exposed: accept only if the page says Oracle somewhere.
        var oracle = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Oracle Cloud Account Sign In"));
        return oracle != null;
    }

    private static void SetText(AutomationElement box, string text)
    {
        try
        {
            if (box.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
            {
                ((ValuePattern)vp).SetValue(text);
                return;
            }
        }
        catch { /* some pages refuse SetValue on password boxes; type instead */ }

        box.SetFocus();
        Thread.Sleep(80);
        SendKeyCombo(0x11, 0x41);   // Ctrl+A to replace anything already there
        TypeUnicode(text);
    }

    // ---- keyboard ----------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public MOUSEINPUT mi; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    private const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } }
    };

    private static void TypeUnicode(string text)
    {
        var inputs = new List<INPUT>();
        foreach (var ch in text)
        {
            inputs.Add(Key(0, ch, KEYEVENTF_UNICODE));
            inputs.Add(Key(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
        }
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static void SendKey(ushort vk) =>
        SendInput(2, new[] { Key(vk, 0, 0), Key(vk, 0, KEYEVENTF_KEYUP) }, Marshal.SizeOf<INPUT>());

    private static void SendKeyCombo(ushort mod, ushort vk) =>
        SendInput(4, new[] { Key(mod, 0, 0), Key(vk, 0, 0), Key(vk, 0, KEYEVENTF_KEYUP), Key(mod, 0, KEYEVENTF_KEYUP) }, Marshal.SizeOf<INPUT>());

    // ---- windows -----------------------------------------------------------------------

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
}
