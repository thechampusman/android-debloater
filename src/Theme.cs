using System;
using System.Drawing;
using System.Windows.Forms;

namespace Debloater
{
    static class Theme
    {
        public static float Scale = 1f;

        public static readonly Color HeaderBack = Color.FromArgb(22, 27, 40);
        public static readonly Color HeaderSub = Color.FromArgb(165, 177, 200);
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color Danger = Color.FromArgb(220, 38, 38);
        public static readonly Color Warn = Color.FromArgb(194, 98, 4);
        public static readonly Color Amber = Color.FromArgb(161, 98, 7);
        public static readonly Color Good = Color.FromArgb(21, 128, 61);
        public static readonly Color Purple = Color.FromArgb(109, 40, 217);
        public static readonly Color Muted = Color.FromArgb(107, 114, 128);
        public static readonly Color Surface = Color.FromArgb(243, 245, 248);
        public static readonly Color Border = Color.FromArgb(206, 211, 219);
        public static readonly Color Ink = Color.FromArgb(17, 24, 39);

        public static int S(int px)
        {
            return (int)Math.Round(px * Scale);
        }

        static Icon appIcon;
        static bool appIconLoaded;

        /// <summary>Debloater's own icon for every window (dialogs otherwise show the generic Windows one).</summary>
        public static void ApplyIcon(Form f)
        {
            if (!appIconLoaded)
            {
                appIconLoaded = true;
                try { appIcon = Icon.ExtractAssociatedIcon(typeof(Theme).Assembly.Location); }
                catch (Exception) { }
            }
            if (appIcon != null) f.Icon = appIcon;
        }

        public static Button MakeButton(string text, Color back, Color fore, bool outline)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat,
                BackColor = back,
                ForeColor = fore,
                Font = new Font("Segoe UI Semibold", 9.75f),
                Padding = new Padding(S(10), S(3), S(10), S(3)),
                Margin = new Padding(S(4)),
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderSize = outline ? 1 : 0;
            b.FlatAppearance.BorderColor = Border;
            b.FlatAppearance.MouseOverBackColor = outline ? Color.FromArgb(235, 239, 245) : Blend(back, Color.White, 0.15f);
            b.FlatAppearance.MouseDownBackColor = outline ? Color.FromArgb(222, 228, 237) : Blend(back, Color.Black, 0.12f);
            Color normal = back;
            b.EnabledChanged += delegate { b.BackColor = b.Enabled || outline ? normal : Blend(normal, Surface, 0.6f); };
            return b;
        }

        public static Color Blend(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Color SafetyColor(Safety s)
        {
            switch (s)
            {
                case Safety.Recommended: return Good;
                case Safety.Advanced: return Amber;
                case Safety.Expert: return Warn;
                case Safety.Unsafe: return Danger;
                default: return Muted;
            }
        }

        public static string FormatBytes(long b)
        {
            if (b < 0) return "—";
            if (b < 1024) return b + " B";
            double v = b;
            string[] units = { "KB", "MB", "GB", "TB" };
            int i = -1;
            do
            {
                v /= 1024;
                i++;
            } while (v >= 1024 && i < units.Length - 1);
            return v.ToString(v >= 100 ? "0" : "0.0") + " " + units[i];
        }

        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static DateTime FromEpochMs(long ms)
        {
            return Epoch.AddMilliseconds(ms).ToLocalTime();
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds;
        }

        public static string FormatDate(long ms)
        {
            return ms <= 0 ? "—" : FromEpochMs(ms).ToString("d MMM yyyy");
        }

        public static string FormatAgo(long ms)
        {
            TimeSpan t = DateTime.Now - FromEpochMs(ms);
            if (t.TotalMinutes < 2) return "just now";
            if (t.TotalHours < 1) return (int)t.TotalMinutes + " minutes ago";
            if (t.TotalDays < 1) return (int)t.TotalHours + " hours ago";
            if (t.TotalDays < 2) return "yesterday";
            if (t.TotalDays < 60) return (int)t.TotalDays + " days ago";
            return FromEpochMs(ms).ToString("d MMM yyyy");
        }
    }
}
