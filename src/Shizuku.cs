using System;
using System.Collections.Generic;
using System.Linq;

namespace Debloater
{
    public class ShizukuState
    {
        public string Version;     // null = not installed
        public string Build = "";  // "official", "thedjchi's build", or "another build"
        public bool Running;
        public string RunningAs = ""; // "ADB" or "root"
    }

    /// <summary>Shizuku on the phone: which build is installed, whether it runs, and starting it over ADB. All methods block.</summary>
    public static class Shizuku
    {
        public const string Package = PowerApps.ShizukuPackage;

        /// <summary>True when Shizuku's server process is running.</summary>
        public static bool IsRunning(string serial)
        {
            return Read(serial, false).Running;
        }

        public static ShizukuState Read(string serial)
        {
            return Read(serial, true);
        }

        static ShizukuState Read(string serial, bool details)
        {
            var st = new ShizukuState { Version = details ? PowerInstall.InstalledVersion(serial, Package) : null };
            AdbResult ps = Adb.Shell(serial, "ps -A -o USER,NAME", 20000);
            foreach (string raw in ps.Output.Split('\n'))
            {
                string[] f = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 2 && f[1] == "shizuku_server")
                {
                    st.Running = true;
                    st.RunningAs = f[0] == "root" ? "root" : "ADB";
                }
            }
            if (details && st.Version != null)
            {
                string signer = InstalledSigner(serial);
                st.Build = signer == PowerApps.OfficialShizuku.Signer ? "official"
                    : signer == PowerApps.ForkShizuku.Signer ? "thedjchi's build"
                    : "another build";
            }
            return st;
        }

        /// <summary>The installed copy's signer, read with the helper from its APK on the phone.</summary>
        static string InstalledSigner(string serial)
        {
            string apk = ApkPath(serial);
            if (apk == null || !Phone.PrepareHelper(serial).Ok) return null;
            ApkCheck c = Phone.InspectApk(serial, apk, 0);
            return c.Error == null ? c.Signer : null;
        }

        static string ApkPath(string serial)
        {
            AdbResult r = Adb.Shell(serial, "pm path --user 0 " + Package, 20000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string t = raw.Trim();
                if (t.StartsWith("package:") && t.EndsWith("/base.apk") && t.IndexOfAny(new[] { ' ', ';', '\'', '"', '$', '`' }) < 0) return t.Substring(8);
            }
            return null;
        }

        /// <summary>
        /// Starts (or restarts) Shizuku with the starter it ships, lib/ABI/libshizuku.so next to its APK. Shizuku 13.x
        /// and thedjchi's build both have it; the old start.sh in Android/data is gone.
        /// </summary>
        public static ActionResult Start(string serial)
        {
            string apk = ApkPath(serial);
            if (apk == null) return ActionResult.Fail("Shizuku isn't installed.");
            string dir = apk.Substring(0, apk.Length - "/base.apk".Length);
            AdbResult ls = Adb.Shell(serial, "ls " + dir + "/lib/", 20000);
            string[] abis = ls.Output.Split(new[] { '\n', '\r', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
            string abi = new[] { "arm64", "x86_64", "arm", "x86" }.FirstOrDefault(abis.Contains);
            if (abi == null) return ActionResult.Fail("Couldn't find Shizuku's starter on the phone. Open Shizuku once, then try again.");
            string cmd = dir + "/lib/" + abi + "/libshizuku.so";
            AdbResult r = Adb.Shell(serial, cmd, 60000);
            string text = r.Combined.Trim();
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + text.Replace("\n", " | "));
            if (text.Contains("exit with 0")) return new ActionResult { Ok = true, Message = "Shizuku is running." };
            string fatal = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("fatal:"));
            return ActionResult.Fail(fatal != null ? fatal.Substring(6).Trim() : "Shizuku didn't start: " + text.Split('\n').Last().Trim());
        }

        /// <summary>Packages on the phone that ask for Shizuku's permission (helper "requesters").</summary>
        public static List<string> Clients(string serial)
        {
            var list = new List<string>();
            AdbResult r = Phone.RunHelper(serial, "requesters " + PowerApps.ShizukuPermission, 60000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string[] f = raw.TrimEnd('\r').Split('\t');
                if (f[0] == "REQ" && f.Length >= 2 && f[1] != Package) list.Add(f[1]);
            }
            return list;
        }
    }
}
