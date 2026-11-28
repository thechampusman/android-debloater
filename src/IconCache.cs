using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Debloater
{
    public class CacheItem
    {
        public long LastUpdate;
        public string Label;
        public string IconB64;
    }

    /// <summary>
    /// Per-phone cache of app names + icons, keyed by the package's lastUpdateTime.
    /// The phone helper skips loading resources for packages the cache already has.
    /// </summary>
    public class IconCache
    {
        readonly string path;
        readonly string header;
        readonly Dictionary<string, CacheItem> items = new Dictionary<string, CacheItem>();

        public IconCache(string deviceId, int iconSize, string locale)
        {
            path = FileFor(deviceId);
            header = "#debloater-cache\t2\t" + iconSize + "\t" + (locale ?? "");
        }

        public static string FileFor(string deviceId)
        {
            string safe = deviceId ?? "unknown";
            foreach (char c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
            return Path.Combine(Adb.AppDataDir, "cache", safe + ".tsv");
        }

        public int Count
        {
            get { return items.Count; }
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(path)) return;
                using (var reader = new StreamReader(path, Encoding.UTF8))
                {
                    if (reader.ReadLine() != header) return;
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 4) continue;
                        long t;
                        if (!long.TryParse(f[1], out t)) continue;
                        items[f[0]] = new CacheItem { LastUpdate = t, Label = FromB64(f[2]), IconB64 = f[3] };
                    }
                }
            }
            catch (Exception)
            {
                items.Clear();
            }
        }

        public bool TryGet(string pkg, long lastUpdate, out CacheItem item)
        {
            if (items.TryGetValue(pkg, out item) && item.LastUpdate == lastUpdate && !string.IsNullOrEmpty(item.Label))
                return true;
            item = null;
            return false;
        }

        /// <summary>Writes "package TAB lastUpdateTime" lines for the phone helper. Returns null if the cache is empty.</summary>
        public string WriteKnownFile()
        {
            if (items.Count == 0) return null;
            string file = Path.Combine(Path.GetTempPath(), "Debloater", "known.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, CacheItem> kv in items)
            {
                if (string.IsNullOrEmpty(kv.Value.Label)) continue;
                sb.Append(kv.Key).Append('\t').Append(kv.Value.LastUpdate).Append('\n');
            }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            return file;
        }

        public void Save(List<KeyValuePair<string, CacheItem>> entries)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)))
                {
                    w.NewLine = "\n";
                    w.WriteLine(header);
                    foreach (KeyValuePair<string, CacheItem> kv in entries)
                    {
                        w.Write(kv.Key);
                        w.Write('\t');
                        w.Write(kv.Value.LastUpdate);
                        w.Write('\t');
                        w.Write(Convert.ToBase64String(Encoding.UTF8.GetBytes(kv.Value.Label ?? "")));
                        w.Write('\t');
                        w.WriteLine(kv.Value.IconB64 ?? "");
                    }
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception) { }
        }

        static string FromB64(string s)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
            catch (FormatException) { return ""; }
        }
    }
}
