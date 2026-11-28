using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Debloater
{
    public class UadInfo
    {
        public string List;
        public string Description;
        public Safety Removal;
    }

    /// <summary>
    /// Community package list from UAD-ng (Universal Android Debloater Next Generation):
    /// a description and a removal rating for ~5,000 packages. Downloaded at runtime and cached.
    /// </summary>
    static class UadList
    {
        const string Url = "https://raw.githubusercontent.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation/main/resources/assets/uad_lists.json";

        static volatile Dictionary<string, UadInfo> data;

        static string CachePath
        {
            get { return Path.Combine(Adb.AppDataDir, "uad_lists.json"); }
        }

        public static int Count
        {
            get
            {
                Dictionary<string, UadInfo> d = data;
                return d == null ? 0 : d.Count;
            }
        }

        public static UadInfo Get(string pkg)
        {
            Dictionary<string, UadInfo> d = data;
            UadInfo u;
            return d != null && d.TryGetValue(pkg, out u) ? u : null;
        }

        public static bool LoadCache()
        {
            try
            {
                if (!File.Exists(CachePath)) return false;
                Dictionary<string, UadInfo> parsed = Parse(File.ReadAllText(CachePath, Encoding.UTF8));
                if (parsed.Count < 100) return false;
                data = parsed;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool CacheIsFresh(TimeSpan maxAge)
        {
            try { return File.Exists(CachePath) && DateTime.Now - File.GetLastWriteTime(CachePath) < maxAge; }
            catch (Exception) { return false; }
        }

        public static async Task<bool> UpdateAsync()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string json;
            using (var wc = new WebClient())
            {
                wc.Encoding = Encoding.UTF8;
                json = await wc.DownloadStringTaskAsync(new Uri(Url));
            }
            Dictionary<string, UadInfo> parsed = await Task.Run(() => Parse(json));
            if (parsed.Count < 100) return false;
            data = parsed;
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Adb.AppDataDir);
                File.WriteAllText(CachePath, json, new UTF8Encoding(false));
            });
            return true;
        }

        static Dictionary<string, UadInfo> Parse(string json)
        {
            var result = new Dictionary<string, UadInfo>(StringComparer.Ordinal);
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return result;
            foreach (KeyValuePair<string, object> kv in root)
            {
                var o = kv.Value as Dictionary<string, object>;
                if (o == null) continue;
                result[kv.Key] = new UadInfo
                {
                    List = Str(o, "list"),
                    Description = Str(o, "description").Trim(),
                    Removal = ParseRemoval(Str(o, "removal"))
                };
            }
            return result;
        }

        static string Str(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        static Safety ParseRemoval(string s)
        {
            switch ((s ?? "").ToLowerInvariant())
            {
                case "recommended": return Safety.Recommended;
                case "advanced": return Safety.Advanced;
                case "expert": return Safety.Expert;
                case "unsafe": return Safety.Unsafe;
                default: return Safety.Unknown;
            }
        }
    }
}
