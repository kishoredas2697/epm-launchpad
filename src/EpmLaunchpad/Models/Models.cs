using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EpmLaunchpad.Models;

/// <summary>One EPM Cloud pod (for example Dev, Test or Prod). Passwords are never stored here.</summary>
public sealed class EpmEnvironment
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New environment";
    /// <summary>https://host only. Paths are added as needed.</summary>
    public string BaseUrl { get; set; } = "";
    public string Username { get; set; } = "";
    /// <summary>Path of the Smart View provider on the host.</summary>
    public string SmartViewPath { get; set; } = "/HyperionPlanning/SmartView";
    /// <summary>Server name used in URL|server|app|cube. Empty = try the host name, then common fallbacks.</summary>
    public string ServerName { get; set; } = "";
    /// <summary>Comma separated host patterns (wildcards allowed) used to recognise this pod in the browser. Empty = the host of BaseUrl.</summary>
    public string HostMatch { get; set; } = "";
    public string? DefaultApp { get; set; }
    public string? DefaultCube { get; set; }
    public string? DefaultTemplateId { get; set; }
    public string? DefaultPovId { get; set; }
    public string Color { get; set; } = "#3574F0";
    public List<EpmApp> Apps { get; set; } = new();
    public DateTime? MetadataRefreshed { get; set; }

    [JsonIgnore] public string Host => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u) ? u.Host : "";
    [JsonIgnore] public string SmartViewUrl => BaseUrl.TrimEnd('/') + (string.IsNullOrWhiteSpace(SmartViewPath) ? "/HyperionPlanning/SmartView" : "/" + SmartViewPath.Trim().TrimStart('/'));
    [JsonIgnore] public string CredentialTarget => "EPMLaunchpad/" + Id;

    public static string NormalizeBaseUrl(string input)
    {
        var s = (input ?? "").Trim();
        if (s.Length == 0) return "";
        if (!s.Contains("://")) s = "https://" + s;
        return Uri.TryCreate(s, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Authority}" : s;
    }

    /// <summary>Server names to try, in order, when connecting by connection string.</summary>
    public string ServerCandidates()
    {
        var list = new List<string>();
        void Add(string? v) { if (!string.IsNullOrWhiteSpace(v) && !list.Contains(v.Trim(), StringComparer.OrdinalIgnoreCase)) list.Add(v.Trim()); }
        Add(ServerName);
        Add(Host);
        Add("Planning");
        return string.Join(";", list);
    }

    public bool MatchesHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var patterns = string.IsNullOrWhiteSpace(HostMatch) ? new[] { Host } : HostMatch.Split(',', ';', ' ');
        foreach (var raw in patterns)
        {
            var p = raw.Trim();
            if (p.Length == 0) continue;
            var rx = "^" + Regex.Escape(p).Replace("\\*", ".*") + "$";
            if (Regex.IsMatch(host, rx, RegexOptions.IgnoreCase)) return true;
        }
        return false;
    }

    public EpmApp? FindApp(string? name) => Apps.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed class EpmApp
{
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public List<EpmCube> Cubes { get; set; } = new();
    public EpmCube? FindCube(string? name) => Cubes.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
}

public sealed class EpmCube
{
    public string Name { get; set; } = "";
    public bool IsAso { get; set; }
    public List<string> Dimensions { get; set; } = new();
}

/// <summary>A starting grid laid down before the first retrieve. Rows by line, cells by tab.</summary>
public sealed class GridTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New template";
    public string Description { get; set; } = "";
    public string Grid { get; set; } = "";
    /// <summary>Optional: only offer this template for this cube.</summary>
    public string? Cube { get; set; }
    public override string ToString() => Name;
}

/// <summary>A saved point of view, applied with HypSetPOV after the first retrieve.</summary>
public sealed class PovPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New POV";
    public string? EnvId { get; set; }
    public string? App { get; set; }
    public string? Cube { get; set; }
    /// <summary>Each entry is Dimension#Member.</summary>
    public List<string> Members { get; set; } = new();
    [JsonIgnore] public string PovList => string.Join(";", Members.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()));
    public override string ToString() => Name;
}

public sealed class RecentLaunch
{
    public string EnvId { get; set; } = "";
    public string App { get; set; } = "";
    public string Cube { get; set; } = "";
    public string? TemplateId { get; set; }
    public string? PovId { get; set; }
    public DateTime When { get; set; } = DateTime.Now;
}

public sealed class AppSettings
{
    public List<EpmEnvironment> Environments { get; set; } = new();
    public List<GridTemplate> Templates { get; set; } = new();
    public List<PovPreset> Povs { get; set; } = new();
    public List<RecentLaunch> Recent { get; set; } = new();
    public string? DefaultEnvId { get; set; }
    public string QuickLaunchHotkey { get; set; } = "Ctrl+Alt+E";
    public string ShowWindowHotkey { get; set; } = "Ctrl+Alt+Shift+E";
    public bool DetectFromBrowser { get; set; } = true;
    public bool NewWorkbookPerLaunch { get; set; } = true;
    public bool TrayClickLaunches { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimized { get; set; } = true;
    public bool WarmStart { get; set; } = false;
    public bool ShowNotifications { get; set; } = true;

    public EpmEnvironment? FindEnv(string? id) => Environments.FirstOrDefault(e => e.Id == id);
    public GridTemplate? FindTemplate(string? id) => Templates.FirstOrDefault(t => t.Id == id);
    public PovPreset? FindPov(string? id) => Povs.FirstOrDefault(p => p.Id == id);

    public void AddRecent(RecentLaunch r)
    {
        Recent.RemoveAll(x => x.EnvId == r.EnvId && string.Equals(x.App, r.App, StringComparison.OrdinalIgnoreCase)
                              && string.Equals(x.Cube, r.Cube, StringComparison.OrdinalIgnoreCase)
                              && x.TemplateId == r.TemplateId && x.PovId == r.PovId);
        Recent.Insert(0, r);
        if (Recent.Count > 8) Recent.RemoveRange(8, Recent.Count - 8);
    }
}
