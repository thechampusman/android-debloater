using System.Collections.Generic;

namespace Debloater
{
    /// <summary>
    /// Guidance shown in the "Note" column. Unknown packages simply get no note.
    /// Critical = removing it can break calls, Wi-Fi, the home screen or even boot.
    /// Caution  = works for many people but you lose a real feature.
    /// Bloat    = commonly removed preinstalled extras (still restorable).
    /// </summary>
    public static class PackageHints
    {
        static readonly Dictionary<string, string> Critical = new Dictionary<string, string>
        {
            { "android", "Android system itself" },
            { "com.android.systemui", "Status bar, notifications, navigation" },
            { "com.android.settings", "Settings app" },
            { "com.android.phone", "Calls & mobile network" },
            { "com.android.server.telecom", "Call handling" },
            { "com.android.incallui", "In-call screen" },
            { "com.android.contacts", "Phone dialer & contacts (realme)" },
            { "com.android.mms.service", "SMS/MMS sending" },
            { "com.android.providers.settings", "Stores system settings" },
            { "com.android.providers.telephony", "Stores SMS & APN settings" },
            { "com.android.providers.contacts", "Stores contacts" },
            { "com.android.providers.media", "Media storage" },
            { "com.android.providers.media.module", "Media storage" },
            { "com.google.android.providers.media.module", "Media storage" },
            { "com.android.providers.downloads", "Download manager" },
            { "com.android.externalstorage", "File storage access" },
            { "com.android.shell", "ADB shell - this tool needs it" },
            { "com.android.packageinstaller", "Installs apps" },
            { "com.google.android.packageinstaller", "Installs apps" },
            { "com.android.permissioncontroller", "Permission popups" },
            { "com.google.android.permissioncontroller", "Permission popups" },
            { "com.android.networkstack", "Networking" },
            { "com.google.android.networkstack", "Networking" },
            { "com.android.networkstack.tethering", "Hotspot / tethering" },
            { "com.google.android.networkstack.tethering", "Hotspot / tethering" },
            { "com.android.wifi.resources", "Wi-Fi" },
            { "com.google.android.wifi.resources", "Wi-Fi" },
            { "com.android.bluetooth", "Bluetooth" },
            { "com.google.android.bluetooth", "Bluetooth" },
            { "com.android.keychain", "Certificates / secure connections" },
            { "com.android.location.fused", "Location" },
            { "com.android.carrierconfig", "Carrier configuration" },
            { "com.android.webview", "WebView - many apps break without it" },
            { "com.google.android.webview", "WebView - many apps break without it" },
            { "org.codeaurora.ims", "VoLTE / Wi-Fi calling" },
            { "com.oppo.launcher", "Home screen (realme / ColorOS launcher)" },
            { "com.oplus.appplatform", "realme UI core services" },
            { "com.oplus.exsystemservice", "realme UI core services" },
            { "com.oplus.persist.system", "realme UI core services" },
            { "com.oplus.persist.multimedia", "realme UI core services" },
            { "com.oplus.uiengine", "realme UI core services" },
            { "com.oplus.wirelesssettings", "Wi-Fi / Bluetooth settings pages" },
            { "com.coloros.wirelesssettings", "Wi-Fi / Bluetooth settings pages" },
            { "com.oplus.securitypermission", "Permission manager" },
            { "com.coloros.securitypermission", "Permission manager" },
            { "com.oplus.simsettings", "SIM settings" },
            { "com.coloros.simsettings", "SIM settings" },
        };

