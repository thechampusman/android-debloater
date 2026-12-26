using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Debloater
{
    /// <summary>
    /// Installs an app from Debloater's curated list: newest GitHub release, the right APK for the phone,
    /// checked on the phone before installing. Blocks; call it from a background thread.
    /// </summary>
    public static class PowerInstall
    {
        /// <summary>SHA-256 of Android's public "testkey" certificate (anyone can sign with it).</summary>
        public const string TestKeySigner = "a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc";

        public static string[] PhoneAbis(string serial)
        {
            string list = Adb.Shell(serial, "getprop ro.product.cpu.abilist", 20000).Output.Trim();
            return list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
        }

        /// <summary>
        /// Downloads, checks and installs the app. With testKey, takes the test-key build: its signature proves
        /// nothing, so GitHub's published checksum must match instead.
        /// </summary>
        public static ActionResult Install(string serial, PowerApp app, bool testKey, Action<string> status, Action<int> progress)
        {
            status("Looking up the newest " + app.Name + " on GitHub...");
            Release rel = GitHubApps.Latest(app.Repo);
            string[] patterns = testKey ? app.TestKeyAssets : app.Assets;
            if (patterns == null) return ActionResult.Fail(app.Name + " has no test-key build.");
            ReleaseAsset asset = GitHubApps.Pick(rel, patterns, PhoneAbis(serial));
            if (asset == null) return ActionResult.Fail(app.Name + " " + rel.Tag + " has no file for this phone.");
            if (testKey && string.IsNullOrEmpty(asset.Sha256))
                return ActionResult.Fail("GitHub didn't publish a checksum for " + asset.Name + ", so Debloater can't check that it's genuine.");

            status("Downloading " + asset.Name + "...");
            string file = GitHubApps.Download(asset, app.Package, progress);
            AppLog.Write("Downloaded " + asset.Name + " (" + rel.Tag + ", sha256 " + GitHubApps.Sha256Of(file) + ")");

            status("Checking " + app.Name + " on the phone...");
            ActionResult helper = Phone.PrepareHelper(serial);
            if (!helper.Ok) return helper;
            var files = new List<string> { file };
            List<string> remotes;
            try
            {
                ActionResult push = Phone.PushForInstall(serial, files, 0, null, out remotes);
                if (!push.Ok) return push;
                ApkCheck check = Phone.InspectApk(serial, remotes[0], 0);
                if (check.Error != null) return ActionResult.Fail("Couldn't check the download: " + check.Error);
                if (check.Package != app.Package)
                    return ActionResult.Fail("The download is " + check.Package + ", not " + app.Package + ". Debloater won't install it.");
                string want = testKey ? TestKeySigner : app.Signer;
                if (check.Signer != want)
                    return ActionResult.Fail("The download isn't signed with " + app.Developer + "'s key, so Debloater won't install it. " +
                                             "(Signed by " + InstallCheck.SignerName(check.SignerSubject) + ".)");
                CheckVerdict verdict = InstallCheck.Analyze(check, InstallCheck.NativeAbis(files));
                if (verdict.Level == Verdict.Blocked)
                    return ActionResult.Fail(string.Join("\n", verdict.Lines.Where(l => l.StartsWith("✖")).Select(l => l.Substring(1).Trim()).ToArray()));

                status("Installing " + app.Name + " " + check.VersionName + "...");
                ActionResult r = Phone.Install(serial, files, remotes, verdict.InstallFlags);
                if (r.Ok) r.Message = app.Name + " " + check.VersionName + " installed.";
                return r;
            }
            finally
            {
                Phone.CleanupInstallFiles(serial);
            }
        }

        /// <summary>The version installed on the phone, or null if it isn't installed for user 0.</summary>
        public static string InstalledVersion(string serial, string pkg)
        {
            if (!Adb.IsSafePackageName(pkg)) return null;
            AdbResult list = Adb.Shell(serial, "pm list packages --user 0 " + pkg, 20000);
            if (!list.Output.Split('\n').Any(l => l.Trim() == "package:" + pkg)) return null;
            AdbResult r = Adb.Shell(serial, "dumpsys package " + pkg, 30000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string t = raw.Trim();
                if (t.StartsWith("versionName=")) return t.Substring(12);
            }
            return "";
        }
    }
}
