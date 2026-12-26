using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Debloater
{
    /// <summary>A hidden permission (Android "app op") that Settings doesn't show, or only shows somewhere deep.</summary>
    public class OpInfo
    {
        public string Op;            // name for "cmd appops"
        public string Title;
        public string Description;
        public string Permission;    // shown only for apps that ask for one of these permissions ("|"-separated); null = always shown
        public int MinSdk;
        public bool Foreground;      // has an "only while the app is open" mode
        public bool UserAppsOnly;    // not offered for built-in apps
        public bool PermissionBacked; // tied to a normal permission: blocking it here blocks even with the permission given
        public string PhoneDefault = "allow"; // Android's own default mode ("cmd appops get PKG OP" on an untouched app)
    }

    /// <summary>A permission an installed app asks for, as the phone reports it.</summary>
    public class AppPermission
    {
        public string Name;
        public int Level = -1;       // PermissionInfo.protectionLevel; -1 = unknown
        public bool Granted;

        public string ShortName
        {
            get { return Name.Substring(Name.LastIndexOf('.') + 1); }
        }

        /// <summary>Signature permissions with the "development" flag: only "pm grant" over ADB can give them.</summary>
        public bool AdbOnly
        {
            get
            {
                if (Level < 0) return false;
                int baseLevel = Level & 0xf;
                // Same rule as InstallCheck: "appop" permissions are switched on in Settings (special access) instead.
                return (baseLevel == 2 || baseLevel == 3) && (Level & 0x20) != 0 && (Level & 0x40) == 0;
            }
        }
    }

    /// <summary>Per-app controls beyond the main window: hidden permissions, internet access, ADB-only permissions.</summary>
    public static class AppControls
    {
        public const string OpPrefix = "op:";        // TweakStore ids: op:package:OP -> mode before the change
        public const string NetPrefix = "net:";      // net:package -> "1" (internet was allowed)

        public const string Allow = "allow";
        public const string Ignore = "ignore";       // blocked: the app gets nothing, but isn't told so (fewer crashes than "deny")
        public const string ForegroundMode = "foreground";
        public const string DefaultMode = "default";

        public static readonly OpInfo[] Ops =
        {
            new OpInfo
            {
                Op = "RUN_ANY_IN_BACKGROUND", Title = "Run in the background",
                Description = "When blocked, the app can't run or sync while you're not using it. Same as Restrict background."
            },
            new OpInfo
            {
                Op = "READ_CLIPBOARD", Title = "Read the clipboard",
                Description = "When blocked, the app can't see what you copy, even while it's open."
            },
            new OpInfo
            {
                Op = "WAKE_LOCK", Title = "Keep the phone awake", Permission = "android.permission.WAKE_LOCK",
                Description = "When blocked, the app can't stop the phone sleeping. Saves battery; alarms, music or downloads in it may stop."
            },
            new OpInfo
            {
                Op = "CAMERA", PermissionBacked = true, Title = "Camera", Permission = "android.permission.CAMERA", Foreground = true,
                Description = "When blocked, the camera shows nothing to this app, even with the permission given."
            },
            new OpInfo
            {
                Op = "RECORD_AUDIO", PermissionBacked = true, Title = "Microphone", Permission = "android.permission.RECORD_AUDIO", Foreground = true,
                Description = "When blocked, the app hears silence, even with the permission given."
            },
            new OpInfo
            {
                Op = "FINE_LOCATION", PermissionBacked = true, Title = "Precise location", Permission = "android.permission.ACCESS_FINE_LOCATION", Foreground = true,
                Description = "When blocked, the app gets no precise location, even with the permission given."
            },
            new OpInfo
            {
                Op = "COARSE_LOCATION", PermissionBacked = true, Title = "Approximate location", Permission = "android.permission.ACCESS_COARSE_LOCATION", Foreground = true,
                Description = "When blocked, the app gets no location at all."
            },
            new OpInfo
            {
                Op = "PROJECT_MEDIA", PhoneDefault = "ignore", Title = "Record or cast the screen without asking", UserAppsOnly = true,
                Permission = "android.permission.FOREGROUND_SERVICE_MEDIA_PROJECTION|android.permission.RECORD_AUDIO|android.permission.SYSTEM_ALERT_WINDOW",
                Description = "When allowed, screen recorders and casting apps start without Android's \"Start recording?\" prompt each time."
            },
            new OpInfo
            {
                Op = "ACCESS_RESTRICTED_SETTINGS", Title = "Restricted settings", MinSdk = 33, UserAppsOnly = true,
                Description = "When allowed, an app installed from a file can be given accessibility or notification access, " +
                              "which Android 13 and newer block for such apps."
            },
            new OpInfo
            {
                Op = "SYSTEM_ALERT_WINDOW", PhoneDefault = "default", Title = "Draw over other apps", Permission = "android.permission.SYSTEM_ALERT_WINDOW",
                Description = "When allowed, floating windows and bubbles on top of other apps."
            },
            new OpInfo
            {
                Op = "GET_USAGE_STATS", PhoneDefault = "default", Title = "See which apps you use", Permission = "android.permission.PACKAGE_USAGE_STATS",
                Description = "When allowed, the app can read app usage history."
            },
            new OpInfo
            {
                Op = "REQUEST_INSTALL_PACKAGES", PhoneDefault = "default", Title = "Install other apps", Permission = "android.permission.REQUEST_INSTALL_PACKAGES",
                Description = "When allowed, the app can offer to install APK files."
            },
            new OpInfo
            {
                Op = "MANAGE_EXTERNAL_STORAGE", PhoneDefault = "default", Title = "All files access", Permission = "android.permission.MANAGE_EXTERNAL_STORAGE", MinSdk = 30,
                Description = "When allowed, the app can read and change every file in the phone's storage."
            },
            new OpInfo
            {
                Op = "WRITE_SETTINGS", PhoneDefault = "default", Title = "Change system settings", Permission = "android.permission.WRITE_SETTINGS",
                Description = "When allowed, the app can change settings like brightness and screen timeout."
            },
            new OpInfo
            {
                Op = "SCHEDULE_EXACT_ALARM", PhoneDefault = "default", Title = "Exact alarms", Permission = "android.permission.SCHEDULE_EXACT_ALARM", MinSdk = 31,
                Description = "When blocked, the app can't wake the phone at exact times. Fine for most apps; alarm clocks need it."
            },
            new OpInfo
            {
                Op = "USE_FULL_SCREEN_INTENT", PhoneDefault = "default", Title = "Full-screen notifications", Permission = "android.permission.USE_FULL_SCREEN_INTENT", MinSdk = 34,
                Description = "When allowed, calls and alarms from this app can fill the screen."
            },
            new OpInfo
            {
                Op = "PICTURE_IN_PICTURE", Title = "Picture-in-picture", UserAppsOnly = true,
                Description = "When blocked, the app can't keep playing in a small window when you leave it."
            }
        };

        static readonly Regex OpLine = new Regex(@"^(?:Uid mode:\s*)?([A-Z_]+):\s*([a-z]+)", RegexOptions.Compiled);

        /// <summary>An app's op modes: the app-wide (uid) ones and the package's own. Missing = default.</summary>
        public class OpModes
        {
            public Dictionary<string, string> Uid = new Dictionary<string, string>();
            public Dictionary<string, string> Package = new Dictionary<string, string>();
        }

        public static int AppUid(string serial, string pkg)
        {
            if (!Adb.IsSafePackageName(pkg)) throw new ArgumentException("bad package");
            AdbResult r = Adb.Shell(serial, "cmd package list packages -U --user 0 " + pkg, 20000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("package:" + pkg + " ")) continue;
                Match m = Regex.Match(line, @"uid:(\d+)");
                if (m.Success) return int.Parse(m.Groups[1].Value);
            }
            throw new InvalidOperationException("couldn't find the app's user id");
        }

        static List<KeyValuePair<string, string>> ParseOps(string output)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string raw in (output ?? "").Replace("\r", "").Split('\n'))
            {
                Match m = OpLine.Match(raw.Trim());
                if (m.Success) list.Add(new KeyValuePair<string, string>(m.Groups[1].Value, m.Groups[2].Value));
            }
            return list;
        }

        /// <summary>
        /// "cmd appops get UID" prints the app-wide modes; "cmd appops get PACKAGE" prints the same lines first,
        /// then the package's own. Android uses the app-wide mode when one is set.
        /// </summary>
        public static OpModes ReadOps(string serial, string pkg)
        {
            int uid = AppUid(serial, pkg);
            AdbResult u = Adb.Shell(serial, "cmd appops get " + uid, 30000);
            AdbResult p = Adb.Shell(serial, "cmd appops get --user 0 " + pkg, 30000);
            if (p.ExitCode != 0 && p.Output.Trim().Length == 0) throw new InvalidOperationException(FirstLine(p.Combined));
            var modes = new OpModes();
            List<KeyValuePair<string, string>> uidOps = ParseOps(u.Output);
            List<KeyValuePair<string, string>> all = ParseOps(p.Output);
            foreach (KeyValuePair<string, string> kv in uidOps) modes.Uid[kv.Key] = kv.Value;
            int skip = Math.Min(uidOps.Count, all.Count);
            for (int i = 0; i < skip; i++)
            {
                if (all[i].Key == uidOps[i].Key) continue;
                skip = 0; // not the expected layout: treat every line as the package's own
                break;
            }
            for (int i = skip; i < all.Count; i++) modes.Package[all[i].Key] = all[i].Value;
            return modes;
        }

        /// <summary>
        /// True when the app-wide mode is the one in effect, so that's the one to change. Ops tied to a normal
        /// permission are the exception: their app-wide mode just follows that permission.
        /// </summary>
        public static bool UsesUidLevel(OpInfo op, OpModes modes)
        {
            return !op.PermissionBacked && modes.Uid.ContainsKey(op.Op);
        }

        public static string CurrentMode(OpInfo op, OpModes modes)
        {
            string m;
            if (UsesUidLevel(op, modes)) m = modes.Uid[op.Op];
            else if (!modes.Package.TryGetValue(op.Op, out m)) m = DefaultMode;
            // Android often stores its own default instead of removing the entry; that's still the default.
            return m == op.PhoneDefault ? DefaultMode : m;
        }

        /// <summary>The mode one op has now, at the package or app-wide level ("cmd appops get"); DefaultMode if none is set.</summary>
        static string ReadOneOp(string serial, string pkg, string op, bool uidLevel)
        {
            string target = uidLevel ? AppUid(serial, pkg).ToString() : "--user 0 " + pkg;
            AdbResult r = Adb.Shell(serial, "cmd appops get " + target + " " + op, 20000);
            string found = DefaultMode;
            foreach (string raw in r.Output.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim();
                bool isUid = line.StartsWith("Uid mode:");
                if (isUid != uidLevel) continue;
                Match m = OpLine.Match(line);
                if (m.Success && m.Groups[1].Value == op) found = m.Groups[2].Value;
            }
            return found;
        }

        public const string UidMark = "uid:";

        /// <summary>Changes one op. A mode starting with "uid:" changes the app-wide mode instead of the package's own.</summary>
        public static ActionResult SetOp(string serial, string pkg, string op, string mode)
        {
            bool uid = mode != null && mode.StartsWith(UidMark);
            if (uid) mode = mode.Substring(UidMark.Length);
            if (mode == DefaultMode)
            {
                // Setting an op to its own default removes the override. The literal mode "default" is only that
                // for some ops; for most it would be stored and read as "not allowed".
                OpInfo info = Ops.FirstOrDefault(o => o.Op == op);
                if (info != null) mode = info.PhoneDefault;
            }
            if (!Adb.IsSafePackageName(pkg) || !Regex.IsMatch(op ?? "", "^[A-Z_]+$") ||
                (mode != Allow && mode != Ignore && mode != ForegroundMode && mode != DefaultMode && mode != "deny" && mode != "errored"))
                return ActionResult.Fail("Invalid app op change");
            string cmd = "cmd appops set --user 0 " + (uid ? "--uid " : "") + pkg + " " + op + " " + mode;
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            string lower = r.Combined.ToLowerInvariant();
            if (r.ExitCode != 0 || lower.Contains("error") || lower.Contains("exception") || lower.Contains("unknown"))
                return ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined)));

            // Newer Android versions accept some changes without error but ignore them (for example a camera
            // block on Android 17), so read it back.
            string now = ReadOneOp(serial, pkg, op, uid);
            OpInfo known = Ops.FirstOrDefault(o => o.Op == op);
            string def = known != null ? known.PhoneDefault : Allow;
            bool same = now == mode || ((now == DefaultMode || now == def) && (mode == def || mode == DefaultMode));
            if (!same)
            {
                AppLog.Write("  read back " + op + ": " + now + " (wanted " + mode + ")");
                return ActionResult.Fail("The phone ignored the change: this Android version doesn't let ADB change it." +
                                         (known != null && known.PermissionBacked ? " Turn off the app's permission in Settings instead." : ""));
            }
            return new ActionResult { Ok = true, Message = "done" };
        }

        // ---------------------------------------------------------------- internet

        public enum NetState
        {
            Unsupported,  // Android 12 or older
            Allowed,
            Blocked,
            Unknown       // Android 13 can block but can't read it back
        }

        /// <summary>The helper's "firewall" command: Android's per-app firewall chain (Android 13+).</summary>
        static string[] Firewall(string serial, string what, int uid)
        {
            AdbResult r = Phone.RunHelper(serial, "firewall " + what + " " + uid, 30000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string[] f = raw.TrimEnd('\r').Split('\t');
                if (f[0] == "FW" && f.Length >= 3) return new[] { f[1], f[2] };
                if (f[0] == "ERR" && f.Length > 1)
                {
                    string msg;
                    try { msg = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(f[1])); }
                    catch (FormatException) { msg = f[1]; }
                    throw new InvalidOperationException(msg);
                }
            }
            throw new InvalidOperationException("the phone gave no answer (" + FirstLine(r.Combined) + ")");
        }

        public static NetState ReadNetworking(string serial, string pkg, int sdk)
        {
            if (sdk > 0 && sdk < 33) return NetState.Unsupported;
            string[] fw = Firewall(serial, "state", AppUid(serial, pkg));
            if (fw[1] == "?") return NetState.Unknown;
            return fw[0] != "0" && fw[1] == "2" ? NetState.Blocked : NetState.Allowed;
        }

        public static ActionResult SetNetworking(string serial, string pkg, bool enabled)
        {
            if (!Adb.IsSafePackageName(pkg)) return ActionResult.Fail("Invalid package name");
            try
            {
                int uid = AppUid(serial, pkg);
                string[] fw = Firewall(serial, enabled ? "allow" : "block", uid);
                AppLog.Write("  firewall " + (enabled ? "allow " : "block ") + pkg + " (uid " + uid + ")  ->  chain " + fw[0] + ", rule " + fw[1]);
                if (fw[1] != "?" && (fw[1] == "2") == enabled) return ActionResult.Fail("The phone didn't take the change.");
                return new ActionResult { Ok = true, Message = "done" };
            }
            catch (Exception ex)
            {
                AppLog.Write("  firewall " + pkg + " failed: " + ex.Message);
                return ActionResult.Fail(Phone.Explain(ex.Message, ex.Message));
            }
        }

        /// <summary>Blocks internet again for apps whose block Android forgot when it restarted. Returns how many it re-applied.</summary>
        public static int ReapplyNetworkBlocks(string serial, string deviceId, int sdk, out string error)
        {
            error = null;
            List<string> pkgs = TweakStore.All(deviceId).Where(x => x.Id.StartsWith(NetPrefix)).Select(x => x.Id.Substring(NetPrefix.Length)).ToList();
            int done = 0;
            foreach (string pkg in pkgs)
            {
                NetState state;
                try { state = ReadNetworking(serial, pkg, sdk); }
                catch (Exception ex)
                {
                    error = ex.Message;
                    continue;
                }
                if (state == NetState.Blocked || state == NetState.Unsupported) continue;
                ActionResult r = SetNetworking(serial, pkg, false);
                if (r.Ok && state == NetState.Allowed) done++;
                else if (!r.Ok) error = r.Message;
            }
            return done;
        }

        // ---------------------------------------------------------------- permissions

        /// <summary>The app's requested permissions with level and granted state (helper "perms"; needs Phone.PrepareHelper).</summary>
        public static List<AppPermission> ReadPermissions(string serial, string pkg)
        {
            return Phone.ReadPermissions(serial, pkg);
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