        static readonly Dictionary<string, string> Caution = new Dictionary<string, string>
        {
            { "com.google.android.gms", "Google Play services - Google apps & notifications need it" },
            { "com.google.android.gsf", "Google services framework" },
            { "com.android.vending", "Play Store" },
            { "com.android.mms", "Messages app" },
            { "com.android.nfc", "NFC / tap to pay" },
            { "com.android.se", "Secure element (payments)" },
            { "com.android.stk", "SIM toolkit" },
            { "com.android.cellbroadcastreceiver", "Emergency alerts" },
            { "com.android.cellbroadcastreceiver.module", "Emergency alerts" },
            { "com.google.android.cellbroadcastreceiver", "Emergency alerts" },
            { "com.android.documentsui", "File picker used by many apps" },
            { "com.google.android.documentsui", "File picker used by many apps" },
            { "com.android.certinstaller", "Certificate installer" },
            { "com.android.vpndialogs", "VPN apps need it" },
            { "com.coloros.safecenter", "Security center (auto-start, permissions)" },
            { "com.oplus.safecenter", "Security center (auto-start, permissions)" },
            { "com.oplus.battery", "Battery settings" },
            { "com.coloros.oppoguardelf", "Battery management" },
            { "com.oplus.athena", "Background / memory management" },
            { "com.oplus.cosa", "System performance service" },
            { "com.oplus.romupdate", "System update components" },
            { "com.oplus.ota", "System updates" },
            { "com.oplus.sau", "System app updates" },
            { "com.coloros.sau", "System app updates" },
            { "com.oplus.location", "Location service" },
            { "com.heytap.themestore", "Theme Store - wallpapers/themes may break" },
            { "com.oplus.wallpapers", "Wallpaper picker" },
            { "com.coloros.phonemanager", "Phone Manager (cleaner, security)" },
            { "com.oplus.camera", "Camera" },
            { "com.oppo.camera", "Camera" },
            { "com.coloros.gallery3d", "Gallery" },
            { "com.coloros.filemanager", "File Manager" },
            { "com.coloros.alarmclock", "Clock & alarms" },
            { "com.heytap.openid", "Device ID service some apps use" },
            { "com.google.android.inputmethod.latin", "Gboard keyboard - keep unless you installed another" },
            { "com.android.inputmethod.latin", "Keyboard - keep unless you installed another" },
        };

        static readonly string[] CautionPrefixes =
        {
            "com.qualcomm.", "com.qti.", "vendor.qti.", "org.codeaurora."
        };

        static readonly Dictionary<string, string> Bloat = new Dictionary<string, string>
        {
            // realme / HeyTap / ColorOS extras
            { "com.heytap.browser", "realme / HeyTap Browser" },
            { "com.heytap.music", "realme Music" },
            { "com.oppo.music", "Music" },
            { "com.heytap.market", "App Market" },
            { "com.heytap.cloud", "HeyTap Cloud" },
            { "com.heytap.pictorial", "Lock screen magazine" },
            { "com.heytap.yoli", "Video feed" },
            { "com.heytap.mcs", "HeyTap push messages" },
            { "com.heytap.speechassist", "Breeno voice assistant" },
            { "com.heytap.quicksearchbox", "Global search" },
            { "com.oppo.quicksearchbox", "Global search" },
            { "com.nearme.statistics.rom", "Usage analytics" },
            { "com.oplus.statistics.rom", "Usage analytics" },
            { "com.nearme.gamecenter", "Game Center" },
            { "com.opos.ads", "Ad service" },
            { "com.opos.cs", "Ad service" },
            { "com.realmecomm.app", "realme Community" },
            { "com.realme.link", "realme Link" },
            { "com.finshell.wallet", "Wallet / PaySa" },
            { "com.coloros.gamespace", "Game Space" },
            { "com.coloros.gamespaceui", "Game Space overlay" },
            { "com.oplus.games", "Games" },
            { "com.coloros.childrenspace", "Kid Space" },
            { "com.coloros.smartdrive", "Driving mode" },
            { "com.coloros.video", "Video player" },
            { "com.coloros.soundrecorder", "Recorder" },
            { "com.coloros.compass2", "Compass" },
            { "com.coloros.weather2", "Weather" },
            { "com.coloros.assistantscreen", "Smart Assistant (left screen)" },
            { "com.coloros.floatassistant", "Assistive Ball" },
            { "com.coloros.oshare", "OShare" },
            { "com.coloros.healthcheck", "Phone diagnostics" },
            // 3rd-party preloads
            { "com.facebook.katana", "Facebook" },
            { "com.facebook.appmanager", "Facebook App Manager (preload)" },
            { "com.facebook.services", "Facebook Services (preload)" },
            { "com.facebook.system", "Facebook App Installer (preload)" },
            { "com.netflix.mediaclient", "Netflix" },
            { "com.netflix.partner.activation", "Netflix partner (preload)" },
            { "com.amazon.mShop.android.shopping", "Amazon Shopping" },
            { "in.amazon.mShop.android.shopping", "Amazon Shopping" },
            { "com.amazon.appmanager", "Amazon App Manager (preload)" },
            { "com.linkedin.android", "LinkedIn" },
            { "com.flipkart.android", "Flipkart" },
            // Google extras
            { "com.google.android.apps.youtube.music", "YouTube Music" },
            { "com.google.android.apps.tachyon", "Google Meet" },
            { "com.google.android.videos", "Google TV" },
            { "com.google.android.apps.subscriptions.red", "Google One" },
            { "com.google.android.apps.podcasts", "Google Podcasts" },
            { "com.google.android.apps.magazines", "Google News" },
            { "com.google.android.feedback", "Google Feedback" },
            { "com.google.android.apps.wellbeing", "Digital Wellbeing" },
            { "com.google.android.apps.googleassistant", "Google Assistant" },
            { "com.google.ar.lens", "Google Lens" },
            { "com.google.android.apps.docs", "Google Drive" },
            { "com.google.android.apps.photos", "Google Photos" },
            { "com.google.android.keep", "Google Keep" },
            { "com.google.android.projection.gearhead", "Android Auto" },
            { "com.google.android.printservice.recommendation", "Print service suggestions" },
        };

