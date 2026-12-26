using System.Collections.Generic;

namespace Debloater
{
    /// <summary>
    /// An app from Debloater's curated list: apps that use Shizuku (or permissions only ADB can give) to do things
    /// Android normally doesn't allow, without root. Debloater installs them from the developer's own GitHub
    /// releases, and only if the download is signed with the developer's key pinned here.
    /// </summary>
    public class PowerApp
    {
        public string Name;
        public string Package;
        public string Section;        // heading the app is listed under
        public string Summary;        // what it unlocks
        public string Uses;           // what it needs: Shizuku, an ADB-only permission, another app
        public bool NeedsShizuku;     // doesn't do its main job without Shizuku
        public int MinSdk;            // oldest Android it installs on (API level)
        public string Repo;           // GitHub "owner/name" its releases come from
        public string[] Assets;       // regexes for the release's APK, tried in order; {abi} = each of the phone's CPU types
        public string[] TestKeyAssets; // builds signed with Android's public test key, for phones that need them (ColorOS device owner)
        public string Signer;         // SHA-256 of the signing certificate, as Android reports it (the original key if it was rotated)
        public string Developer;      // who signs it
        public string License;
        public string Note = "";      // caveats shown with the app
        public string Warning = "";   // risks the user has to accept before installing ("" = none)
        public string TestedOn = "";  // phones and Android versions where Debloater's tests passed; "" = not tested yet
    }

    public static class PowerApps
    {
        public const string ShizukuPackage = "moe.shizuku.privileged.api";

        /// <summary>The permission every Shizuku app asks for; finding it shows which installed apps use Shizuku.</summary>
        public const string ShizukuPermission = "moe.shizuku.manager.permission.API_V23";

        /// <summary>
        /// The official Shizuku. Its last release (13.6.0, May 2025) doesn't work on MediaTek phones, and on
        /// Android 17 apps can't connect to it (RikkaApps/Shizuku issue 2180).
        /// </summary>
        public static readonly PowerApp OfficialShizuku = new PowerApp
        {
            Name = "Shizuku",
            Package = ShizukuPackage,
            Section = "Shizuku",
            Summary = "Lets the apps below use ADB-level system access, without root.",
            Uses = "It stops when the phone restarts. Debloater can start it again over USB or Wi-Fi.",
            MinSdk = 24,
            Repo = "RikkaApps/Shizuku",
            Assets = new[] { @"^shizuku-v.*-release\.apk$" },
            Signer = "268b5590e868fb08bae7e0ac413564cd1ff88f5ccff74af9dbd0dc918e30db30",
            Developer = "RikkaApps",
            License = "Apache-2.0",
            Note = "Not updated since May 2025. It doesn't work on MediaTek phones or Android 17.",
            TestedOn = "realme GT Neo 3T (Android 14): installs and starts over ADB"
        };

        /// <summary>
        /// thedjchi's build of Shizuku: same package name and API, so every Shizuku app works with it, but a
        /// different signing key. Fixes MediaTek and Android 17, and can start itself after a restart.
        /// The call recorder and Canta recommend it too.
        /// </summary>
        public static readonly PowerApp ForkShizuku = new PowerApp
        {
            Name = "Shizuku (thedjchi's build)",
            Package = ShizukuPackage,
            Section = "Shizuku",
            Summary = "The same Shizuku, with fixes for MediaTek phones and Android 17.",
            Uses = "On Android 11 and newer it can start itself after a restart, over Wi-Fi, and restarts Shizuku if it stops. " +
                   "Debloater gives it the permission it needs for that.",
            MinSdk = 24,
            Repo = "thedjchi/Shizuku",
            Assets = new[] { @"^shizuku-v.*-thedjchi\.apk$" },
            Signer = "947e81ed49d6cde4006bd64b94ab69e63f50074ce01451d1bf30acb14e591f37",
            Developer = "thedjchi (Alex Chi)",
            License = "Apache-2.0",
            Note = "It replaces the official Shizuku, so only one of them can be installed. Its developer has paused work on it.",
            TestedOn = "Android 14 and 17 emulators: installs, starts over ADB, starts again when the phone connects"
        };

