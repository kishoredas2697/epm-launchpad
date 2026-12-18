using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Meridian.Core
{
    public sealed class EpmEnvironment
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "New environment";
        /// <summary>https://host only.</summary>
        public string BaseUrl { get; set; } = "";
        public string Username { get; set; } = "";
        /// <summary>Dev, Test or Prod. Prod gets a red badge.</summary>
        public string Kind { get; set; } = "Dev";
        public string DefaultApp { get; set; }
        public string DefaultCube { get; set; }

        [JsonIgnore] public string CredentialTarget => "Meridian/" + Id;
        [JsonIgnore] public bool IsProd => string.Equals(Kind, "Prod", StringComparison.OrdinalIgnoreCase);
        [JsonIgnore] public string Host => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u) ? u.Host : BaseUrl;

        public static string NormalizeBaseUrl(string input)
        {
            input = (input ?? "").Trim();
            if (input.Length == 0) return "";
            if (!input.Contains("://")) input = "https://" + input;
            return Uri.TryCreate(input, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : input.TrimEnd('/');
        }

        public override string ToString() => Name;
    }

    public sealed class AppSettings
    {
        public List<EpmEnvironment> Environments { get; set; } = new List<EpmEnvironment>();
        public string LastEnvId { get; set; }
        public bool DarkTheme { get; set; } = true;
        public bool SuppressMissing { get; set; } = true;
        public bool NewSheet { get; set; } = true;
    }

    public static class SettingsStore
    {
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Meridian");
        public static string FilePath => Path.Combine(Folder, "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return JsonConvert.DeserializeObject<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
            catch { /* corrupt file: start clean */ }
            return new AppSettings();
        }

        public static void Save(AppSettings s)
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(s, Formatting.Indented));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        /// <summary>
        /// Reads environments saved by EPM Launchpad (%APPDATA%\EPMLaunchpad\settings.json) and copies
        /// each password from Credential Manager (EPMLaunchpad/id) into Meridian's own entry.
        /// Returns the number of environments added.
        /// </summary>
        public static int ImportFromLaunchpad(AppSettings settings)
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EPMLaunchpad", "settings.json");
            if (!File.Exists(path)) return 0;
            var root = JObject.Parse(File.ReadAllText(path));
            var arr = root["Environments"] as JArray;
            if (arr == null) return 0;
            var added = 0;
            foreach (var e in arr.OfType<JObject>())
            {
                var url = EpmEnvironment.NormalizeBaseUrl((string)e["BaseUrl"]);
                var user = (string)e["Username"] ?? "";
                if (url.Length == 0 || settings.Environments.Any(x => x.BaseUrl == url && x.Username == user)) continue;
                var name = (string)e["Name"] ?? url;
                var env = new EpmEnvironment
                {
                    Name = name,
                    BaseUrl = url,
                    Username = user,
                    Kind = name.IndexOf("prod", StringComparison.OrdinalIgnoreCase) >= 0 ? "Prod"
                         : name.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0 ? "Test" : "Dev",
                    DefaultApp = (string)e["DefaultApp"],
                    DefaultCube = (string)e["DefaultCube"],
                };
                var pwd = CredentialStore.ReadPassword("EPMLaunchpad/" + (string)e["Id"]);
                if (pwd != null) CredentialStore.Save(env.CredentialTarget, user, pwd);
                settings.Environments.Add(env);
                added++;
            }
            return added;
        }
    }
}
