using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using EpmLaunchpad.Models;

namespace EpmLaunchpad.Services;

public static class Paths
{
    public static readonly string Root = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EPMLaunchpad");
    public static string Settings => System.IO.Path.Combine(Root, "settings.json");
    public static string Logs => System.IO.Path.Combine(Root, "logs");
    public static string BridgeDir => System.IO.Path.Combine(Root, "bridge");
    /// <summary>Versioned file name, so a new bridge never clashes with an older one still open in Excel.</summary>
    public static string BridgeAddinVersioned => System.IO.Path.Combine(BridgeDir, $"EPMLaunchpad_v{BridgeInstaller.Version.Replace('.', '_')}.xlam");
    /// <summary>Name used by the manual install route in the setup guide.</summary>
    public static string BridgeAddinManual => System.IO.Path.Combine(BridgeDir, "EPMLaunchpad.xlam");
    /// <summary>The add-in to open: the current built one, else a manually installed one.</summary>
    public static string BridgeAddin => File.Exists(BridgeAddinVersioned) || !File.Exists(BridgeAddinManual) || File.Exists(BridgeVersionFile)
        ? BridgeAddinVersioned : BridgeAddinManual;
    public static string BridgeVersionFile => System.IO.Path.Combine(BridgeDir, "version.txt");

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(BridgeDir);
    }
}

public enum LogLevel { Info, Success, Warn, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public string LevelText => Level switch
    {
        LogLevel.Success => "OK",
        LogLevel.Warn => "WARN",
        LogLevel.Error => "ERROR",
        _ => "INFO"
    };
}

/// <summary>App log: shown in the Output panel and written to %APPDATA%\EPMLaunchpad\logs. Never log passwords.</summary>
public static class Log
{
    private static readonly object FileLock = new();
    public static ObservableCollection<LogEntry> Entries { get; } = new();
    public static event Action<LogEntry>? Added;

    public static void Info(string m) => Write(LogLevel.Info, m);
    public static void Ok(string m) => Write(LogLevel.Success, m);
    public static void Warn(string m) => Write(LogLevel.Warn, m);
    public static void Error(string m) => Write(LogLevel.Error, m);

    public static void Write(LogLevel level, string message)
    {
        var e = new LogEntry(DateTime.Now, level, message);
        try
        {
            lock (FileLock)
                File.AppendAllText(System.IO.Path.Combine(Paths.Logs, $"{e.Time:yyyyMMdd}.log"),
                    $"{e.Time:HH:mm:ss.fff} [{e.LevelText}] {message}{Environment.NewLine}");
        }
        catch { /* logging must never break the app */ }

        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null) return;
        d.BeginInvoke(() =>
        {
            Entries.Add(e);
            while (Entries.Count > 2000) Entries.RemoveAt(0);
            Added?.Invoke(e);
        });
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(Paths.Settings))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Paths.Settings), Opts) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            var backup = Paths.Settings + $".broken-{DateTime.Now:yyyyMMddHHmmss}";
            try { File.Copy(Paths.Settings, backup, true); } catch { }
            Log.Error($"Settings file could not be read ({ex.Message}). A copy was kept at {backup}.");
        }
        return new AppSettings();
    }

    public static void Save(AppSettings s)
    {
        var tmp = Paths.Settings + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opts));
        File.Move(tmp, Paths.Settings, true);
    }
}
