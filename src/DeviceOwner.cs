using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Debloater
{
    /// <summary>What stands between this phone and a device owner, and who owns it now.</summary>
    public class OwnerState
    {
        public string OwnerPackage;                                   // null = no device owner
        public List<string> ExtraUsers = new List<string>();          // users other than the main one ("999 Clone apps")
        public List<string> AccountTypes = new List<string>();        // friendly names, one per signed-in account
        public bool ColorOS;                                          // realme / OPPO / OnePlus: needs the test-key build
        public bool Miui;                                             // Xiaomi: needs "USB debugging (Security settings)"
        public bool Samsung;
        public int Sdk;
    }

    /// <summary>
    /// Sets an app up as the phone's device owner over ADB ("dpm set-device-owner"), the step that gives apps such as
    /// OwnDroid and Dhizuku their extra powers. All methods block.
    /// </summary>
    public static class DeviceOwner
    {
        public static readonly PowerApp OwnDroid = new PowerApp
        {
            Name = "OwnDroid",
            Package = "com.bintianqi.owndroid",
            Section = "Device Owner",
            Summary = "A control panel for device-owner powers: fully hide apps, stop apps being uninstalled, give or deny any " +
                      "permission without asking, turn off the camera or USB, lock the phone to one app, add users and more.",
            MinSdk = 23,
            Repo = "BinTianqi/OwnDroid",
            Assets = new[] { @"^OwnDroid-v[\d.]+\.apk$" },
            TestKeyAssets = new[] { @"^OwnDroid-v[\d.]+-testkey\.apk$" },
            Signer = "e5d5db176a742c566ba6020ac24d93fabda5f6952d7fccae9e3a46e9848e83b5",
            Developer = "BinTianqi",
            License = "GPL-3.0",
            TestedOn = "Android 14 and 17 emulators: installs and becomes device owner (also with the accounts workaround)"
        };

        public static readonly PowerApp Dhizuku = new PowerApp
        {
            Name = "Dhizuku",
            Package = "com.rosan.dhizuku",
            Section = "Device Owner",
            Summary = "Holds device-owner powers and shares them with other apps that support it, such as Hail, InstallerX and OwnDroid. " +
                      "Like Shizuku, but for device-owner powers.",
            MinSdk = 23,
            Repo = "iamr0s/Dhizuku",
            Assets = new[] { @"^Dhizuku_v[\d.]+\.apk$" },
            TestKeyAssets = new[] { @"^Dhizuku_v[\d.]+-testkey\.apk$" },
            Signer = "8934df3b402d650e0ec7b5d1e3a8cfcc1181b4378e1b8df257ea126d474c685a",
            Developer = "iamr0s",
            License = "GPL-3.0"
        };

        public static readonly PowerApp[] Apps = { OwnDroid, Dhizuku };

        static readonly Regex Component = new Regex(@"^[A-Za-z0-9_.]+/[A-Za-z0-9_.$]+$");

        public static OwnerState Read(string serial)
        {
            var st = new OwnerState();
            AdbResult props = Adb.Shell(serial, "\"getprop ro.build.version.sdk; getprop ro.build.version.oplusrom; getprop ro.build.version.opporom; " +
                                                "getprop ro.product.brand; getprop ro.miui.ui.version.name; getprop ro.mi.os.version.name\"", 20000);
            string[] p = props.Output.Replace("\r", "").Split('\n');
            Func<int, string> at = i => i < p.Length ? p[i].Trim() : "";
            int sdk;
            int.TryParse(at(0), out sdk);
            st.Sdk = sdk;
            string brand = at(3).ToLowerInvariant();
            st.ColorOS = at(1).Length > 0 || at(2).Length > 0 || brand == "oppo" || brand == "realme" || (brand == "oneplus" && sdk >= 31);
            st.Miui = at(4).Length > 0 || at(5).Length > 0;
            st.Samsung = brand == "samsung";

            // current owner
            AdbResult dp = Adb.Shell(serial, "dumpsys device_policy", 30000);
            bool inOwner = false;
            foreach (string raw in dp.Output.Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                if (t == "Device Owner:" || t.StartsWith("Device Owner: ")) inOwner = true;
                else if (inOwner && t.StartsWith("package="))
                {
                    st.OwnerPackage = t.Substring(8);
                    break;
                }
                else if (inOwner && t.EndsWith(":") && !t.StartsWith("admin")) inOwner = false;
            }

            // other users: work profile, private space, app cloning
            AdbResult users = Adb.Shell(serial, "pm list users", 20000);
            foreach (Match m in Regex.Matches(users.Output, @"UserInfo\{(\d+):([^:}]*):"))
            {
                if (m.Groups[1].Value == "0") continue;
                st.ExtraUsers.Add(m.Groups[1].Value + " " + FriendlyUser(m.Groups[1].Value, m.Groups[2].Value));
            }

            // signed-in accounts: only their kinds are shown, never the addresses
            AdbResult acc = Adb.Shell(serial, "dumpsys account", 30000);
            bool user0 = true;
            foreach (string raw in acc.Output.Replace("\r", "").Split('\n'))
            {
                string t = raw.Trim();
                Match u = Regex.Match(t, @"^User UserInfo\{(\d+):");
                if (u.Success) user0 = u.Groups[1].Value == "0";
                Match a = Regex.Match(t, @"^Account \{name=.*, type=([^}]+)\}");
                if (a.Success && user0) st.AccountTypes.Add(FriendlyAccount(a.Groups[1].Value));
            }
            return st;
        }

        static string FriendlyUser(string id, string name)
        {
            string n = name.ToLowerInvariant();
            if (id == "999" || n.Contains("clone") || n.Contains("dual") || n.Contains("分身")) return "app cloning (cloned apps)";
            if (n.Contains("private")) return "private space";
            if (n.Contains("work") || n.Contains("managed")) return "work profile";
            return "\"" + name + "\"";
        }

        static string FriendlyAccount(string type)
        {
            string t = type.ToLowerInvariant();
            if (t == "com.google") return "Google";
            if (t.Contains("heytap") || t.Contains("oppo") || t.Contains("coloros")) return "HeyTap (realme/OPPO)";
            if (t.Contains("xiaomi")) return "Xiaomi";
            if (t.Contains("samsung") || t.Contains("osp")) return "Samsung";
            if (t.Contains("whatsapp")) return "WhatsApp";
            if (t.Contains("telegram")) return "Telegram";
            if (t.Contains("microsoft") || t.Contains("outlook")) return "Microsoft";
            if (t.Contains("facebook") || t.Contains("meta")) return "Facebook";
            if (t.Contains("instagram")) return "Instagram";
            return type;
        }

        /// <summary>The app's device-admin receiver, as the phone reports it (for example com.bintianqi.owndroid/.Receiver).</summary>
        public static string FindReceiver(string serial, string pkg)
        {
            if (!Adb.IsSafePackageName(pkg)) return null;
            AdbResult r = Adb.Shell(serial, "cmd package query-receivers --components -a android.app.action.DEVICE_ADMIN_ENABLED -p " + pkg + " --user 0", 20000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string t = raw.Trim();
                if (t.StartsWith(pkg + "/") && Component.IsMatch(t)) return t;
            }
            return null;
        }

        /// <summary>
        /// Makes the app the device owner. Android refuses while accounts are signed in, but only checks that once
        /// setup is complete; with accounts present, setup is briefly marked unfinished (as OwnDroid does through
        /// Shizuku) and always marked finished again afterwards.
        /// </summary>
        public static ActionResult Activate(string serial, string component, bool hasAccounts)
        {
            if (!Component.IsMatch(component ?? "")) return ActionResult.Fail("Invalid receiver name");
            bool changedSetup = false;
            try
            {
                if (hasAccounts && SystemSwitches.GetSetting(serial, "secure", "user_setup_complete") == "1")
                {
                    ActionResult put = SystemSwitches.PutSetting(serial, "secure", "user_setup_complete", "0");
                    if (!put.Ok) return ActionResult.Fail("Couldn't prepare the phone: " + put.Message);
                    changedSetup = true;
                    RefreshSetup(serial);
                }
                string cmd = "dpm set-device-owner " + component;
                AdbResult r = Adb.Shell(serial, cmd, 60000);
                string text = r.Combined.Trim();
                AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + FirstLine(text));
                if (text.Contains("Success")) return new ActionResult { Ok = true, Message = "done" };
                return ActionResult.Fail(Explain(text, hasAccounts));
            }
            finally
            {
                if (changedSetup)
                {
                    ActionResult back = SystemSwitches.PutSetting(serial, "secure", "user_setup_complete", "1");
                    if (!back.Ok) AppLog.Write("  COULDN'T put user_setup_complete back to 1: " + back.Message);
                    RefreshSetup(serial);
                }
            }
        }

        static void RefreshSetup(string serial)
        {
            AdbResult r = Phone.RunHelper(serial, "setup-state", 30000);
            AppLog.Write("  refresh setup state  ->  " + FirstLine(r.Output.Contains("SETUP\tok") ? "ok" : r.Combined));
        }

        static string Explain(string text, bool hadAccounts)
        {
            string lower = text.ToLowerInvariant();
            if (lower.Contains("already some accounts"))
                return hadAccounts
                    ? "Android still refused because accounts are signed in. Remove them in Settings › Passwords & accounts, " +
                      "set up the device owner, then add them back."
                    : "Android refused because accounts are signed in. Remove them in Settings › Passwords & accounts and try again.";
            if (lower.Contains("several users") || lower.Contains("already several"))
                return "Android refused because the phone has other users: delete cloned apps (app cloning), the work profile and the private space first.";
            if (lower.Contains("is already set") || lower.Contains("already has a device owner"))
                return "This phone already has a device owner. Turn it off in that app first; only one can exist.";
            if (lower.Contains("provisioningprecondition"))
                return "The phone refused this build. On realme, OPPO and OnePlus phones Debloater has to use the test-key build.";
            if (lower.Contains("manage_device_admins"))
                return "Xiaomi blocks this until you turn on Developer options › \"USB debugging (Security settings)\".";
            if (lower.Contains("user limit"))
                return "Samsung phones don't allow a device owner to be set this way.";
            if (lower.Contains("unknown admin") || lower.Contains("not installed"))
                return "The app isn't installed properly on the phone. Install it again.";
            return FirstLine(text);
        }

        static string FirstLine(string s)
        {
            foreach (string l in (s ?? "").Split('\n'))
            {
                string t = l.Trim();
                if (t.Length > 0 && !t.StartsWith("at ") && !t.StartsWith("Exception occurred")) return t.Length > 300 ? t.Substring(0, 300) : t;
            }
            return "";
        }
    }
}
