using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Debloater
{
    /// <summary>What the phone's own APK parser says about an APK file (helper "inspect").</summary>
    public class ApkCheck
    {
        public string Error;          // the check itself failed

        // the APK
        public string Package = "";
        public string Label = "";
        public string VersionName = "";
        public long VersionCode;
        public int MinSdk;
        public int TargetSdk;
        public string SharedUserId;   // null = none
        public int AppFlags;
        public string Signer = "-";   // SHA-256 of the signing certificate(s)
        public string SignerSubject = "";
        public Image Icon;

        // the phone
        public int PhoneSdk;
        public string[] PhoneAbis = new string[0];
        public string PlatformSigner = "-";

        // the same package already on the phone
        public bool OnPhone;
        public bool InstalledForUser;
        public int CurFlags;
        public string CurVersionName = "";
        public long CurVersionCode;
        public string CurSigner = "-";
        public string CurLabel = "";

        public int SharedMatch = -1;  // -1 = no other app uses that shared user, 0 = different signer, 1 = same
        public string SharedMember;

        public List<PermCheck> Perms = new List<PermCheck>();
    }

    public class PermCheck
    {
        public string Name;
        public string Definer;        // "-" = unknown (the app's own permission, or not on this phone)
        public int Level = -1;        // PermissionInfo.protectionLevel
        public bool DefinerSystem;
        public bool SameSigner;       // the APK is signed like the app that defines the permission
    }

    public enum Verdict
    {
        Ready,
        Warning,
        Blocked,
        Unknown
    }

    public class CheckVerdict
    {
        public Verdict Level = Verdict.Ready;
        public string Summary = "";
        public List<string> Lines = new List<string>();
        public List<string> InstallFlags = new List<string>();
        public List<string> AdbGrantable = new List<string>(); // permissions Debloater can give with pm grant
    }

    /// <summary>One app to install: its files, their copies on the phone, and what the check found.</summary>
    public class InstallPlan
    {
        public ApkSet Set;
        public List<string> Remote;   // copies on the phone; null = install from the PC
        public ApkCheck Check;
        public CheckVerdict Verdict;

        public string Name
        {
            get
            {
                if (Check != null && Check.Error == null && Check.Label.Length > 0) return Check.Label;
                return Set.Name;
            }
        }

        public string Package
        {
            get { return Check != null && Check.Error == null && Check.Package.Length > 0 ? Check.Package : null; }
        }
    }

    /// <summary>Turns an ApkCheck into a plain-English verdict: will it install, and will it work.</summary>
    public static class InstallCheck
    {
        /// <summary>The base APK of a set: base.apk, else the biggest file that isn't a config/split part.</summary>
        public static int BaseIndex(List<string> files)
        {
            int best = -1;
            long bestSize = -1;
            for (int i = 0; i < files.Count; i++)
            {
                string name = Path.GetFileName(files[i]).ToLowerInvariant();
                int us = name.IndexOf('_');
                string plain = us > 0 && name.Substring(0, us).All(char.IsDigit) ? name.Substring(us + 1) : name; // bundles: "0_base.apk"
                if (plain == "base.apk") return i;
                if (plain.StartsWith("config.") || plain.StartsWith("split_")) continue;
                long size = 0;
                try { size = new FileInfo(files[i]).Length; }
                catch (Exception) { }
                if (size > bestSize)
                {
                    best = i;
                    bestSize = size;
                }
            }
            return best >= 0 ? best : 0;
        }

        public const int FLAG_SYSTEM = 0x1;
        const int FLAG_TEST_ONLY = 0x100;

        const int PROTECTION_MASK_BASE = 0xf;
        const int PROTECTION_SIGNATURE = 2;
        const int PROTECTION_SIGNATURE_OR_SYSTEM = 3;
        const int PROTECTION_INTERNAL = 4;
        const int FLAG_DEVELOPMENT = 0x20;
        const int FLAG_APPOP = 0x40;
        const int FLAG_ROLE = 0x4000000;

        public const string BypassLowTargetSdk = "--bypass-low-target-sdk-block";
        public const string AllowTestOnly = "-t";

        static readonly Dictionary<string, string> FriendlyPerms = new Dictionary<string, string>
        {
            { "CAPTURE_AUDIO_OUTPUT", "record calls" },
            { "MODIFY_PHONE_STATE", "control calls and the mobile network" },
            { "READ_PRIVILEGED_PHONE_STATE", "read SIM and phone identifiers" },
            { "CALL_PRIVILEGED", "call emergency numbers" },
            { "CONTROL_INCALL_EXPERIENCE", "show the in-call screen" },
            { "WRITE_SECURE_SETTINGS", "change secure system settings" },
            { "INSTALL_PACKAGES", "install apps without asking" },
            { "DELETE_PACKAGES", "uninstall apps without asking" },
            { "STATUS_BAR", "control the status bar" },
            { "MANAGE_USERS", "manage users" },
            { "INTERACT_ACROSS_USERS", "work across users" },
            { "INTERACT_ACROSS_USERS_FULL", "work across users" },
            { "READ_LOGS", "read system logs" },
            { "DUMP", "read system diagnostics" },
            { "MANAGE_APP_OPS_MODES", "change other apps' permissions" },
            { "GRANT_RUNTIME_PERMISSIONS", "grant permissions to apps" },
            { "REBOOT", "restart the phone" },
            { "DEVICE_POWER", "control power" },
            { "WRITE_APN_SETTINGS", "change mobile data settings" },
            { "SET_ANIMATION_SCALE", "change animation speed" },
            { "CHANGE_CONFIGURATION", "change system configuration" },
            { "BIND_DEVICE_ADMIN", "act as a device admin" },
            { "CONNECTIVITY_INTERNAL", "control networking" },
        };

        public static string Friendly(string perm)
        {
            string shortName = perm.Substring(perm.LastIndexOf('.') + 1);
            string f;
            return FriendlyPerms.TryGetValue(shortName, out f) ? f + " (" + shortName + ")" : shortName;
        }

        public static string AndroidName(int sdk)
        {
            switch (sdk)
            {
                case 21: return "5.0";
                case 22: return "5.1";
                case 23: return "6";
                case 24: return "7.0";
                case 25: return "7.1";
                case 26: return "8.0";
                case 27: return "8.1";
                case 28: return "9";
                case 29: return "10";
                case 30: return "11";
                case 31: return "12";
                case 32: return "12L";
                case 33: return "13";
                case 34: return "14";
                case 35: return "15";
                case 36: return "16";
                default: return sdk <= 0 ? "?" : (sdk < 21 ? "4" : "API " + sdk);
            }
        }

        /// <summary>The oldest targetSdk Android installs without the override (Android 14: 23, Android 15+: 24).</summary>
        public static int MinTargetSdk(int phoneSdk)
        {
            if (phoneSdk >= 35) return 24;
            if (phoneSdk >= 34) return 23;
            return 0;
        }

        /// <summary>CPU types the APK files contain native code for (lib/&lt;abi&gt;/...). Empty = pure Java app.</summary>
        public static HashSet<string> NativeAbis(IEnumerable<string> files)
        {
            var abis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in files)
            {
                try
                {
                    using (ZipArchive zip = ZipFile.OpenRead(f))
                    {
                        foreach (ZipArchiveEntry e in zip.Entries)
                        {
                            string[] parts = e.FullName.Split('/');
                            if (parts.Length >= 3 && parts[0] == "lib" && parts[1].Length > 0 && parts[2].EndsWith(".so")) abis.Add(parts[1]);
                        }
                    }
                }
                catch (Exception)
                {
                    // the phone's check reports damaged files
                }
            }
            return abis;
        }

        static bool Same(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && a != "-" && !a.Contains("?") && a == b;
        }

        /// <summary>"O" or "CN" of a certificate subject such as "CN=Android,OU=Android,O=Google Inc.,L=Mountain View".</summary>
        public static string SignerName(string subject)
        {
            Dictionary<string, string> d = ParseSubject(subject);
            string v;
            if (d.TryGetValue("O", out v) && v.Length > 0) return v;
            if (d.TryGetValue("CN", out v) && v.Length > 0) return v;
            return string.IsNullOrEmpty(subject) ? "unknown" : subject;
        }

        static Dictionary<string, string> ParseSubject(string subject)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(subject)) return d;
            var part = new System.Text.StringBuilder();
            var parts = new List<string>();
            for (int i = 0; i < subject.Length; i++)
            {
                char c = subject[i];
                if (c == '\\' && i + 1 < subject.Length) { part.Append(subject[++i]); continue; }
                if (c == ',') { parts.Add(part.ToString()); part.Length = 0; continue; }
                part.Append(c);
            }
            parts.Add(part.ToString());
            foreach (string p in parts)
            {
                int eq = p.IndexOf('=');
                if (eq > 0 && !d.ContainsKey(p.Substring(0, eq).Trim())) d[p.Substring(0, eq).Trim()] = p.Substring(eq + 1).Trim();
            }
            return d;
        }

        /// <summary>The public keys anyone can sign with: Android Studio's debug key and AOSP's test keys.</summary>
        public static bool IsPublicTestKey(string subject)
        {
            Dictionary<string, string> d = ParseSubject(subject);
            string cn, o, l;
            d.TryGetValue("CN", out cn);
            d.TryGetValue("O", out o);
            d.TryGetValue("L", out l);
            if (cn == "Android Debug") return true;
            return cn == "Android" && o == "Android" && l == "Mountain View";
        }

        public static CheckVerdict Analyze(ApkCheck c, HashSet<string> apkAbis)
        {
            var v = new CheckVerdict();
            if (c == null || c.Error != null)
            {
                v.Level = Verdict.Unknown;
                v.Summary = "Couldn't check it first";
                v.Lines.Add("Debloater couldn't check this app before installing" + (c != null ? ": " + c.Error : "") + ".");
                v.Lines.Add("You can still install it; the phone will say if something is wrong.");
                return v;
            }

            var blockers = new List<string>();
            var warnings = new List<string>();
            var good = new List<string>();
            var notes = new List<string>();

            bool platformSigned = Same(c.Signer, c.PlatformSigner);
            bool curSystem = c.OnPhone && (c.CurFlags & FLAG_SYSTEM) != 0;
            bool sameAsCurrent = c.OnPhone && Same(c.Signer, c.CurSigner);
            string name = c.Label.Length > 0 && c.Label != c.Package ? c.Label : c.Package;
            string curName = c.CurLabel.Length > 0 && c.CurLabel != c.Package ? c.CurLabel : name;

            // ---- will it install?
            if (c.MinSdk > 0 && c.PhoneSdk > 0 && c.MinSdk > c.PhoneSdk)
                blockers.Add("It needs Android " + AndroidName(c.MinSdk) + " or newer. This phone has Android " + AndroidName(c.PhoneSdk) + ".");

            if (apkAbis != null && apkAbis.Count > 0 && c.PhoneAbis.Length > 0 && !apkAbis.Any(a => c.PhoneAbis.Contains(a)))
                blockers.Add("It's made for a different kind of processor (" + string.Join(", ", apkAbis.ToArray()) +
                             "). This phone needs " + c.PhoneAbis[0] + ".");

            if (c.OnPhone && !sameAsCurrent)
            {
                if (curSystem)
                    blockers.Add("It has the same package name as the built-in " + curName + ", but it isn't signed by the same company. " +
                                 "Android never lets an app replace a built-in one that's signed differently.");
                else
                    blockers.Add("A copy of " + curName + " signed by someone else is already on the phone. " +
                                 "Uninstall that one first if you want this one (its data will be lost).");
            }
            else if (c.OnPhone && c.VersionCode < c.CurVersionCode)
            {
                blockers.Add("A newer version (" + c.CurVersionName + ") is already on the phone" + (curSystem ? ", built in" : "") +
                             ". Android doesn't allow installing an older version over a newer one." +
                             (curSystem ? "" : " Uninstall the newer one first if you really want this version (its data will be lost)."));
            }

            if (c.SharedUserId != null && c.SharedMatch == 0 && !platformSigned)
                blockers.Add("It's built to run as part of the phone's system (shared user \"" + c.SharedUserId + "\"), " +
                             "so it only installs on phones whose system is signed by the same company. This phone's isn't.");

            // ---- what it replaces
            if (c.OnPhone && sameAsCurrent && c.VersionCode >= c.CurVersionCode)
            {
                bool same = c.VersionCode == c.CurVersionCode;
                string change = same ? "same version, " + c.VersionName : c.CurVersionName + " → " + c.VersionName;
                string verb = same ? "Reinstalls" : "Updates";
                if (curSystem && !c.InstalledForUser)
                    good.Add("Brings back the built-in " + curName + " that was removed (" + change + "). It keeps its system permissions. " +
                             "Tip: Restore in the app list does this without a download.");
                else if (curSystem)
                    good.Add(verb + " the built-in " + curName + " (" + change + "). It keeps its system permissions and your data.");
                else
                    good.Add(verb + " " + curName + " (" + change + "). Your data is kept.");
            }
            else if (!c.OnPhone)
            {
                notes.Add("A new app on this phone.");
            }

            // ---- automatic fixes
            int minTarget = MinTargetSdk(c.PhoneSdk);
            if (c.TargetSdk > 0 && c.TargetSdk < minTarget)
            {
                v.InstallFlags.Add(BypassLowTargetSdk);
                warnings.Add("It was made for a very old Android version (" + AndroidName(c.TargetSdk) + "). Android " +
                             AndroidName(c.PhoneSdk) + " blocks such apps; Debloater installs it with the override, but parts of it may not work.");
            }
            if ((c.AppFlags & FLAG_TEST_ONLY) != 0)
            {
                v.InstallFlags.Add(AllowTestOnly);
                notes.Add("It's a developer test build; Debloater allows that when installing.");
            }

            // ---- will it work?
            bool keepsSystemPowers = curSystem && sameAsCurrent;
            if (platformSigned)
            {
                good.Add("It's signed with the same key as your phone's system, so it gets full system permissions.");
            }
            else if (!keepsSystemPowers)
            {
                var missing = new List<string>();
                foreach (PermCheck p in c.Perms)
                {
                    if (p.Level < 0 || p.SameSigner || !p.DefinerSystem) continue;
                    int baseLevel = p.Level & PROTECTION_MASK_BASE;
                    if (baseLevel != PROTECTION_SIGNATURE && baseLevel != PROTECTION_SIGNATURE_OR_SYSTEM && baseLevel != PROTECTION_INTERNAL) continue;
                    if ((p.Level & FLAG_APPOP) != 0) continue;  // the user can allow it in Settings › Special app access
                    if ((p.Level & FLAG_ROLE) != 0) continue;   // given when it's made the default app
                    if ((p.Level & FLAG_DEVELOPMENT) != 0)
                    {
                        if (!v.AdbGrantable.Contains(p.Name)) v.AdbGrantable.Add(p.Name);
                        continue;
                    }
                    if (!missing.Contains(p.Name)) missing.Add(p.Name);
                }
                if (missing.Count > 0)
                {
                    List<string> shown = missing.OrderBy(m => FriendlyPerms.ContainsKey(m.Substring(m.LastIndexOf('.') + 1)) ? 0 : 1)
                        .Take(4).Select(Friendly).ToList();
                    warnings.Add("It asks for " + missing.Count + " permission" + (missing.Count == 1 ? "" : "s") +
                                 " that only apps built into the phone get, such as: " + string.Join("; ", shown.ToArray()) +
                                 ". Installed this way it won't get them, so features that need them won't work.");
                }
                if (v.AdbGrantable.Count > 0)
                    notes.Add("Debloater can give it " + string.Join("; ", v.AdbGrantable.Select(Friendly).ToArray()) + " after installing.");
            }

            // ---- who made it
            string signedBy = "Signed by: " + SignerName(c.SignerSubject);
            if (c.Signer == "-") blockers.Add("It isn't signed, so Android will refuse it.");
            else if (IsPublicTestKey(c.SignerSubject) && !platformSigned)
                warnings.Add("It's signed with a public test key that anyone can use, so it's probably a modified copy. " +
                             "Only install it if you trust where it came from.");
            else if (sameAsCurrent)
                signedBy += " (the same as the copy on your phone)";

            // ---- verdict
            if (blockers.Count > 0)
            {
                v.Level = Verdict.Blocked;
                v.Summary = "Won't install";
            }
            else if (warnings.Count > 0)
            {
                v.Level = Verdict.Warning;
                v.Summary = "Installs, but read the notes";
            }
            else
            {
                v.Level = Verdict.Ready;
                v.Summary = c.OnPhone ? (c.VersionCode > c.CurVersionCode ? "Ready (update)" : "Ready") : "Ready to install";
            }
            v.Lines.AddRange(blockers.Select(b => "✖  " + b));
            v.Lines.AddRange(warnings.Select(w => "⚠  " + w));
            v.Lines.AddRange(good.Select(g => "✔  " + g));
            v.Lines.AddRange(notes.Select(n => "•  " + n));
            v.Lines.Add("•  " + signedBy);
            return v;
        }
    }
}
