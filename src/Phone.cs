using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Debloater
{
    public class DeviceInfo
    {
        public string Serial;
        public string DeviceId;   // ro.serialno - the same over USB and Wi-Fi
        public string Name;
        public string Android;
        public int Sdk;           // ro.build.version.sdk, 0 = unknown
        public string Locale;
    }

    public class ActionResult
    {
        public bool Ok;
        public string Message;
        public string Detail;

        public static ActionResult Fail(string message)
        {
            return new ActionResult { Ok = false, Message = message };
        }
    }

    public class ListResult
    {
        public bool Ok;
        public string Error;
        public bool UsageKnown;
        public int Received;
    }

    public enum AppAction
    {
        Uninstall,
        Disable,
        Enable,
        Restore,
        RestrictBackground,
        AllowBackground,
        Reinstall,
        Install,
        ForceStop,
        ClearData,
        Launch,
        OpenAppInfo,
        PlayStore,
        Tweak
    }

    /// <summary>Something on the phone that crashed or froze since a given time.</summary>
    public class CrashReport
    {
        public string Process;
        public int Crashes;   // Java + native crashes
        public int Freezes;   // "isn't responding" (ANR)
        public string Exception = "";
        public StringBuilder Text = new StringBuilder(); // crash details, searched for removed package names
    }

    /// <summary>Phone-side operations. All methods block; call them from a background thread.</summary>
    public static class Phone
    {
        const string RemoteJar = "/data/local/tmp/debloater-helper.jar";
        const string RemoteKnown = "/data/local/tmp/debloater-known.txt";
        const string RemoteInstallDir = "/data/local/tmp/debloater-install";

        static string Prefix(string serial)
        {
            return "-s " + Adb.Q(serial) + " ";
        }

        static string Line(string[] lines, int i)
        {
            return lines.Length > i ? lines[i].Trim() : "";
        }

        public static DeviceInfo GetInfo(string serial)
        {
            var info = new DeviceInfo { Serial = serial };
            AdbResult r = Adb.Shell(serial,
                "\"getprop ro.product.brand; getprop ro.product.model; getprop ro.build.version.release; " +
                "getprop ro.vendor.oplus.market.name; getprop ro.product.marketname; getprop ro.serialno; " +
                "getprop persist.sys.locale; getprop ro.product.locale; getprop ro.build.version.sdk\"", 15000);
            string[] lines = r.Output.Replace("\r", "").Split('\n');
            string brand = Line(lines, 0), model = Line(lines, 1), market = Line(lines, 3);
            if (market.Length == 0) market = Line(lines, 4);
            info.Android = Line(lines, 2);
            int sdk;
            info.Sdk = int.TryParse(Line(lines, 8), out sdk) ? sdk : 0;
            string serialNo = Line(lines, 5);
            info.DeviceId = serialNo.Length > 0 ? serialNo : serial;
            info.Locale = Line(lines, 6).Length > 0 ? Line(lines, 6) : Line(lines, 7);

            if (market.Length > 0) info.Name = market + (model.Length > 0 ? " (" + model + ")" : "");
            else info.Name = (brand + " " + model).Trim();
            if (info.Name.Length == 0) info.Name = serial;
            return info;
        }

        // ================================================================= helper on the phone

        static ActionResult PushHelper(string serial)
        {
            string local = Path.Combine(Path.GetTempPath(), "Debloater");
            Directory.CreateDirectory(local);
            local = Path.Combine(local, "debloater-helper.jar");
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("applister.jar"))
            {
                if (s == null) return ActionResult.Fail("Helper missing from the exe (applister.jar resource)");
                using (FileStream f = File.Create(local)) s.CopyTo(f);
            }
            AdbResult push = Adb.Run(Prefix(serial) + "push " + Adb.Q(local) + " " + RemoteJar, 60000);
            if (push.ExitCode != 0) return ActionResult.Fail("Could not copy helper to phone: " + FirstLine(push.Combined));
            return new ActionResult { Ok = true };
        }

        public static void Cleanup(string serial)
        {
            try { Adb.Shell(serial, "rm -f " + RemoteJar + " " + RemoteKnown, 10000); }
            catch (Exception) { }
        }

        /// <summary>Reads every package with name, icon, versions, dates, usage. Leaves the helper on the phone for ReadSizes.</summary>
        public static ListResult ListApps(string serial, int iconSize, IconCache cache, Action<AppEntry, Image> onApp, Action<int> onCount)
        {
            var res = new ListResult();
            ActionResult push = PushHelper(serial);
            if (!push.Ok)
            {
                res.Error = push.Message;
                return res;
            }

            string knownArg = "";
            string knownLocal = cache != null ? cache.WriteKnownFile() : null;
            if (knownLocal != null)
            {
                AdbResult kp = Adb.Run(Prefix(serial) + "push " + Adb.Q(knownLocal) + " " + RemoteKnown, 60000);
                if (kp.ExitCode == 0) knownArg = " " + RemoteKnown;
            }

            string helperError = null;
            bool done = false;
            AdbResult run = Adb.RunStreaming(
                Prefix(serial) + "shell CLASSPATH=" + RemoteJar + " app_process / com.debloater.AppLister list " + iconSize + knownArg,
                delegate(string line)
                {
                    if (line.StartsWith("APP\t"))
                    {
                        AppEntry e;
                        Image icon;
                        if (ParseApp(line, cache, out e, out icon))
                        {
                            res.Received++;
                            onApp(e, icon);
                        }
                    }
                    else if (line.StartsWith("COUNT\t"))
                    {
                        int n;
                        if (int.TryParse(line.Substring(6), out n)) onCount(n);
                    }
                    else if (line.StartsWith("INFO\t"))
                    {
                        res.UsageKnown = line.Contains("usage=1");
                    }
                    else if (line.StartsWith("ERR\t"))
                    {
                        helperError = FromB64(line.Substring(4));
                    }
                    else if (line == "DONE")
                    {
                        done = true;
                    }
                });

            if (res.Received == 0)
            {
                res.Error = helperError ?? ("Helper produced no output. " + FirstLine(run.Error)).Trim();
                return res;
            }
            res.Ok = true;
            if (!done) res.Error = "Helper stopped early (" + res.Received + " apps read). " + (helperError ?? FirstLine(run.Error));
            return res;
        }

        static bool ParseApp(string line, IconCache cache, out AppEntry e, out Image icon)
        {
            e = null;
            icon = null;
            string[] f = line.Split('\t');
            if (f.Length < 14) return false;

            e = new AppEntry { Package = f[1] };
            int flags;
            int.TryParse(f[3], out flags);
            e.Flags = flags;
            e.IsSystem = (flags & AppEntry.FLAG_SYSTEM) != 0;
            e.Enabled = f[4] == "1";
            e.Installed = f[5] == "1";
            e.Launchable = f[6] == "1" ? 1 : (f[6] == "0" ? 0 : -1);
            e.VersionName = FromB64(f[7]);
            e.VersionCode = ParseLong(f[8], 0);
            e.FirstInstall = ParseLong(f[9], 0);
            e.LastUpdate = ParseLong(f[10], 0);
            e.LastUsed = ParseLong(f[11], -1);
            e.ApkBytes = ParseLong(f[12], -1);

            string iconB64 = f[13];
            if (f[2] == "=")
            {
                CacheItem c;
                if (cache != null && cache.TryGet(e.Package, e.LastUpdate, out c))
                {
                    e.Label = c.Label;
                    iconB64 = c.IconB64 ?? "";
                    e.IconB64 = iconB64;
                }
                else
                {
                    iconB64 = "";
                    e.IconB64 = null; // not cacheable this time, re-read next time
                }
            }
            else
            {
                e.Label = FromB64(f[2]);
                if (iconB64 == "=") iconB64 = "";
                e.IconB64 = iconB64;
            }
            if (string.IsNullOrEmpty(e.Label)) e.Label = PackageHints.KnownName(e.Package) ?? e.Package;
            if (iconB64.Length > 0) icon = DecodePng(iconB64);
            return true;
        }

        /// <summary>App / data / cache sizes through the helper. Returns how many packages were measured.</summary>
        public static int ReadSizes(string serial, Action<string, long, long, long> onSize, out string error)
        {
            string err = null;
            int count = 0;
            Adb.RunStreaming(
                Prefix(serial) + "shell CLASSPATH=" + RemoteJar + " app_process / com.debloater.AppLister sizes",
                delegate(string line)
                {
                    if (line.StartsWith("SIZE\t"))
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 5) return;
                        onSize(f[1], ParseLong(f[2], -1), ParseLong(f[3], -1), ParseLong(f[4], -1));
                        count++;
                    }
                    else if (line.StartsWith("SIZEERR\t") || line.StartsWith("ERR\t"))
                    {
                        if (err == null) err = FromB64(line.Substring(line.IndexOf('\t') + 1));
                    }
                }, 180000);
            error = err;
            return count;
        }

        /// <summary>Fallback sizes from "dumpsys diskstats" (updated by the phone about once a day).</summary>
        public static Dictionary<string, long[]> DiskStats(string serial)
        {
            var result = new Dictionary<string, long[]>();
            AdbResult r = Adb.Shell(serial, "dumpsys diskstats", 30000);
            string[] names = null;
            long[] app = null, data = null, cache = null;
            foreach (string raw in r.Output.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("Package Names:")) names = ArrayItems(line).Select(x => x.Trim('"')).ToArray();
                else if (line.StartsWith("App Sizes:")) app = ArrayItems(line).Select(x => ParseLong(x, -1)).ToArray();
                else if (line.StartsWith("App Data Sizes:")) data = ArrayItems(line).Select(x => ParseLong(x, -1)).ToArray();
                else if (line.StartsWith("Cache Sizes:")) cache = ArrayItems(line).Select(x => ParseLong(x, -1)).ToArray();
            }
            if (names == null || app == null) return result;
            for (int i = 0; i < names.Length && i < app.Length; i++)
            {
                result[names[i]] = new[]
                {
                    app[i],
                    data != null && i < data.Length ? data[i] : -1,
                    cache != null && i < cache.Length ? cache[i] : -1
                };
            }
            return result;
        }

        static IEnumerable<string> ArrayItems(string line)
        {
            int a = line.IndexOf('['), b = line.LastIndexOf(']');
            if (a < 0 || b <= a) return new string[0];
            return line.Substring(a + 1, b - a - 1).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0);
        }

        // ================================================================= states

        /// <summary>Fallback list: package names and states only, using plain pm commands.</summary>
        public static List<AppEntry> ListPackagesBasic(string serial)
        {
            HashSet<string> system = PmList(serial, "-u -s");
            HashSet<string> third = PmList(serial, "-u -3");
            PackageStates states = GetStates(serial);

            var result = new List<AppEntry>();
            var all = new HashSet<string>(system);
            all.UnionWith(third);
            all.UnionWith(states.All);
            foreach (string pkg in all)
            {
                var e = new AppEntry();
                e.Package = pkg;
                e.Label = PackageHints.KnownName(pkg) ?? pkg;
                e.IsSystem = system.Contains(pkg);
                e.Flags = e.IsSystem ? AppEntry.FLAG_SYSTEM : 0;
                e.Installed = states.Installed.Contains(pkg);
                e.Enabled = !states.Disabled.Contains(pkg);
                e.BgRestricted = states.Restricted != null && states.Restricted.Contains(pkg);
                result.Add(e);
            }
            return result;
        }

        public class PackageStates
        {
            public HashSet<string> All;        // includes packages removed for this user
            public HashSet<string> Installed;  // installed for user 0 (enabled or disabled)
            public HashSet<string> Disabled;
            public HashSet<string> Restricted; // background restricted; null if unknown
        }

        public static PackageStates GetStates(string serial)
        {
            var s = new PackageStates();
            s.All = PmList(serial, "-u");
            s.Installed = PmList(serial, "");
            s.Disabled = PmList(serial, "-d");
            s.Restricted = BackgroundRestricted(serial);
            return s;
        }

        /// <summary>Packages whose RUN_ANY_IN_BACKGROUND app-op is "ignore". Null if the phone can't tell us.</summary>
        public static HashSet<string> BackgroundRestricted(string serial)
        {
            foreach (string cmd in new[]
            {
                "cmd appops query-op --user 0 RUN_ANY_IN_BACKGROUND ignore",
                "cmd appops query-op RUN_ANY_IN_BACKGROUND ignore"
            })
            {
                AdbResult r = Adb.Shell(serial, cmd, 30000);
                string lower = r.Combined.ToLowerInvariant();
                if (lower.Contains("error") || lower.Contains("unknown") || lower.Contains("exception")) continue;
                var set = new HashSet<string>();
                foreach (string raw in r.Output.Split('\n'))
                {
                    string t = raw.Trim();
                    if (t.Contains(".") && Adb.IsSafePackageName(t)) set.Add(t);
                }
                return set;
            }
            return null;
        }

        static HashSet<string> PmList(string serial, string flags)
        {
            var set = new HashSet<string>();
            AdbResult r = Adb.Shell(serial, "pm list packages " + flags, 60000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("package:")) continue;
                string pkg = line.Substring(8);
                int eq = pkg.LastIndexOf('=');
                if (eq >= 0) pkg = pkg.Substring(eq + 1);
                if (pkg.Length > 0) set.Add(pkg);
            }
            return set;
        }

        /// <summary>Which app installed each user app ("com.android.vending" = Play Store). Missing = unknown/none.</summary>
        public static Dictionary<string, string> Installers(string serial)
        {
            var map = new Dictionary<string, string>();
            AdbResult r = Adb.Shell(serial, "pm list packages -i -3 --user 0", 60000);
            foreach (string raw in r.Output.Split('\n'))
            {
                // package:com.whatsapp  installer=com.android.vending
                string line = raw.Trim();
                if (!line.StartsWith("package:")) continue;
                string[] parts = line.Substring(8).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !Adb.IsSafePackageName(parts[0])) continue;
                foreach (string p in parts)
                {
                    if (!p.StartsWith("installer=")) continue;
                    string inst = p.Substring(10);
                    if (inst.Length > 0 && inst != "null") map[parts[0]] = inst;
                }
            }
            return map;
        }

        // ================================================================= health check

        static readonly Regex LogLine = new Regex(@"^\d\d-\d\d\s+[\d:.]+\s+(\d+)\s+\d+\s+[VDIWEFA]\s+[^:]*?\s*:\s?(.*)$");
        static readonly Regex JavaCrashProcess = new Regex(@"^Process: ([\w.:]+), PID: \d+");
        static readonly Regex NativeCrashProcess = new Regex(@">>> ([\w.:/\-]+) <<<");
        static readonly Regex ExceptionName = new Regex(@"\b(?:[a-z]\w*\.)+\w*(?:Exception|Error)\b|\bsignal \d+ \(\w+\)");
        static readonly Regex AnrEvent = new Regex(@"\[(.*)\]\s*$");
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// Crashes (Java and native, from the crash log) and freezes (ANRs, from the event log) since a time.
        /// The text of each crash is kept so the caller can look for removed package names in it.
        /// </summary>
        public static List<CrashReport> ReadCrashes(string serial, DateTime sinceUtc)
        {
            string since = ((long)(sinceUtc - Epoch).TotalSeconds) + ".000"; // logcat -T accepts "seconds.millis"
            var byProcess = new Dictionary<string, CrashReport>();
            Func<string, CrashReport> get = name =>
            {
                CrashReport c;
                if (!byProcess.TryGetValue(name, out c))
                {
                    c = new CrashReport { Process = name };
                    byProcess[name] = c;
                }
                return c;
            };

            AdbResult r = Adb.Shell(serial, "logcat -d -b crash -T " + since, 60000);
            // A rejected option would otherwise look like "nothing crashed".
            if (r.ExitCode != 0 && r.Output.Trim().Length == 0)
                throw new InvalidOperationException("logcat failed: " + FirstLine(r.Combined));
            var current = new Dictionary<string, CrashReport>(); // writer pid -> crash being read
            foreach (string raw in r.Output.Split('\n'))
            {
                Match m = LogLine.Match(raw.TrimEnd('\r'));
                if (!m.Success) continue;
                string pid = m.Groups[1].Value;
                string msg = m.Groups[2].Value;
                Match jm = JavaCrashProcess.Match(msg);
                Match nm = NativeCrashProcess.Match(msg);
                if (jm.Success || nm.Success)
                {
                    CrashReport c = get(jm.Success ? jm.Groups[1].Value : nm.Groups[1].Value);
                    c.Crashes++;
                    current[pid] = c;
                }
                CrashReport cur;
                if (!current.TryGetValue(pid, out cur)) continue;
                if (cur.Text.Length < 30000) cur.Text.AppendLine(msg);
                if (cur.Exception.Length == 0)
                {
                    Match em = ExceptionName.Match(msg);
                    if (em.Success) cur.Exception = em.Value;
                }
            }

            r = Adb.Shell(serial, "logcat -d -b events -T " + since + " am_anr:I '*:S'", 60000);
            foreach (string raw in r.Output.Split('\n'))
            {
                if (!raw.Contains("am_anr")) continue;
                Match m = AnrEvent.Match(raw.TrimEnd('\r'));
                if (!m.Success) continue;
                // [user, pid, process, flags, reason]
                string[] f = m.Groups[1].Value.Split(',');
                string process = null;
                for (int i = 0; i < Math.Min(4, f.Length); i++)
                {
                    long dummy;
                    if (!long.TryParse(f[i].Trim(), out dummy)) { process = f[i].Trim(); break; }
                }
                if (string.IsNullOrEmpty(process)) continue;
                CrashReport c = get(process);
                c.Freezes++;
                if (c.Text.Length < 30000) c.Text.AppendLine(m.Groups[1].Value);
            }
            return byProcess.Values.ToList();
        }

        // ================================================================= actions

        /// <summary>Failure message when the phone (ColorOS "customize protect app" list) refuses an uninstall.</summary>
        public const string ProtectedMessage = "The phone protects this app from being uninstalled. Use Disable instead.";

        public static ActionResult Execute(string serial, string pkg, bool isSystem, AppAction action)
        {
            if (!Adb.IsSafePackageName(pkg)) return ActionResult.Fail("Invalid package name");

            string cmd;
            switch (action)
            {
                case AppAction.Uninstall:
                    // System apps: removed for user 0 only, data kept, restorable with install-existing.
                    cmd = isSystem ? "pm uninstall -k --user 0 " + pkg : "pm uninstall --user 0 " + pkg;
                    break;
                case AppAction.Disable:
                    cmd = "pm disable-user --user 0 " + pkg;
                    break;
                case AppAction.Enable:
                    cmd = "pm enable --user 0 " + pkg;
                    break;
                case AppAction.Restore:
                    cmd = "cmd package install-existing --user 0 " + pkg;
                    break;
                case AppAction.RestrictBackground:
                    cmd = "\"cmd appops set --user 0 " + pkg + " RUN_IN_BACKGROUND ignore; " +
                          "cmd appops set --user 0 " + pkg + " RUN_ANY_IN_BACKGROUND ignore\"";
                    break;
                case AppAction.AllowBackground:
                    cmd = "\"cmd appops set --user 0 " + pkg + " RUN_IN_BACKGROUND allow; " +
                          "cmd appops set --user 0 " + pkg + " RUN_ANY_IN_BACKGROUND allow\"";
                    break;
                case AppAction.ForceStop:
                    cmd = "am force-stop " + pkg;
                    break;
                case AppAction.ClearData:
                    cmd = "pm clear --user 0 " + pkg;
                    break;
                case AppAction.Launch:
                    cmd = "monkey -p " + pkg + " -c android.intent.category.LAUNCHER 1";
                    break;
                case AppAction.OpenAppInfo:
                    cmd = "am start -a android.settings.APPLICATION_DETAILS_SETTINGS -d package:" + pkg;
                    break;
                case AppAction.PlayStore:
                    // -p: open in Google Play, not another store (ColorOS App Market also handles market:// links).
                    cmd = "am start -a android.intent.action.VIEW -d 'market://details?id=" + pkg + "' -p com.android.vending";
                    break;
                default:
                    return ActionResult.Fail("Not a phone command: " + action);
            }

            AdbResult r = Adb.Shell(serial, cmd, 60000);
            string text = r.Combined.Replace("\r", "").Trim();
            string lower = text.ToLowerInvariant();
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " +
                         (text.Length > 1500 ? text.Substring(0, 1500) + "..." : text));
            bool noError = !lower.Contains("error") && !lower.Contains("exception") && !lower.Contains("unknown");
            bool ok;
            switch (action)
            {
                case AppAction.Uninstall:
                case AppAction.ClearData:
                    ok = lower.Contains("success") && !lower.Contains("failure");
                    break;
                case AppAction.Disable:
                    ok = lower.Contains("new state: disabled");
                    break;
                case AppAction.Enable:
                    ok = lower.Contains("new state: enabled") || lower.Contains("new state: default");
                    break;
                case AppAction.Restore:
                    ok = lower.Contains("installed for user") && !lower.Contains("failure");
                    break;
                case AppAction.Launch:
                    ok = lower.Contains("events injected: 1");
                    break;
                default:
                    ok = noError && r.ExitCode == 0;
                    break;
            }

            string message = text;
            if (!ok)
            {
                if (lower.Contains("cannot change component state") || (action == AppAction.Disable && lower.Contains("securityexception")))
                    message = "Blocked by the phone's system (protected app). Try Uninstall instead.";
                else if (action == AppAction.Uninstall && lower.Contains("delete_failed_internal_error"))
                    // ColorOS logs "OplusForbidUninstallAppManager: Cannot uninstall customize protect app".
                    message = ProtectedMessage;
                else if (action == AppAction.Uninstall && lower.Contains("delete_failed_device_policy_manager"))
                    message = "This app is a device admin. Turn it off in Settings › Security › Device admin apps first.";
                else if (action == AppAction.Uninstall && lower.Contains("delete_failed_user_restricted"))
                    message = "The phone doesn't allow uninstalling apps for this user.";
                else if (lower.Contains("securityexception") && lower.Contains("does not have android.permission"))
                    // realme / OPPO / OnePlus (ColorOS) take these permissions away from ADB by default.
                    message = "The phone blocked this. On realme/OPPO/OnePlus turn on Developer options › " +
                              "\"Disable permission monitoring\", then try again.";
                else if (action == AppAction.Launch && lower.Contains("no activities found"))
                    message = "This app has no screen to open.";
                else if (lower.Contains("not installed for 0") || lower.Contains("unknown package"))
                    message = "App is not installed for this user. " + FirstLine(text);
                else
                    message = FirstLine(text);
            }
            return new ActionResult { Ok = ok, Message = message.Length == 0 ? "done" : message };
        }

        /// <summary>Copies the app's APK file(s) to %LOCALAPPDATA%\Debloater\apk-backups\package\timestamp.</summary>
        public static ActionResult BackupApk(string serial, string pkg, string label, string version)
        {
            if (!Adb.IsSafePackageName(pkg)) return ActionResult.Fail("Invalid package name");
            AdbResult r = Adb.Shell(serial, "pm path " + pkg, 30000);
            List<string> remotes = r.Output.Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("package:"))
                .Select(l => l.Substring(8).Trim())
                .Where(l => l.Length > 0)
                .ToList();
            if (remotes.Count == 0) return ActionResult.Fail("couldn't find the app's APK on the phone");

            string dir = Backups.NewDir(pkg);
            int i = 0;
            foreach (string remote in remotes)
            {
                string name = remote.Substring(remote.LastIndexOf('/') + 1);
                if (!Regex.IsMatch(name, @"^[\w\.\-]+\.apk$")) name = "part" + i + ".apk";
                i++;
                string local = Path.Combine(dir, name);
                AdbResult p = Adb.Run(Prefix(serial) + "pull " + Adb.Q(remote) + " " + Adb.Q(local), 600000);
                AppLog.Write("  adb pull " + remote + "  ->  exit " + p.ExitCode + ": " + FirstLine(p.Combined));
                if (p.ExitCode != 0 || !File.Exists(local))
                {
                    try { Directory.Delete(dir, true); }
                    catch (Exception) { }
                    return ActionResult.Fail("copying the APK failed: " + FirstLine(p.Combined));
                }
            }
            File.WriteAllText(Path.Combine(dir, "info.txt"),
                "App: " + label + "\r\nPackage: " + pkg + "\r\nVersion: " + version + "\r\nSaved: " + DateTime.Now + "\r\n" +
                "Reinstall: drop this folder on Debloater, or use Undo changes.\r\n", Encoding.UTF8);
            return new ActionResult { Ok = true, Message = "backed up", Detail = dir };
        }

        public static ActionResult Install(string serial, List<string> files)
        {
            return Install(serial, files, null, null);
        }

        /// <summary>
        /// Installs one app (one APK, or a base APK with its splits). Uses the copies already on the phone when
        /// there are some (no second transfer), otherwise sends the files from the PC. Retries once with the
        /// override when Android refuses an old or test-only app.
        /// </summary>
        public static ActionResult Install(string serial, List<string> files, List<string> remoteFiles, List<string> flags)
        {
            if ((files == null || files.Count == 0) && (remoteFiles == null || remoteFiles.Count == 0)) return ActionResult.Fail("no APK files");
            var used = new List<string>(flags ?? new List<string>());
            ActionResult r = InstallOnce(serial, files, remoteFiles, used);
            if (r.Ok) return r;
            string raw = r.Detail ?? "";
            string extra = null;
            if (raw.Contains("INSTALL_FAILED_DEPRECATED_SDK_VERSION") && !used.Contains(InstallCheck.BypassLowTargetSdk)) extra = InstallCheck.BypassLowTargetSdk;
            else if (raw.Contains("INSTALL_FAILED_TEST_ONLY") && !used.Contains(InstallCheck.AllowTestOnly)) extra = InstallCheck.AllowTestOnly;
            if (extra == null) return r;
            AppLog.Write("  retrying with " + extra);
            used.Add(extra);
            return InstallOnce(serial, files, remoteFiles, used);
        }

        static ActionResult InstallOnce(string serial, List<string> files, List<string> remoteFiles, List<string> flags)
        {
            string flagText = string.Join(" ", flags.Where(f => f == InstallCheck.BypassLowTargetSdk || f == InstallCheck.AllowTestOnly).ToArray());
            if (flagText.Length > 0) flagText = " " + flagText;
            AdbResult r;
            string what;
            if (remoteFiles != null && remoteFiles.Count > 0)
            {
                // Our own copies in /data/local/tmp (safe names); pm takes the base APK and its splits together.
                what = "shell pm install -r" + flagText + " " + string.Join(" ", remoteFiles.ToArray());
                r = Adb.Shell(serial, "pm install -r" + flagText + " " + string.Join(" ", remoteFiles.ToArray()), 15 * 60000);
            }
            else
            {
                string verb = files.Count == 1 ? "install -r" : "install-multiple -r";
                what = verb + flagText + " " + files.Count + " file(s)";
                r = Adb.Run(Prefix(serial) + verb + flagText + " " + string.Join(" ", files.Select(f => Adb.Q(f)).ToArray()), 15 * 60000);
            }
            string text = r.Combined;
            AppLog.Write("  adb " + what + "  ->  exit " + r.ExitCode + ": " + (text.Length > 1500 ? text.Substring(0, 1500) + "..." : text));
            bool ok = text.Contains("Success") && !text.Contains("Failure");
            return new ActionResult { Ok = ok, Message = ok ? "installed" : ExplainInstallFailure(text), Detail = text };
        }

        // ================================================================= checking APKs before installing

        /// <summary>Copies the helper to the phone (it's removed again by Cleanup).</summary>
        public static ActionResult PrepareHelper(string serial)
        {
            return PushHelper(serial);
        }

        /// <summary>Copies one app's APK files to the phone, so they can be checked there and installed without a second transfer.</summary>
        public static ActionResult PushForInstall(string serial, List<string> files, int setIndex, Action<int, long> onFile, out List<string> remotes)
        {
            remotes = new List<string>();
            AdbResult mk = Adb.Shell(serial, "mkdir -p " + RemoteInstallDir, 15000);
            if (mk.ExitCode != 0) return ActionResult.Fail("couldn't make a folder on the phone: " + FirstLine(mk.Combined));
            for (int i = 0; i < files.Count; i++)
            {
                long size = 0;
                try { size = new FileInfo(files[i]).Length; }
                catch (Exception) { }
                if (onFile != null) onFile(i, size);
                string remote = RemoteInstallDir + "/s" + setIndex + "_" + i + ".apk";
                AdbResult p = Adb.Run(Prefix(serial) + "push " + Adb.Q(files[i]) + " " + remote, 15 * 60000);
                AppLog.Write("  adb push " + Path.GetFileName(files[i]) + " -> " + remote + "  ->  exit " + p.ExitCode + ": " + FirstLine(p.Combined));
                if (p.ExitCode != 0) return ActionResult.Fail("copying to the phone failed: " + FirstLine(p.Combined));
                remotes.Add(remote);
            }
            return new ActionResult { Ok = true };
        }

        public static void CleanupInstallFiles(string serial)
        {
            try { Adb.Shell(serial, "rm -rf " + RemoteInstallDir, 30000); }
            catch (Exception) { }
        }

        /// <summary>Reads an APK already copied to the phone with Android's own parser (needs PrepareHelper first).</summary>
        public static ApkCheck InspectApk(string serial, string remoteApk, int iconSize)
        {
            var c = new ApkCheck();
            AdbResult r = Adb.Run(Prefix(serial) + "shell CLASSPATH=" + RemoteJar + " app_process / com.debloater.AppLister inspect " +
                                  iconSize + " " + remoteApk, 120000);
            bool gotApk = false, done = false;
            foreach (string raw in r.Output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                string[] f = line.Split('\t');
                switch (f[0])
                {
                    case "PHONE":
                        if (f.Length < 4) break;
                        c.PhoneSdk = (int)ParseLong(f[1], 0);
                        c.PhoneAbis = f[2] == "-" ? new string[0] : f[2].Split(',');
                        c.PlatformSigner = f[3];
                        break;
                    case "APK":
                        if (f.Length < 12) break;
                        gotApk = true;
                        c.Package = f[1];
                        c.Label = FromB64(f[2]);
                        c.VersionName = FromB64(f[3]);
                        c.VersionCode = ParseLong(f[4], 0);
                        c.MinSdk = (int)ParseLong(f[5], 0);
                        c.TargetSdk = (int)ParseLong(f[6], 0);
                        c.SharedUserId = f[7] == "-" ? null : f[7];
                        c.AppFlags = (int)ParseLong(f[8], 0);
                        c.Signer = f[9];
                        c.SignerSubject = FromB64(f[10]);
                        if (f[11] != "=" && f[11].Length > 0) c.Icon = DecodePng(f[11]);
                        break;
                    case "INSTALLED":
                        if (f.Length < 7) break;
                        c.OnPhone = true;
                        c.InstalledForUser = f[1] == "1";
                        c.CurFlags = (int)ParseLong(f[2], 0);
                        c.CurVersionName = FromB64(f[3]);
                        c.CurVersionCode = ParseLong(f[4], 0);
                        c.CurSigner = f[5];
                        c.CurLabel = FromB64(f[6]);
                        break;
                    case "SHARED":
                        if (f.Length < 4) break;
                        c.SharedMatch = f[2] == "1" ? 1 : (f[2] == "0" ? 0 : -1);
                        c.SharedMember = f[3] == "-" ? null : f[3];
                        break;
                    case "PERM":
                        if (f.Length < 6) break;
                        c.Perms.Add(new PermCheck
                        {
                            Name = f[1], Definer = f[2], Level = (int)ParseLong(f[3], -1), DefinerSystem = f[4] == "1", SameSigner = f[5] == "1"
                        });
                        break;
                    case "ERR":
                        if (f.Length > 1) c.Error = FromB64(f[1]);
                        break;
                    case "DONE":
                        done = true;
                        break;
                }
            }
            if (c.Error == null && !gotApk) c.Error = "the phone's check gave no answer (" + FirstLine(r.Combined) + ")";
            else if (c.Error == null && !done) c.Error = "the phone's check stopped early";
            if (c.Label.Length == 0) c.Label = c.Package;
            AppLog.Write("  inspect " + remoteApk + ": " + (c.Error ?? c.Package + " " + c.VersionName + " target " + c.TargetSdk +
                                                         " signer " + InstallCheck.SignerName(c.SignerSubject) + (c.OnPhone ? " (on phone)" : "")));
            return c;
        }

        /// <summary>Runs the helper with these arguments, copying it to the phone first if it isn't there.</summary>
        public static AdbResult RunHelper(string serial, string args, int timeoutMs)
        {
            string cmd = Prefix(serial) + "shell CLASSPATH=" + RemoteJar + " app_process / com.debloater.AppLister " + args;
            AdbResult r = Adb.Run(cmd, timeoutMs);
            if (r.Output.Contains("DONE") || r.Output.Contains("ERR\t")) return r;
            if (!PushHelper(serial).Ok) return r;
            return Adb.Run(cmd, timeoutMs);
        }

        /// <summary>An installed app's requested permissions with level and granted state (needs PrepareHelper first).</summary>
        public static List<AppPermission> ReadPermissions(string serial, string pkg)
        {
            if (!Adb.IsSafePackageName(pkg)) throw new ArgumentException("bad package");
            AdbResult r = Adb.Run(Prefix(serial) + "shell CLASSPATH=" + RemoteJar + " app_process / com.debloater.AppLister perms " + pkg, 60000);
            var list = new List<AppPermission>();
            bool done = false;
            foreach (string raw in r.Output.Split('\n'))
            {
                string[] f = raw.TrimEnd('\r').Split('\t');
                if (f[0] == "PERM" && f.Length >= 4)
                    list.Add(new AppPermission { Name = f[1], Level = (int)ParseLong(f[2], -1), Granted = f[3] == "1" });
                else if (f[0] == "ERR" && f.Length > 1)
                    throw new InvalidOperationException(FromB64(f[1]));
                else if (f[0] == "DONE")
                    done = true;
            }
            if (!done) throw new InvalidOperationException("the phone's check gave no answer (" + FirstLine(r.Combined) + ")");
            return list;
        }

        // ================================================================= default apps, permissions, battery

        /// <summary>
        /// Default-app roles: role name, what it's called, the intent that apps for it handle, and (optional)
        /// a broadcast they must also receive. WhatsApp opens "smsto:" links but can't be the SMS app; only
        /// apps that receive SMS_DELIVER can.
        /// </summary>
        public static readonly string[][] Roles =
        {
            new[] { "android.app.role.DIALER", "phone app", "-a android.intent.action.DIAL -d tel:123", "" },
            new[] { "android.app.role.SMS", "SMS app", "-a android.intent.action.SENDTO -d smsto:123", "-a android.provider.Telephony.SMS_DELIVER" },
            new[] { "android.app.role.BROWSER", "browser", "-a android.intent.action.VIEW -c android.intent.category.BROWSABLE -d http://example.com/", "" },
            new[] { "android.app.role.HOME", "home screen", "-a android.intent.action.MAIN -c android.intent.category.HOME", "" },
        };

        /// <summary>Never offered: Settings' FallbackHome is the "phone is starting" screen, not a home screen.</summary>
        static readonly HashSet<string> NotCandidates = new HashSet<string> { "com.android.settings" };

        public static string RoleHolder(string serial, string role)
        {
            AdbResult r = Adb.Shell(serial, "cmd role get-role-holders " + role, 20000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string t = raw.Trim();
                if (Adb.IsSafePackageName(t) && t.Contains(".")) return t;
            }
            return null;
        }

        /// <summary>The apps that can be picked for a role (an entry of Roles).</summary>
        public static List<string> RoleCandidates(string serial, string[] role)
        {
            List<string> result = ComponentPackages(serial, "pm query-activities --components " + role[2]);
            if (role.Length > 3 && role[3].Length > 0)
            {
                List<string> receivers = ComponentPackages(serial, "pm query-receivers --components " + role[3]);
                result = result.Where(receivers.Contains).ToList();
            }
            return result.Where(p => !NotCandidates.Contains(p)).ToList();
        }

        static List<string> ComponentPackages(string serial, string cmd)
        {
            var result = new List<string>();
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string t = raw.Trim();
                int slash = t.IndexOf('/');
                if (slash <= 0) continue;
                string pkg = t.Substring(0, slash);
                if (Adb.IsSafePackageName(pkg) && !result.Contains(pkg)) result.Add(pkg);
            }
            return result;
        }

        public static ActionResult SetRoleHolder(string serial, string role, string pkg)
        {
            if (!Adb.IsSafePackageName(pkg)) return ActionResult.Fail("Invalid package name");
            AdbResult r = Adb.Shell(serial, "cmd role add-role-holder " + role + " " + pkg, 30000);
            AppLog.Write("  adb shell cmd role add-role-holder " + role + " " + pkg + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            string now = RoleHolder(serial, role);
            if (now == pkg) return new ActionResult { Ok = true, Message = "done" };
            return ActionResult.Fail(Explain(r.Combined, "The phone didn't accept it as the default" + (now != null ? " (still " + now + ")" : "") + "."));
        }

        public static ActionResult ClearRoleHolders(string serial, string role)
        {
            AdbResult r = Adb.Shell(serial, "cmd role clear-role-holders " + role, 30000);
            AppLog.Write("  adb shell cmd role clear-role-holders " + role + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            return RoleHolder(serial, role) == null ? new ActionResult { Ok = true, Message = "done" } : ActionResult.Fail(Explain(r.Combined, "The phone kept its default app."));
        }

        static readonly Regex SafePermission = new Regex(@"^[A-Za-z0-9_.]+$");

        /// <summary>pm grant / pm revoke for permissions that only ADB can give (protection level "development").</summary>
        public static ActionResult SetPermission(string serial, string pkg, string perm, bool grant)
        {
            if (!Adb.IsSafePackageName(pkg) || !SafePermission.IsMatch(perm)) return ActionResult.Fail("Invalid name");
            string cmd = "pm " + (grant ? "grant " : "revoke ") + pkg + " " + perm;
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            string text = r.Combined.Trim();
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + text);
            bool ok = r.ExitCode == 0 && !text.ToLowerInvariant().Contains("exception");
            return ok ? new ActionResult { Ok = true, Message = "done" } : ActionResult.Fail(Explain(text, FirstLine(text)));
        }

        /// <summary>Battery-optimization exemptions: package -> "user" (added by the user) or "system" (built in).</summary>
        public static Dictionary<string, string> BatteryExemptions(string serial)
        {
            var map = new Dictionary<string, string>();
            AdbResult r = Adb.Shell(serial, "cmd deviceidle whitelist", 30000);
            foreach (string raw in r.Output.Split('\n'))
            {
                // user,com.whatsapp,10234   system,com.android.phone,1001   system-excidle,...
                string[] f = raw.Trim().Split(',');
                if (f.Length < 2 || !Adb.IsSafePackageName(f[1])) continue;
                string kind = f[0].StartsWith("user") ? "user" : "system";
                string prev;
                if (!map.TryGetValue(f[1], out prev) || kind == "system") map[f[1]] = kind;
            }
            return map;
        }

        public static ActionResult SetBatteryExemption(string serial, string pkg, bool exempt)
        {
            if (!Adb.IsSafePackageName(pkg)) return ActionResult.Fail("Invalid package name");
            string cmd = "cmd deviceidle whitelist " + (exempt ? "+" : "-") + pkg;
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            string text = r.Combined.Trim();
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + text);
            string lower = text.ToLowerInvariant();
            bool ok = (lower.Contains("added") || lower.Contains("removed")) && !lower.Contains("exception");
            return ok ? new ActionResult { Ok = true, Message = "done" } : ActionResult.Fail(Explain(text, FirstLine(text)));
        }

        /// <summary>Friendly text for the usual ADB refusals, or the fallback.</summary>
        public static string Explain(string text, string fallback)
        {
            string lower = (text ?? "").ToLowerInvariant();
            // The same refusal comes worded in several ways depending on the command.
            if (lower.Contains("securityexception") && (lower.Contains("does not have android.permission") || lower.Contains("permission denial") ||
                                                        lower.Contains("was not granted") || lower.Contains("must hold permission")))
                return "The phone blocked this. On realme/OPPO/OnePlus turn on Developer options › \"Disable permission monitoring\", then try again.";
            if (lower.Contains("unknown package") || lower.Contains("package not found")) return "That app isn't installed. " + FirstLine(text);
            return string.IsNullOrEmpty(fallback) ? FirstLine(text) : fallback;
        }

        public static ActionResult InstallFromDir(string serial, string dir)
        {
            if (dir == null || !Directory.Exists(dir)) return ActionResult.Fail("backup folder not found");
            List<string> files = Directory.GetFiles(dir, "*.apk")
                .OrderBy(f => Path.GetFileName(f).Equals("base.apk", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ToList();
            return Install(serial, files);
        }

        static string ExplainInstallFailure(string text)
        {
            string[,] known =
            {
                { "INSTALL_FAILED_USER_RESTRICTED", "Blocked by the phone. Turn on \"Install via USB\" in Developer options (realme may ask you to sign in) and accept the prompt on the phone." },
                { "INSTALL_FAILED_ABORTED", "The install was cancelled on the phone." },
                { "INSTALL_FAILED_UPDATE_INCOMPATIBLE", "A version signed by someone else is already installed. Uninstall it first." },
                { "INSTALL_FAILED_VERSION_DOWNGRADE", "A newer version is already on the phone, and Android doesn't allow installing an older one over it." },
                { "INSTALL_FAILED_NO_MATCHING_ABIS", "This APK isn't made for this phone's processor." },
                { "INSTALL_FAILED_OLDER_SDK", "This app needs a newer Android version." },
                { "INSTALL_FAILED_MISSING_SPLIT", "This app comes in several APK files. Drop the whole folder (or .apks file) to install them together." },
                { "INSTALL_FAILED_INSUFFICIENT_STORAGE", "Not enough free storage on the phone." },
                { "INSTALL_FAILED_SHARED_USER_INCOMPATIBLE", "This app is built to run as part of a phone's system, and this phone's system is signed by a different company. It can't be installed here without root." },
                { "INSTALL_FAILED_DEPRECATED_SDK_VERSION", "This app was made for a very old Android version, and the phone refused it even with the override." },
                { "INSTALL_FAILED_DUPLICATE_PERMISSION", "Another app on the phone already defines the same permission (usually a differently signed copy of this app). Uninstall that one first." },
                { "INSTALL_FAILED_CONFLICTING_PROVIDER", "Another app on the phone uses the same internal name (usually a differently signed copy of this app). Uninstall that one first." },
                { "INSTALL_FAILED_TEST_ONLY", "It's a developer test build, and the phone refused it." },
                { "INSTALL_FAILED_VERIFICATION_FAILURE", "The phone's app check (Play Protect or the phone maker's) blocked it." },
                { "INSTALL_FAILED_INVALID_APK", "The APK files don't fit together (missing or mismatched parts), or one is damaged." },
                { "INSTALL_PARSE_FAILED_NO_CERTIFICATES", "The APK isn't signed properly, so Android won't install it." },
                { "INSTALL_PARSE_FAILED", "The APK file is damaged or not a valid app." },
            };
            for (int i = 0; i < known.GetLength(0); i++)
            {
                if (text.Contains(known[i, 0])) return known[i, 1];
            }
            foreach (string l in text.Split('\n'))
            {
                if (l.Contains("Failure")) return l.Trim();
            }
            return FirstLine(text);
        }

        // ================================================================= helpers

        static long ParseLong(string s, long def)
        {
            long v;
            return long.TryParse(s, out v) ? v : def;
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

        static string FromB64(string s)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)).Replace('\t', ' ').Replace('\n', ' ').Trim(); }
            catch (FormatException) { return ""; }
        }

        internal static Image DecodePng(string b64)
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(b64);
                using (var ms = new MemoryStream(bytes))
                using (Image img = Image.FromStream(ms))
                {
                    return new Bitmap(img);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
