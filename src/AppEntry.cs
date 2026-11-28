using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Removal rating. Same scale as the UAD-ng list.</summary>
    public enum Safety
    {
        Unknown = 0,
        Recommended = 1,
        Advanced = 2,
        Expert = 3,
        Unsafe = 4
    }

    public class AppEntry
    {
        public const int FLAG_SYSTEM = 0x1;
        public const int FLAG_UPDATED_SYSTEM_APP = 0x80;

        public string Package;
        public string Label;
        public int Flags;
        public bool IsSystem;
        public bool Enabled = true;
        public bool Installed = true;
        public bool BgRestricted;
        public bool Checked;

        public int Launchable = -1;     // 1 = has a home-screen icon, 0 = no, -1 = unknown
        public string VersionName = "";
        public long VersionCode;
        public long FirstInstall;
        public long LastUpdate;
        public long LastUsed = -1;      // ms since epoch, 0 = never, -1 = unknown
        public long ApkBytes = -1;
        public long AppBytes = -1;
        public long DataBytes = -1;
        public long CacheBytes = -1;

        public Safety Safety;
        public string Note = "";        // one line for the list
        public string Description = ""; // full text for the details panel
        public string Source = "";

        public bool UninstallBlocked;   // the phone refuses to uninstall it (ColorOS protected list); Disable works
        public string Installer;        // e.g. "com.android.vending"; null = unknown

        public const string BlockedNote = "Can't be uninstalled on this phone — use Disable.";
        public const string PlayStoreInstaller = "com.android.vending";

        public bool FromPlayStore
        {
            get { return Installer == PlayStoreInstaller; }
        }

        /// <summary>One line for the list's Description column.</summary>
        public string ListNote
        {
            get
            {
                if (UninstallBlocked && Installed) return BlockedNote + (string.IsNullOrEmpty(Note) ? "" : "  " + Note);
                return Note ?? "";
            }
        }

        public string IconB64;          // original PNG, kept for the icon cache
        public Image BigIcon;
        public int IconIndex;
        public ListViewItem Item;

        public bool IsUpdatedSystem
        {
            get { return (Flags & FLAG_UPDATED_SYSTEM_APP) != 0; }
        }

        public string TypeText
        {
            get
            {
                if (!IsSystem) return "User";
                return IsUpdatedSystem ? "System (updated)" : "System";
            }
        }

        public string StatusText
        {
            get
            {
                if (!Installed) return "Removed";
                if (!Enabled) return "Disabled";
                return BgRestricted ? "Restricted" : "Enabled";
            }
        }

        public string SafetyText
        {
            get { return SafetyName(Safety); }
        }

        public static string SafetyName(Safety s)
        {
            switch (s)
            {
                case Safety.Recommended: return "Safe to remove";
                case Safety.Advanced: return "Advanced";
                case Safety.Expert: return "Expert only";
                case Safety.Unsafe: return "Keep (unsafe)";
                default: return "";
            }
        }
    }

    /// <summary>One unit of work on the phone.</summary>
    public class Job
    {
        public AppEntry App;
        public string Package;
        public string Label;
        public AppAction Action;
        public string BackupDir;
        public List<string> Files;
        public List<string> RemoteFiles;   // copies already on the phone (smart install), installed from there
        public List<string> InstallFlags;  // e.g. --bypass-low-target-sdk-block
        public object Tag;                 // the InstallPlan of a smart install
    }

    public class UndoItem
    {
        public string Package;
        public string Label;
        public string Changes;
        public string Now;
        public string UndoText;
        public bool Possible = true;
        public List<Job> Jobs = new List<Job>();
    }
}
