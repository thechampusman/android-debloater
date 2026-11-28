using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Debloater
{
    /// <summary>
    /// %LOCALAPPDATA%\Debloater\app.log: everything shown in the log box, plus the raw phone output of
    /// every action and any crash. Helps work out what went wrong after the fact.
    /// </summary>
    static class AppLog
    {
        static readonly object Gate = new object();

        public static string FilePath
        {
            get { return Path.Combine(Adb.AppDataDir, "app.log"); }
        }

        public static void Write(string text)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Adb.AppDataDir);
                    var info = new FileInfo(FilePath);
                    if (info.Exists && info.Length > 2 * 1024 * 1024)
                    {
                        string old = Path.Combine(Adb.AppDataDir, "app.old.log");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(FilePath, old);
                    }
                    File.AppendAllText(FilePath,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text.Replace("\r", "").TrimEnd() + "\n",
                        new UTF8Encoding(false));
                }
            }
            catch (Exception)
            {
                // logging must never break the app
            }
        }
    }

    /// <summary>
    /// Apps the phone won't let ADB uninstall (ColorOS "customize protect app" list; it fails with
    /// DELETE_FAILED_INTERNAL_ERROR). Disabling them works. Built-in ones were seen on a realme GT Neo 3T;
    /// more are learned per phone when an uninstall is refused.
    /// </summary>
    static class ProtectedApps
    {
        static readonly HashSet<string> BuiltIn = new HashSet<string>
        {
            "com.oplus.pay",          // Secure Payment
            "com.nearme.gamecenter",  // Game Center
            "com.heytap.market",      // App Market
        };

        static string Key(string deviceId)
        {
            return "UninstallBlocked." + deviceId;
        }

        static HashSet<string> Learned(string deviceId)
        {
            var set = new HashSet<string>();
            if (string.IsNullOrEmpty(deviceId)) return set;
            foreach (string p in AppSettings.Get(Key(deviceId), "").Split(','))
                if (Adb.IsSafePackageName(p.Trim())) set.Add(p.Trim());
            return set;
        }

        public static bool IsBlocked(string deviceId, string pkg)
        {
            return BuiltIn.Contains(pkg) || Learned(deviceId).Contains(pkg);
        }

        public static void Learn(string deviceId, string pkg)
        {
            if (string.IsNullOrEmpty(deviceId) || BuiltIn.Contains(pkg)) return;
            HashSet<string> set = Learned(deviceId);
            if (set.Add(pkg)) AppSettings.Set(Key(deviceId), string.Join(",", set.OrderBy(p => p).ToArray()));
        }
    }

    /// <summary>Tiny key=value settings file in %LOCALAPPDATA%\Debloater.</summary>
    static class AppSettings
    {
        static Dictionary<string, string> values;

        static string FilePath
        {
            get { return Path.Combine(Adb.AppDataDir, "settings.ini"); }
        }

        static void Ensure()
        {
            if (values != null) return;
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch (Exception) { }
        }

        public static string Get(string key, string def)
        {
            Ensure();
            string v;
            return values.TryGetValue(key, out v) ? v : def;
        }

        public static bool GetBool(string key, bool def)
        {
            string v = Get(key, null);
            return v == null ? def : v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public static void Set(string key, string value)
        {
            Ensure();
            values[key] = (value ?? "").Replace("\r", "").Replace("\n", "");
            try
            {
                Directory.CreateDirectory(Adb.AppDataDir);
                File.WriteAllLines(FilePath, values.Select(kv => kv.Key + "=" + kv.Value).ToArray(), Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public static void SetBool(string key, bool value)
        {
            Set(key, value ? "1" : "0");
        }
    }

    public class TweakRecord
    {
        public string DeviceId;
        public string Id;
        public string Original;
        public string Label;
        public string Time;
    }

    /// <summary>
    /// tweaks.tsv: the value each tweaked setting had before Debloater first changed it, per phone,
    /// so Reset / "Undo all tweaks" can put it back. Removed again once the setting is back to that value.
    /// </summary>
    static class TweakStore
    {
        static readonly object Gate = new object();

        public static string FilePath
        {
            get { return Path.Combine(Adb.AppDataDir, "tweaks.tsv"); }
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        static List<TweakRecord> ReadAll()
        {
            var list = new List<TweakRecord>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (line.StartsWith("#")) continue;
                    string[] f = line.Split('\t');
                    if (f.Length < 5) continue;
                    list.Add(new TweakRecord { DeviceId = f[0], Id = f[1], Original = f[2], Label = f[3], Time = f[4] });
                }
            }
            catch (Exception) { }
            return list;
        }

        static void WriteAll(List<TweakRecord> list)
        {
            try
            {
                Directory.CreateDirectory(Adb.AppDataDir);
                var lines = new List<string> { "# Debloater tweaks: phone id, setting, value before Debloater changed it, name, time" };
                lines.AddRange(list.Select(r => string.Join("\t", new[] { Clean(r.DeviceId), Clean(r.Id), Clean(r.Original), Clean(r.Label), Clean(r.Time) })));
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }

        public static string Original(string deviceId, string id)
        {
            lock (Gate)
            {
                TweakRecord r = ReadAll().FirstOrDefault(x => x.DeviceId == deviceId && x.Id == id);
                return r != null ? r.Original : null;
            }
        }

        /// <summary>Saves the value from before the first change; later changes keep the first one.</summary>
        public static void Remember(string deviceId, string id, string label, string original)
        {
            if (string.IsNullOrEmpty(deviceId)) return;
            lock (Gate)
            {
                List<TweakRecord> all = ReadAll();
                if (all.Any(x => x.DeviceId == deviceId && x.Id == id)) return;
                all.Add(new TweakRecord
                {
                    DeviceId = deviceId, Id = id, Original = original ?? "", Label = label,
                    Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                });
                WriteAll(all);
            }
        }

        public static void Forget(string deviceId, string id)
        {
            lock (Gate)
            {
                List<TweakRecord> all = ReadAll();
                if (all.RemoveAll(x => x.DeviceId == deviceId && x.Id == id) > 0) WriteAll(all);
            }
        }

        public static List<TweakRecord> All(string deviceId)
        {
            lock (Gate) return ReadAll().Where(x => x.DeviceId == deviceId).ToList();
        }
    }

    public class HistoryEntry
    {
        public string Time;
        public string DeviceId;
        public string Device;
        public string Action;
        public string Package;
        public string Label;
        public bool Ok;
        public string Result;
    }

    /// <summary>history.log: one tab-separated line per change made with the app.</summary>
    static class History
    {
        public static string FilePath
        {
            get { return Path.Combine(Adb.AppDataDir, "history.log"); }
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        public static void EnsureFile()
        {
            Directory.CreateDirectory(Adb.AppDataDir);
            if (!File.Exists(FilePath))
                File.WriteAllText(FilePath, "# Debloater history: time, phone id, phone, action, package, app name, result" + Environment.NewLine, Encoding.UTF8);
        }

        public static void Write(DeviceInfo device, AppAction action, string pkg, string label, ActionResult r)
        {
            try
            {
                EnsureFile();
                string line = string.Join("\t", new[]
                {
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Clean(device != null ? device.DeviceId : ""),
                    Clean(device != null ? device.Name : ""),
                    action.ToString().ToUpperInvariant(),
                    Clean(pkg),
                    Clean(label),
                    r.Ok ? "OK" : "FAILED: " + Clean(r.Message)
                });
                File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public static List<HistoryEntry> Read()
        {
            var list = new List<HistoryEntry>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                    string[] f = line.Split('\t');
                    if (f.Length >= 7)
                    {
                        list.Add(new HistoryEntry
                        {
                            Time = f[0], DeviceId = f[1], Device = f[2], Action = f[3], Package = f[4], Label = f[5],
                            Ok = f[6] == "OK", Result = f[6]
                        });
                    }
                    else if (f.Length == 6)
                    {
                        // first version of the log (no phone id column)
                        list.Add(new HistoryEntry
                        {
                            Time = f[0], DeviceId = f[1], Device = f[1], Action = f[2], Package = f[3], Label = f[4],
                            Ok = f[5] == "OK", Result = f[5]
                        });
                    }
                }
            }
            catch (Exception) { }
            return list;
        }
    }

    /// <summary>APK backups of user apps, saved before they are uninstalled.</summary>
    static class Backups
    {
        public static string Root
        {
            get { return Path.Combine(Adb.AppDataDir, "apk-backups"); }
        }

        public static string NewDir(string pkg)
        {
            string dir = Path.Combine(Root, pkg, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string Latest(string pkg)
        {
            try
            {
                string dir = Path.Combine(Root, pkg);
                if (!Directory.Exists(dir)) return null;
                return Directory.GetDirectories(dir)
                    .Where(d => Directory.GetFiles(d, "*.apk").Length > 0)
                    .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
                    .FirstOrDefault();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Deletes a backup that isn't needed (the uninstall failed), and its package folder if now empty.</summary>
        public static void Discard(string dir)
        {
            try
            {
                string full = Path.GetFullPath(dir);
                if (!full.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
                if (Directory.Exists(full)) Directory.Delete(full, true);
                string parent = Path.GetDirectoryName(full);
                if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent);
            }
            catch (Exception)
            {
                // leftover folder is harmless
            }
        }
    }

    public class ApkSet
    {
        public string Name;
        public List<string> Files = new List<string>();
    }

    public class ApkCollection
    {
        public List<ApkSet> Sets = new List<ApkSet>();
        public List<string> Skipped = new List<string>();
    }

    /// <summary>Turns dropped files/folders into installable sets (single APKs or split-APK groups).</summary>
    static class ApkSets
    {
        static string TempRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "Debloater", "bundles"); }
        }

        public static ApkCollection Collect(IEnumerable<string> paths)
        {
            var result = new ApkCollection();
            foreach (string p in paths)
            {
                try
                {
                    if (Directory.Exists(p)) Walk(p, result, 0);
                    else if (File.Exists(p)) AddFile(p, result);
                }
                catch (Exception ex)
                {
                    result.Skipped.Add(Path.GetFileName(p) + " (" + ex.Message + ")");
                }
            }
            return result;
        }

        static void AddFile(string file, ApkCollection result)
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".apk")
            {
                var set = new ApkSet { Name = Path.GetFileName(file) };
                set.Files.Add(file);
                result.Sets.Add(set);
            }
            else if (ext == ".apks" || ext == ".xapk" || ext == ".apkm")
            {
                ApkSet set;
                try { set = FromBundle(file); }
                catch (InvalidDataException)
                {
                    result.Skipped.Add(Path.GetFileName(file) + " (couldn't open this bundle; it may be protected - download the plain APK instead)");
                    return;
                }
                if (set != null) result.Sets.Add(set);
                else result.Skipped.Add(Path.GetFileName(file) + " (no APKs inside)");
            }
            else
            {
                result.Skipped.Add(Path.GetFileName(file));
            }
        }

        static void Walk(string dir, ApkCollection result, int depth)
        {
            if (depth > 4) return;
            string[] apks = Directory.GetFiles(dir, "*.apk");
            bool isSplitSet = apks.Any(a => Path.GetFileName(a).Equals("base.apk", StringComparison.OrdinalIgnoreCase));
            if (isSplitSet)
            {
                // Backups are stored as <package>\<timestamp>\*.apk, so prefer the parent folder name.
                DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\'));
                string parentName = parent != null ? parent.Name : "";
                var set = new ApkSet { Name = parentName.Contains(".") ? parentName : Path.GetFileName(dir.TrimEnd('\\')) };
                set.Files.AddRange(apks.OrderBy(a => Path.GetFileName(a).Equals("base.apk", StringComparison.OrdinalIgnoreCase) ? 0 : 1));
                result.Sets.Add(set);
                return;
            }
            foreach (string f in Directory.GetFiles(dir))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".apk" || ext == ".apks" || ext == ".xapk" || ext == ".apkm") AddFile(f, result);
            }
            foreach (string sub in Directory.GetDirectories(dir)) Walk(sub, result, depth + 1);
        }

        static ApkSet FromBundle(string file)
        {
            string target = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(target);
            var set = new ApkSet { Name = Path.GetFileName(file) };
            using (ZipArchive zip = ZipFile.OpenRead(file))
            {
                int i = 0;
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (!entry.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = (i++) + "_" + Path.GetFileName(entry.FullName);
                    string dest = Path.Combine(target, name);
                    entry.ExtractToFile(dest, true);
                    set.Files.Add(dest);
                }
            }
            return set.Files.Count > 0 ? set : null;
        }

        public static void CleanupTemp()
        {
            try { if (Directory.Exists(TempRoot)) Directory.Delete(TempRoot, true); }
            catch (Exception) { }
        }
    }
}