        /// <summary>
        /// Sets Safety / Note / Description from the built-in notes and the UAD-ng list.
        /// When both rate a package, the more cautious rating wins.
        /// </summary>
        public static void Apply(AppEntry e)
        {
            Safety mine = Safety.Unknown;
            string mineText = null;
            string text;
            if (Critical.TryGetValue(e.Package, out text))
            {
                mine = Safety.Unsafe;
                mineText = text;
            }
            else if (Caution.TryGetValue(e.Package, out text))
            {
                mine = Safety.Expert;
                mineText = text;
            }
            else
            {
                foreach (string prefix in CautionPrefixes)
                {
                    if (e.Package.StartsWith(prefix))
                    {
                        mine = Safety.Expert;
                        mineText = "Qualcomm component (calls, mobile data, Wi-Fi)";
                        break;
                    }
                }
                if (mineText == null && Bloat.TryGetValue(e.Package, out text))
                {
                    mine = Safety.Recommended;
                    mineText = text;
                }
            }

            UadInfo uad = UadList.Get(e.Package);
            Safety uadLevel = uad != null ? uad.Removal : Safety.Unknown;
            string uadFirst = uad != null ? FirstLine(uad.Description) : "";

            e.Safety = (Safety)System.Math.Max((int)mine, (int)uadLevel);
            if (mineText != null && (mine >= uadLevel || uadFirst.Length == 0)) e.Note = mineText;
            else e.Note = uadFirst;

            string desc = "";
            if (mineText != null) desc = mineText + ".";
            if (uad != null && uad.Description.Length > 0)
                desc = desc.Length > 0 ? desc + "\n\n" + uad.Description : uad.Description;
            e.Description = desc;

            if (uad != null) e.Source = "UAD-ng community list (" + uad.List + ")" + (mineText != null ? " + Debloater notes" : "");
            else e.Source = mineText != null ? "Debloater notes" : "";
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            foreach (string line in s.Split('\n'))
            {
                string t = line.Trim();
                if (t.Length > 0) return t.Length > 160 ? t.Substring(0, 157) + "..." : t;
            }
            return "";
        }

        public static string KnownName(string pkg)
        {
            string text;
            if (Bloat.TryGetValue(pkg, out text)) return text;
            if (Caution.TryGetValue(pkg, out text)) return text;
            if (Critical.TryGetValue(pkg, out text)) return text;
            return null;
        }
    }
}
