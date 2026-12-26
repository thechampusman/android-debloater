using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Debloater
{
    /// <summary>
    /// An "ADB module": a ZIP of shell scripts that tweak the phone with ADB-level rights, the kind Shizuku
    /// managers (OmniShizuku, Shevery) run. Debloater can run the same scripts over its own ADB connection.
    /// </summary>
    public class AdbModule
    {
        public string Id;
        public string Name;
        public string Version = "";
        public string Author = "";
        public string Description = "";
        public string LocalDir;          // where Debloater extracted it on the PC
        public string Source = "";        // where it came from (a file path or a GitHub repo)
        public string ActionScript;      // the full text of action.sh (null = none)
        public string ServiceScript;     // the full text of service.sh (null = none)

        public bool HasAction { get { return ActionScript != null; } }
        public bool HasService { get { return ServiceScript != null; } }
    }

    /// <summary>The result of running a module's script on the phone.</summary>
    public class ModuleRun
    {
        public bool Ok;
        public int ExitCode;
        public string Output = "";
        public string Error;         // Debloater-side failure (couldn't push, timed out)
    }

    public static class AdbModules
    {
        /// <summary>Where extracted modules live on the PC.</summary>
        public static string Dir
        {
            get { return Path.Combine(Adb.AppDataDir, "modules"); }
        }

        const string RemoteDir = "/data/local/tmp/debloater-modules";
        static readonly Regex SafeId = new Regex(@"^[A-Za-z0-9_.\-]{1,64}$");

        /// <summary>Reads module.prop lines (key=value, '#' comments).</summary>
        static Dictionary<string, string> ReadProp(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                if (!d.ContainsKey(key)) d[key] = line.Substring(eq + 1).Trim();
            }
            return d;
        }

        /// <summary>Extracts a module ZIP to Debloater's module folder and reads it. Rejects unsafe archives.</summary>
        public static AdbModule LoadZip(string zipPath)
        {
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry propEntry = FindEntry(zip, "module.prop");
                if (propEntry == null) throw new InvalidDataException("This isn't an ADB module: it has no module.prop file.");
                string prefix = propEntry.FullName.Substring(0, propEntry.FullName.Length - "module.prop".Length);

                Dictionary<string, string> prop = ReadProp(ReadEntry(propEntry));
                string id = prop.ContainsKey("id") ? prop["id"] : "";
                if (!SafeId.IsMatch(id)) throw new InvalidDataException("The module's id is missing or has unusual characters.");

                if (zip.Entries.Count > 2048) throw new InvalidDataException("The module has too many files.");
                long total = 0;
                foreach (ZipArchiveEntry e in zip.Entries) total += e.Length;
                if (total > 200L * 1024 * 1024) throw new InvalidDataException("The module is too large.");

                string dest = Path.Combine(Dir, id);
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.CreateDirectory(dest);
                string destFull = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;

                try
                {
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        if (e.FullName.Length == 0 || e.FullName.EndsWith("/")) continue;
                        string rel = e.FullName.StartsWith(prefix) ? e.FullName.Substring(prefix.Length) : e.FullName;
                        if (rel.Length == 0) continue;
                        string outPath = Path.GetFullPath(Path.Combine(dest, rel.Replace('/', Path.DirectorySeparatorChar)));
                        if (!outPath.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The module tried to write outside its folder (" + e.FullName + ").");
                        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                        e.ExtractToFile(outPath, true);
                    }
                }
                catch (Exception)
                {
                    try { Directory.Delete(dest, true); } catch (Exception) { }
                    throw;
                }

                return FromDir(dest, prop, zipPath);
            }
        }

        static AdbModule FromDir(string dir, Dictionary<string, string> prop, string source)
        {
            string actionRel = prop.ContainsKey("action") ? prop["action"] : "action.sh";
            string action = Path.Combine(dir, actionRel.Replace('/', Path.DirectorySeparatorChar));
            string service = Path.Combine(dir, "service.sh");
            return new AdbModule
            {
                Id = prop.ContainsKey("id") ? prop["id"] : Path.GetFileName(dir),
                Name = prop.ContainsKey("name") ? prop["name"] : (prop.ContainsKey("id") ? prop["id"] : Path.GetFileName(dir)),
                Version = prop.ContainsKey("version") ? prop["version"] : "",
                Author = prop.ContainsKey("author") ? prop["author"] : "",
                Description = prop.ContainsKey("description") ? prop["description"] : "",
                LocalDir = dir,
                Source = source,
                ActionScript = File.Exists(action) ? File.ReadAllText(action) : null,
                ServiceScript = File.Exists(service) ? File.ReadAllText(service) : null
            };
        }

        /// <summary>Modules already extracted into Debloater's folder.</summary>
        public static List<AdbModule> Installed()
        {
            var list = new List<AdbModule>();
            if (!Directory.Exists(Dir)) return list;
            foreach (string sub in Directory.GetDirectories(Dir))
            {
                string prop = Path.Combine(sub, "module.prop");
                if (!File.Exists(prop)) continue;
                try { list.Add(FromDir(sub, ReadProp(File.ReadAllText(prop)), "")); }
                catch (Exception) { }
            }
            return list.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static void Remove(AdbModule module)
        {
            try { if (module.LocalDir != null && Directory.Exists(module.LocalDir)) Directory.Delete(module.LocalDir, true); }
            catch (Exception) { }
        }

        /// <summary>The exact commands Debloater will run for a module's script, for the user to read first.</summary>
        public static string PushAndRunPreview(AdbModule module, bool service)
        {
            return (service ? module.ServiceScript : module.ActionScript) ?? "";
        }

        /// <summary>
        /// Pushes the module to the phone and runs its action (or service) script with the environment the
        /// module format defines, capturing its output. Scripts run with ADB-shell rights, the same as Debloater.
        /// </summary>
        public static ModuleRun Run(string serial, AdbModule module, bool service, int timeoutSec = 120)
        {
            if (!SafeId.IsMatch(module.Id)) return new ModuleRun { Error = "bad module id" };
            string script = service ? module.ServiceScript : module.ActionScript;
            if (script == null) return new ModuleRun { Error = "This module has no " + (service ? "service" : "action") + " script." };

            string remote = RemoteDir + "/" + module.Id;
            try
            {
                Adb.Shell(serial, "rm -rf " + remote + "; mkdir -p " + remote, 20000);
                AdbResult push = Adb.Run(Prefix(serial) + "push " + Adb.Q(module.LocalDir + Path.DirectorySeparatorChar + ".") + " " + remote, 300000);
                if (push.ExitCode != 0) return new ModuleRun { Error = "Couldn't copy the module to the phone: " + FirstLine(push.Combined) };

                string scriptName = service ? "service.sh" : "action.sh";
                string env = "MODDIR=" + remote +
                             " ASH_STANDALONE=1" +
                             " SHIZUKU_MODULE_ID=" + module.Id +
                             " SHIZUKU_MODULE_MODE=full" +
                             " SHIZUKU_MODULE_TRUSTED=1" +
                             " SHIZUKU_MODULE_BACKGROUND=1";
                string cmd = "\"cd " + remote + "; chmod 0755 *.sh 2>/dev/null; " + env + " sh " + scriptName + " 2>&1; echo __EXIT_$?\"";
                AdbResult r = Adb.Shell(serial, cmd, timeoutSec * 1000 + 10000);
                string outp = r.Output.Replace("\r", "");
                int exit = 0;
                Match m = Regex.Match(outp, @"__EXIT_(-?\d+)\s*$");
                if (m.Success)
                {
                    exit = int.Parse(m.Groups[1].Value);
                    outp = outp.Substring(0, m.Index).TrimEnd('\n');
                }
                else if (r.ExitCode != 0)
                {
                    return new ModuleRun { Error = "The module didn't finish (it may have timed out). " + FirstLine(r.Combined), Output = outp };
                }
                AppLog.Write("  ran ADB module " + module.Id + "/" + scriptName + " -> exit " + exit + ", " + outp.Length + " bytes out");
                if (outp.Length > 64 * 1024) outp = outp.Substring(0, 64 * 1024) + "\n...(truncated)";
                return new ModuleRun { Ok = exit == 0, ExitCode = exit, Output = outp };
            }
            finally
            {
                try { Adb.Shell(serial, "rm -rf " + remote, 15000); }
                catch (Exception) { }
            }
        }

        static ZipArchiveEntry FindEntry(ZipArchive zip, string name)
        {
            // module.prop at the root, or one folder down (GitHub ZIPs wrap everything in a top folder).
            ZipArchiveEntry best = null;
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                if (!e.FullName.EndsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
                int depth = e.FullName.Count(c => c == '/');
                if (best == null || depth < best.FullName.Count(c => c == '/')) best = e;
            }
            return best;
        }

        static string ReadEntry(ZipArchiveEntry e)
        {
            using (Stream s = e.Open())
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }

        static string Prefix(string serial)
        {
            return "-s " + Adb.Q(serial) + " ";
        }

        static string FirstLine(string s)
        {
            foreach (string l in (s ?? "").Split('\n'))
            {
                string t = l.Trim();
                if (t.Length > 0) return t.Length > 300 ? t.Substring(0, 300) : t;
            }
            return "";
        }
    }
}
