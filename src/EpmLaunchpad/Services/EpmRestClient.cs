using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EpmLaunchpad.Models;

namespace EpmLaunchpad.Services;

/// <summary>Reads applications, cubes and dimensions through the Planning REST API (v3) to fill the explorer tree.</summary>
public sealed class EpmRestClient : IDisposable
{
    private readonly HttpClient _http;

    public EpmRestClient(EpmEnvironment env, string password)
    {
        _http = new HttpClient { BaseAddress = new Uri(env.BaseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(45) };
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{env.Username}:{password}"));
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("EPMLaunchpad/1.0");
    }

    private async Task<JsonDocument> GetAsync(string path, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(path, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var hint = (int)resp.StatusCode == 401
                ? " Check the user name and password. Accounts that can only sign in through SSO cannot use the REST API or silent Smart View login."
                : "";
            throw new HttpRequestException($"{(int)resp.StatusCode} {resp.ReasonPhrase} for {path}.{hint}");
        }
        var s = await resp.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(s, cancellationToken: ct);
    }

    private static IEnumerable<JsonElement> Items(JsonDocument d)
        => d.RootElement.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().ToList()
            : Enumerable.Empty<JsonElement>();

    private static string? Str(JsonElement e, params string[] names)
    {
        foreach (var n in names)
            if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
        return null;
    }

    public async Task<List<EpmApp>> GetApplicationsAsync(CancellationToken ct = default)
    {
        using var d = await GetAsync("HyperionPlanning/rest/v3/applications", ct);
        return Items(d).Select(i => new EpmApp { Name = Str(i, "name") ?? "", Type = Str(i, "type", "appType") })
                       .Where(a => a.Name.Length > 0).ToList();
    }

    public async Task<List<EpmCube>> GetCubesAsync(string app, CancellationToken ct = default)
    {
        using var d = await GetAsync($"HyperionPlanning/rest/v3/applications/{Uri.EscapeDataString(app)}/plantypes", ct);
        var list = new List<EpmCube>();
        foreach (var i in Items(d))
        {
            var name = Str(i, "cubeName", "planTypeName", "name");
            if (string.IsNullOrEmpty(name)) continue;
            bool aso = i.TryGetProperty("cubeType", out var ct2) && ct2.ValueKind == JsonValueKind.Number && ct2.GetInt32() != 0;
            list.Add(new EpmCube { Name = name, IsAso = aso });
        }
        return list;
    }

    public async Task<List<string>> GetDimensionsAsync(string app, string cube, CancellationToken ct = default)
    {
        var result = new List<string>();
        int offset = 0;
        while (true)
        {
            using var d = await GetAsync(
                $"HyperionPlanning/rest/v3/applications/{Uri.EscapeDataString(app)}/plantypes/{Uri.EscapeDataString(cube)}/dimensions?offset={offset}&limit=100&fields=name", ct);
            var page = Items(d).Select(i => Str(i, "name")).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).ToList();
            result.AddRange(page);
            bool more = d.RootElement.TryGetProperty("hasMore", out var hm) && hm.ValueKind == JsonValueKind.True;
            if (!more || page.Count == 0) break;
            offset += page.Count;
        }
        return result;
    }

    /// <summary>Loads every app and cube, and dimensions where the pod supports it. Keeps going if a single call fails.</summary>
    public async Task<List<EpmApp>> LoadTreeAsync(CancellationToken ct = default)
    {
        var apps = await GetApplicationsAsync(ct);
        foreach (var a in apps)
        {
            try { a.Cubes = await GetCubesAsync(a.Name, ct); }
            catch (Exception ex) { Log.Warn($"Cubes for {a.Name}: {ex.Message}"); continue; }
            foreach (var c in a.Cubes)
            {
                try { c.Dimensions = await GetDimensionsAsync(a.Name, c.Name, ct); }
                catch (Exception ex) { Log.Info($"Dimensions for {a.Name}.{c.Name} not loaded ({ex.Message})."); }
            }
        }
        return apps;
    }

    public void Dispose() => _http.Dispose();
}
