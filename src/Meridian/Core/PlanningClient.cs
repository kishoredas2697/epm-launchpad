using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Meridian.Core
{
    public sealed class MemberInfo
    {
        public string Name { get; set; }
        public string Alias { get; set; }
        public int Level { get; set; }
        public string Display => string.IsNullOrEmpty(Alias) || Alias == Name ? Name : Name + "  -  " + Alias;
        public override string ToString() => Display;
    }

    /// <summary>One axis of a data slice: the dimensions in it and, per dimension, the member expressions.</summary>
    public sealed class AxisDef
    {
        public List<string> Dimensions { get; } = new List<string>();
        public List<List<string>> Members { get; } = new List<List<string>>();
    }

    public sealed class SliceResult
    {
        public List<string> PovDimensions { get; set; } = new List<string>();
        public List<string> RowDimensions { get; set; } = new List<string>();
        /// <summary>Column header rows (one per column dimension), each with one entry per data column.</summary>
        public List<List<string>> ColumnHeaders { get; set; } = new List<List<string>>();
        public List<List<string>> RowHeaders { get; set; } = new List<List<string>>();
        public List<List<string>> Data { get; set; } = new List<List<string>>();
    }

    public sealed class PlanningException : Exception
    {
        public HttpStatusCode? Status { get; }
        public PlanningException(string message, HttpStatusCode? status = null) : base(message) { Status = status; }
    }

    /// <summary>Planning REST v3 client (Basic Auth over HTTPS). Mirrors the Launchpad's EpmRestClient, plus exportdataslice.</summary>
    public sealed class PlanningClient : IDisposable
    {
        private readonly HttpClient _http;

        static PlanningClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public PlanningClient(EpmEnvironment env, string password)
        {
            _http = new HttpClient { BaseAddress = new Uri(env.BaseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(env.Username + ":" + password));
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        private const string Root = "HyperionPlanning/rest/v3/";

        private static string E(string s) => Uri.EscapeDataString(s);

        private async Task<JToken> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            HttpResponseMessage resp;
            try { resp = await _http.SendAsync(req, ct).ConfigureAwait(true); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new PlanningException("The request timed out."); }
            catch (HttpRequestException ex) { throw new PlanningException("Could not reach the server: " + (ex.InnerException?.Message ?? ex.Message)); }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
                if (!resp.IsSuccessStatusCode)
                {
                    string detail = null;
                    try { var j = JObject.Parse(body); detail = (string)j["detail"] ?? (string)j["message"] ?? (string)j["error"]; } catch { }
                    if (resp.StatusCode == HttpStatusCode.Unauthorized)
                        throw new PlanningException("Sign-in was refused (401). Check the user name and password. SSO-only pods may need OAuth, which is not in v1.", resp.StatusCode);
                    throw new PlanningException(((int)resp.StatusCode) + " " + resp.ReasonPhrase + (detail != null ? ": " + detail : ""), resp.StatusCode);
                }
                if (string.IsNullOrWhiteSpace(body)) return new JObject();
                try { return JToken.Parse(body); }
                catch (JsonException) { throw new PlanningException("The server did not return JSON. The pod may redirect to a browser sign-in page (SSO)."); }
            }
        }

        private Task<JToken> GetAsync(string path, CancellationToken ct) => SendAsync(new HttpRequestMessage(HttpMethod.Get, Root + path), ct);

        private static IEnumerable<JToken> Items(JToken t)
        {
            if (t is JArray a) return a;
            if (t is JObject o && o["items"] is JArray i) return i;
            return Enumerable.Empty<JToken>();
        }

        public async Task<List<string>> GetApplicationsAsync(CancellationToken ct)
        {
            var d = await GetAsync("applications", ct).ConfigureAwait(true);
            return Items(d).Select(x => (string)x["name"]).Where(n => !string.IsNullOrEmpty(n)).ToList();
        }

        public async Task<List<string>> GetCubesAsync(string app, CancellationToken ct)
        {
            var d = await GetAsync("applications/" + E(app) + "/plantypes", ct).ConfigureAwait(true);
            return Items(d).Select(x => (string)x["name"]).Where(n => !string.IsNullOrEmpty(n)).ToList();
        }

        public async Task<List<string>> GetDimensionsAsync(string app, string cube, CancellationToken ct)
        {
            var list = new List<string>();
            for (var offset = 0; offset < 5000; offset += 100)
            {
                var d = await GetAsync("applications/" + E(app) + "/plantypes/" + E(cube) + "/dimensions?offset=" + offset + "&limit=100", ct).ConfigureAwait(true);
                var page = Items(d).Select(x => (string)x["name"] ?? (string)x["dimName"]).Where(n => !string.IsNullOrEmpty(n)).ToList();
                list.AddRange(page);
                if (page.Count < 100) break;
            }
            return list;
        }

        /// <summary>
        /// Member list of a dimension through "Get Dimension Details" (plantypes/{cube}/dimensions/{dim}).
        /// The response nesting is read leniently: any object with a name is a member, children are nested "children"/"members".
        /// </summary>
        public async Task<List<MemberInfo>> GetMembersAsync(string app, string cube, string dimension, CancellationToken ct)
        {
            var d = await GetAsync("applications/" + E(app) + "/plantypes/" + E(cube) + "/dimensions/" + E(dimension), ct).ConfigureAwait(true);
            var result = new List<MemberInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Walk(d, 0, result, seen);
            return result;
        }

        private static readonly string[] NameKeys = { "name", "memberName", "Member Name", "Name" };
        private static readonly string[] AliasKeys = { "alias", "aliasName", "Alias", "Alias Name" };
        private static readonly string[] ChildKeys = { "children", "Children", "members", "Members", "hierarchy" };

        private static void Walk(JToken t, int level, List<MemberInfo> acc, HashSet<string> seen)
        {
            if (t is JArray arr) { foreach (var x in arr) Walk(x, level, acc, seen); return; }
            if (!(t is JObject o)) return;

            var name = NameKeys.Select(k => o[k]).Where(v => v != null && v.Type == JTokenType.String).Select(v => (string)v).FirstOrDefault();
            var next = level;
            if (!string.IsNullOrEmpty(name))
            {
                if (seen.Add(name))
                {
                    var alias = AliasKeys.Select(k => o[k]).Where(v => v != null && v.Type == JTokenType.String).Select(v => (string)v).FirstOrDefault();
                    acc.Add(new MemberInfo { Name = name, Alias = alias, Level = level });
                }
                next = level + 1;
            }
            var found = false;
            foreach (var k in ChildKeys)
                if (o[k] != null && (o[k] is JArray || o[k] is JObject)) { Walk(o[k], next, acc, seen); found = true; }
            if (!found && string.IsNullOrEmpty(name))
                foreach (var p in o.Properties()) if (p.Value is JArray || p.Value is JObject) Walk(p.Value, level, acc, seen);
        }

        public async Task<SliceResult> ExportDataSliceAsync(string app, string cube, AxisDef pov, AxisDef rows, AxisDef cols, bool suppressMissing, CancellationToken ct)
        {
            var grid = new JObject
            {
                ["suppressMissingBlocks"] = suppressMissing,
                ["suppressMissingRows"] = suppressMissing,
                ["suppressMissingColumns"] = suppressMissing,
                ["pov"] = Axis(pov),
                ["columns"] = new JArray(Axis(cols)),
                ["rows"] = new JArray(Axis(rows)),
            };
            var body = new JObject { ["exportPlanningData"] = false, ["gridDefinition"] = grid };
            var req = new HttpRequestMessage(HttpMethod.Post, Root + "applications/" + E(app) + "/plantypes/" + E(cube) + "/exportdataslice")
            {
                Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json")
            };
            var d = await SendAsync(req, ct).ConfigureAwait(true) as JObject;
            if (d == null) throw new PlanningException("Unexpected response from exportdataslice.");

            var r = new SliceResult { PovDimensions = pov.Dimensions.ToList(), RowDimensions = rows.Dimensions.ToList() };
            if (d["columns"] is JArray colArr)
                foreach (var c in colArr) r.ColumnHeaders.Add(c is JArray ca ? ca.Select(x => (string)x ?? "").ToList() : new List<string> { (string)c ?? "" });
            if (d["rows"] is JArray rowArr)
                foreach (var row in rowArr)
                {
                    r.RowHeaders.Add(((row["headers"] as JArray) ?? new JArray()).Select(x => (string)x ?? "").ToList());
                    r.Data.Add(((row["data"] as JArray) ?? new JArray()).Select(x => x == null || x.Type == JTokenType.Null ? null : (string)x).ToList());
                }
            return r;
        }

        private static JObject Axis(AxisDef a) => new JObject
        {
            ["dimensions"] = new JArray(a.Dimensions),
            ["members"] = new JArray(a.Members.Select(m => new JArray(m)))
        };

        public void Dispose() => _http.Dispose();
    }
}