        /// <summary>The apps that use Shizuku, in the order they're listed.</summary>
        public static readonly PowerApp[] Apps =
        {
            // ---------------------------------------------------------------- remove restrictions
            new PowerApp
            {
                Name = "ShizuCallRecorder",
                Package = "com.kitsumed.shizucallrecorder",
                Section = "Remove restrictions",
                Summary = "Record both sides of phone calls. Android has blocked this for normal apps since Android 9.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 30,
                Repo = "kitsumed/ShizuCallRecorder",
                Assets = new[] { @"^ShizuCallRecorder-.*\.apk$" },
                Signer = "9d3565f7c56e00ad830be8572684bb95b2f2a555e1c3ca403f948819125877ea",
                Developer = "kitsumed",
                License = "GPL-3.0",
                Note = "It uses hidden parts of Android, so it may not work on every phone. Wi-Fi calling and apps like WhatsApp work only sometimes.",
                Warning = "In many countries you must tell the other person, or get their consent, before recording a call. The app doesn't do that for you."
            },
            new PowerApp
            {
                Name = "IMD (It's My Device)",
                Package = "com.soul_99.suIMD",
                Section = "Remove restrictions",
                Summary = "Banking and other apps that refuse to open while developer options or USB debugging are on: IMD turns them off " +
                          "while you use those apps, and back on when you leave.",
                Uses = "Needs one ADB-only permission, which Debloater gives. Shizuku is optional.",
                MinSdk = 24,
                Repo = "soul-99/SU_IMD",
                Assets = new[] { @"\.apk$" },
                Signer = "37d3da6f421ab3c2472183609c7a34ac6b47e05462464ce4a7269ee7b956d46e",
                Developer = "soul-99",
                License = "GPL-3.0",
                Note = "While USB debugging is hidden, Debloater can't reach the phone."
            },
            new PowerApp
            {
                Name = "Wi-Fi Password Manager",
                Package = "io.github.wifi_password_manager",
                Section = "Remove restrictions",
                Summary = "See, search and copy the password of every Wi-Fi network the phone has saved.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 29,
                Repo = "Khh-vu/wifi-password-manager",
                Assets = new[] { @"^app-release\.apk$" },
                Signer = "34ffa2ee658fe036b6c5d292aeb25145de6957ed52edd99f4beb8d6b3631c1ff",
                Developer = "Khh-vu",
                License = "MIT"
            },
            new PowerApp
            {
                Name = "InstallerX Revived",
                Package = "com.rosan.installer.x.revived",
                Section = "Remove restrictions",
                Summary = "Replaces the phone's app installer. Installs split-app bundles (APKS, XAPK, APKM), and installs " +
                          "without asking each time.",
                Uses = "Needs Shizuku for silent installs and its advanced options.",
                MinSdk = 26,
                Repo = "wxxsfxyzm/InstallerX-Revived",
                Assets = new[] { @"^InstallerX-Revived-online-.*\.apk$" },
                Signer = "48260df784f9b4901a17a8a74aa676dcde3ba7a26bbb59f9832420cc8a6b3e8e",
                Developer = "wxxsfxyzm",
                License = "GPL-3.0"
            },

            // ---------------------------------------------------------------- mod apps
            new PowerApp
            {
                Name = "NPatch",
                Package = "top.nkbe.npatch",
                Section = "Mod apps",
                Summary = "Runs Xposed modules inside the apps you choose, without root, by patching those apps. " +
                          "With the module below it removes the screenshot block from an app.",
                Uses = "Uses Shizuku to install the patched apps.",
                MinSdk = 28,
                Repo = "7723mod/NPatch",
                Assets = new[] { @"^manager-.*-release\.apk$" },
                Signer = "db73788534affc4bfa3ae16040a2d3a2c2b63edea1e07f3a1cf9aff4dd0995a8",
                Developer = "NPatch (7723mod)",
                License = "GPL-3.0",
                Warning = "A patched app is a modified copy, so the original has to be uninstalled first and its data is lost unless it syncs. " +
                          "It won't update from the Play Store; patch each new version again. Banking apps, Google Wallet and many games " +
                          "refuse to run patched."
            },
            new PowerApp
            {
                Name = "Disable FLAG_SECURE (module for NPatch)",
                Package = "com.varuns2002.disable_flag_secure",
                Section = "Mod apps",
                Summary = "Lets you take screenshots and screen recordings in an app that blocks them, once NPatch has patched it with this module.",
                Uses = "Needs NPatch. Only works per app: Android doesn't allow removing the block for the whole phone without root.",
                MinSdk = 26,
                Repo = "VarunS2002/Xposed-Disable-FLAG_SECURE",
                Assets = new[] { @"^Xposed-Disable-FLAG_SECURE_.*\.apk$" },
                Signer = "c0d5cb12508b943489232e31c24f11c3cd1a179d38e02c60ac7b09cf5121f578",
                Developer = "VarunS2002",
                License = "GPL-3.0",
                Note = "Netflix and other protected video still record black: that block is in the phone's hardware.",
                Warning = "Don't use it to save other people's disappearing photos or private chats."
            },
            new PowerApp
            {
                Name = "Morphe",
                Package = "app.morphe.manager",
                Section = "Mod apps",
                Summary = "Patches YouTube, YouTube Music and Reddit on the phone to remove ads, with 100+ other options.",
                Uses = "Shizuku is optional: with it, patched apps install without asking.",
                MinSdk = 26,
                Repo = "MorpheApp/morphe-manager",
                Assets = new[] { @"^morphe-manager-.*\.apk$" },
                Signer = "0b6c9515afb195fac59601696ba0a7907a0b217ccf720b43148427ccf64343e7",
                Developer = "Morphe",
                License = "GPL-3.0"
            },

            // ---------------------------------------------------------------- control what apps do
            new PowerApp
            {
                Name = "Blocker",
                Package = "com.merxury.blocker",
                Section = "Control what apps do",
                Summary = "Switch off the parts inside an app you don't want, such as trackers, ad services and background " +
                          "services, and keep the rest of the app working.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 24,
                Repo = "lihenggui/blocker",
                Assets = new[] { @"-foss-release\.apk$" },
                Signer = "4b9f7f5390a12a93e4449093bec7bd46e602e492fdd1eef2dfc0b60d2a1a518a",
                Developer = "lihenggui",
                License = "GPL-3.0",
                Note = "Switching off the wrong part can stop an app working; Blocker can switch it back on."
            },
            new PowerApp
            {
                Name = "AppOpsNext",
                Package = "dev.izumi.appopsnext",
                Section = "Control what apps do",
                Summary = "Control the hidden permissions Settings doesn't show, such as reading the clipboard or running in the background.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 33,
                Repo = "1zumiii/AppOpsNext",
                Assets = new[] { @"^AppOpsNext-.*\.apk$" },
                Signer = "7816703c5a94356af9124d96e581db4d9e2c007bffd5e5fe259f27e16757a178",
                Developer = "1zumiii",
                License = "GPL-3.0",
                Note = "Made for Android 15 and newer."
            },
            new PowerApp
            {
                Name = "ShizuWall",
                Package = "com.arslan.shizuwall",
                Section = "Control what apps do",
                Summary = "Block internet access for chosen apps, without using up the phone's VPN slot.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 30,
                Repo = "AhmetCanArslan/ShizuWall",
                Assets = new[] { @"^ShizuWall-.*\.apk$" },
                Signer = "6dedbdd903c543ab3a00bb493b4c064d10cc1e5b909e48d75ce322c3edb70dc9",
                Developer = "Ahmet Can Arslan",
                License = "GPL-3.0",
                Note = "Its blocking stops when the phone restarts, until Shizuku is running again."
            },
            new PowerApp
            {
                Name = "Hail",
                Package = "com.aistra.hail",
                Section = "Control what apps do",
                Summary = "Freeze apps so they can't run at all, not even in the background, and unfreeze them with one tap.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 23,
                Repo = "aistra0528/Hail",
                Assets = new[] { @"^Hail-v.*\.apk$" },
                Signer = "17c2463c1e002b99cb502cdcda067e8352c630ffc4d7af3fd442926e54dd3e78",
                Developer = "Aistra",
                License = "GPL-3.0"
            },

            // ---------------------------------------------------------------- change the system
            new PowerApp
            {
                Name = "DarQ Reborn",
                Package = "com.mohitarora.darqreborn",
                Section = "Change the system",
                Summary = "Force dark mode on apps that don't have one, app by app.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 29,
                Repo = "Arora-Sir/DarQ-Reborn",
                Assets = new[] { @"^DarQ-Reborn\..*\.apk$" },
                // Rotated to 17f714751e1e8154... in 3.2.0 with a signed lineage; Android reports the original key.
                Signer = "e0ffb2dc934eed434e3a51c2f6ebd7c25d5670d506532a3607ebae83a0f6b3af",
                Developer = "Arora-Sir",
                License = "Apache-2.0"
            },
            new PowerApp
            {
                Name = "Volume Manager",
                Package = "moe.chensi.volume",
                Section = "Change the system",
                Summary = "Set a different volume for each app, such as quieter games while music plays.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 33,
                Repo = "yume-chan/VolumeManager",
                Assets = new[] { @"\.apk$" },
                Signer = "74cdd6422595d84f046eab3e96bf29401b2346532300c6155d50122d589235dc",
                Developer = "yume-chan",
                License = "GPL-2.0"
            },
            new PowerApp
            {
                Name = "Extendroid",
                Package = "dev.legendsayantan.extendroid",
                Section = "Change the system",
                Summary = "Run apps in floating, resizable windows, like on a computer.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 29,
                Repo = "legendsayantan/Extendroid",
                Assets = new[] { @"^Extendroid_.*\.apk$" },
                Signer = "f4627f020898506993568aac8abaaa5c707d3842d7731638e1ccad536f89ea7c",
                Developer = "legendsayantan",
                License = "GPL-3.0"
            },
            new PowerApp
            {
                Name = "NetToggle",
                Package = "com.dhangofa.networktoggle",
                Section = "Change the system",
                Summary = "A quick-settings tile to force 5G only, 4G only or another network mode, per SIM.",
                Uses = "Needs Shizuku.",
                NeedsShizuku = true,
                MinSdk = 24,
                Repo = "Dhangofa/NetToggle",
                Assets = new[] { @"^NetToggle\.apk$", @"\.apk$" },
                Signer = "b55309ba4b158203ba430e34ade46618f387642abd346ef6b416d3e753b15611",
                Developer = "Dhangofa",
                License = "GPL-3.0",
                Note = "With 5G only, calls may fail where 5G calling (VoNR) isn't available."
            },
            new PowerApp
            {
                Name = "SmartIsland",
                Package = "com.agupta07505.smartisland",
                Section = "Change the system",
                Summary = "A Dynamic Island around the camera: music, calls (also WhatsApp and Telegram), timers, navigation, " +
                          "deliveries, downloads and charging, in a floating pill.",
                Uses = "Needs overlay and notification access, which it asks for. Shizuku is optional, for one-tap setup; " +
                       "Debloater can also give it one ADB-only permission.",
                MinSdk = 26,
                Repo = "agupta07505/SmartIsland",
                Assets = new[] { @"^SmartIsland-v.*\.apk$" },
                Signer = "d998c22b04294aaf7ef0e27775e03d26eeea1b434541c3c19f61a35de44bf0d3",
                Developer = "agupta07505",
                License = "GPL-3.0",
                Note = "On realme, OPPO and OnePlus, allow it to run in the background (App info › Battery) or the island can disappear."
            },
            new PowerApp
            {
                Name = "ColorBlendr",
                Package = "com.drdisagree.colorblendr",
                Section = "Change the system",
                Summary = "Pick your own Material You colors for the whole phone.",
                Uses = "Needs Shizuku. Some options need root.",
                NeedsShizuku = true,
                MinSdk = 31,
                Repo = "Mahmud0808/ColorBlendr",
                Assets = new[] { @"^ColorBlendr.*\.apk$" },
                Signer = "4af4ffa12ce90815a1775c4604ea16c19f5bed2a6e09ae7c3c92815982af052e",
                Developer = "Mahmudul Hasan",
                License = "GPL-3.0",
                Note = "Phone makers' own theme systems (ColorOS, One UI, HyperOS) can override its colors."
            },

            // ---------------------------------------------------------------- more
            new PowerApp
            {
                Name = "ShizuStore",
                Package = "me.timschneeberger.shizustore",
                Section = "Find more",
                Summary = "An app store for hundreds more Shizuku apps, from the community-run awesome-shizuku list, with updates.",
                Uses = "With Shizuku it installs and updates apps without asking each time.",
                MinSdk = 24,
                Repo = "timschneeb/ShizuStore",
                Assets = new[] { @"^ShizuStore-.*\.apk$" },
                Signer = "e762ffc15d2f8de8ab191df53ea5a525f90d3ff37956fcd4e304e0340bafbaba",
                Developer = "Tim Schneeberger",
                License = "GPL-3.0",
                Note = "Debloater hasn't checked the apps it lists."
            }
        };

        public static List<PowerApp> All()
        {
            var all = new List<PowerApp> { OfficialShizuku, ForkShizuku };
            all.AddRange(Apps);
            return all;
        }
    }
}
