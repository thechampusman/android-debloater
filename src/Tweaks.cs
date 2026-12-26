using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Debloater
{
    public class TweakChoice
    {
        public string Label;
        public string Value;

        public TweakChoice(string label, string value)
        {
            Label = label;
            Value = value;
        }
    }

    public class TweakContext
    {
        public int Sdk;
        public Func<string, string> LabelOf = p => p; // package -> app name
    }

    /// <summary>One phone setting the Tweaks window can change. Read/Write/Prepare block; call them from a background thread.</summary>
    public abstract class Tweak
    {
        /// <summary>A setting that isn't set at all (the phone uses its built-in default).</summary>
        public const string Unset = "<unset>";

        public string Id;
        public string Section;
        public string Title;
        public string Description;
        public string ConfirmText;   // asked before switching away from the default (null = just do it)
        public string AfterText;     // shown after a successful change (null = nothing)
        public string CustomLabel;   // non-null: the list offers this item, which asks for a value
        public string CustomPrompt;
        public bool CheckInternet;   // after a change, check the phone can still look up websites
        public bool NeedsSecureSettings = true; // realme/ColorOS blocks these until "Disable permission monitoring" is on
        public bool Supported = true;
        public string UnsupportedReason = "";
        public List<TweakChoice> Choices = new List<TweakChoice>();

        /// <summary>Reads what's needed to build the choices (screen density, refresh rates, candidate apps).</summary>
        public virtual void Prepare(string serial, TweakContext ctx)
        {
        }

        public abstract string Read(string serial);
        public abstract ActionResult Write(string serial, string value);

        public virtual bool Matches(string current, string choiceValue)
        {
            return current == choiceValue;
        }

        /// <summary>Turns what the user typed for "Custom..." into a value, or null if it isn't valid.</summary>
        public virtual string ParseCustom(string text)
        {
            return null;
        }

        public virtual bool IsDefault(string value)
        {
            return Matches(value, Unset);
        }

        public TweakChoice ChoiceFor(string current)
        {
            if (current == null) return null;
            foreach (TweakChoice c in Choices)
                if (Matches(current, c.Value)) return c;
            return null;
        }

        public string Describe(string value)
        {
            if (value == null) return "unknown";
            TweakChoice c = ChoiceFor(value);
            if (c != null) return c.Label;
            if (value == Unset) return "phone default";
            return value.Replace(Unset, "default").Replace("|", ", ");
        }

        protected static bool LooksFailed(AdbResult r)
        {
            string lower = r.Combined.ToLowerInvariant();
            return lower.Contains("exception") || lower.Contains("error") || lower.Contains("denial") || lower.Contains("not allowed");
        }

        protected static string FirstLine(string s)
        {
            foreach (string l in (s ?? "").Split('\n'))
            {
                string t = l.Trim();
                if (t.Length > 0) return t.Length > 300 ? t.Substring(0, 300) : t;
            }
            return "";
        }

        protected static bool NumbersEqual(string a, string b)
        {
            double x, y;
            if (double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out y))
                return Math.Abs(x - y) < 0.001;
            return a == b;
        }
    }

    /// <summary>
    /// One or more keys of Android's settings database ("settings get/put/delete global|secure|system key").
    /// Values are joined with "|" in key order; in a choice "*" means "leave this key alone". A single
    /// value is used for every key.
    /// </summary>
    public class SettingTweak : Tweak
    {
        public string Namespace = "global";
        public string[] Keys;
        public Dictionary<string, string> DefaultWhenUnset = new Dictionary<string, string>(); // how an unset key behaves

        static readonly Regex SafeValue = new Regex(@"^[A-Za-z0-9._:\-]+$");

        public override string Read(string serial)
        {
            string cmd = string.Join("; ", Keys.Select(k => "settings get " + Namespace + " " + k).ToArray());
            AdbResult r = Adb.Shell(serial, "\"" + cmd + "\"", 20000);
            if (r.ExitCode != 0 && r.Output.Trim().Length == 0) throw new InvalidOperationException(FirstLine(r.Combined));
            string[] lines = r.Output.Replace("\r", "").Split('\n');
            var values = new List<string>();
            for (int i = 0; i < Keys.Length; i++)
            {
                string v = i < lines.Length ? lines[i].Trim() : "";
                values.Add(v.Length == 0 || v == "null" ? Unset : v);
            }
            return string.Join("|", values.ToArray());
        }

        string[] Expand(string value)
        {
            string[] parts = (value ?? "").Split('|');
            if (parts.Length == Keys.Length) return parts;
            return Keys.Select(k => parts[0]).ToArray();
        }

        public override ActionResult Write(string serial, string value)
        {
            string[] parts = Expand(value);
            var cmds = new List<string>();
            for (int i = 0; i < Keys.Length; i++)
            {
                if (parts[i] == "*") continue;
                if (parts[i] == Unset) cmds.Add("settings delete " + Namespace + " " + Keys[i]);
                else if (SafeValue.IsMatch(parts[i])) cmds.Add("settings put " + Namespace + " " + Keys[i] + " " + parts[i]);
                else return ActionResult.Fail("Invalid value: " + parts[i]);
            }
            if (cmds.Count == 0) return new ActionResult { Ok = true, Message = "done" };
            string cmd = string.Join("; ", cmds.ToArray());
            AdbResult r = Adb.Shell(serial, "\"" + cmd + "\"", 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            if (LooksFailed(r)) return ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined)));
            return new ActionResult { Ok = true, Message = "done" };
        }

        string Norm(int i, string v)
        {
            string d;
            if (v == Unset && DefaultWhenUnset.TryGetValue(Keys[i], out d)) return d;
            return v;
        }

        public override bool Matches(string current, string choiceValue)
        {
            if (current == null || choiceValue == null) return false;
            string[] cur = Expand(current), want = Expand(choiceValue);
            for (int i = 0; i < Keys.Length; i++)
            {
                if (want[i] == "*") continue;
                if (!NumbersEqual(Norm(i, cur[i]), Norm(i, want[i]))) return false;
            }
            return true;
        }
    }

    /// <summary>Private DNS: Android's own system-wide DNS-over-TLS setting.</summary>
    public class DnsTweak : SettingTweak
    {
        static readonly Regex Hostname = new Regex(@"^(?=.{4,253}$)([a-z0-9]([a-z0-9\-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$");

        public override string ParseCustom(string text)
        {
            string host = (text ?? "").Trim().ToLowerInvariant();
            if (host.StartsWith("tls://")) host = host.Substring(6);
            host = host.TrimEnd('/');
            return Hostname.IsMatch(host) ? "hostname|" + host : null;
        }

        public override bool IsDefault(string value)
        {
            return Matches(value, "opportunistic|*") || Matches(value, "off|*");
        }
    }

    /// <summary>Screen density through "wm density" (the same thing as the phone's Display size setting, with more steps).</summary>
    public class DensityTweak : Tweak
    {
        int physical;

        static int ParseDensity(string text, string label)
        {
            Match m = Regex.Match(text ?? "", label + @" density:\s*(\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        public override void Prepare(string serial, TweakContext ctx)
        {
            AdbResult r = Adb.Shell(serial, "wm density", 20000);
            physical = ParseDensity(r.Output, "Physical");
            Choices.Clear();
            if (physical <= 0)
            {
                Supported = false;
                UnsupportedReason = "The phone didn't report its screen density.";
                return;
            }
            Choices.Add(new TweakChoice("Bigger text and icons", ((int)Math.Round(physical * 1.1)).ToString()));
            Choices.Add(new TweakChoice("Default (" + physical + " dpi)", Unset));
            Choices.Add(new TweakChoice("Smaller (fits more)", ((int)Math.Round(physical * 0.9)).ToString()));
            Choices.Add(new TweakChoice("Smallest (fits the most)", ((int)Math.Round(physical * 0.8)).ToString()));
        }

        public override string Read(string serial)
        {
            AdbResult r = Adb.Shell(serial, "wm density", 20000);
            if (ParseDensity(r.Output, "Physical") == 0) throw new InvalidOperationException(FirstLine(r.Combined));
            int over = ParseDensity(r.Output, "Override");
            return over > 0 ? over.ToString() : Unset;
        }

        public override ActionResult Write(string serial, string value)
        {
            string cmd;
            int n;
            if (value == Unset) cmd = "wm density reset";
            else if (int.TryParse(value, out n) && n >= 100 && n <= 1000) cmd = "wm density " + n;
            else return ActionResult.Fail("Invalid density: " + value);
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            if (LooksFailed(r)) return ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined)));
            return new ActionResult { Ok = true, Message = "done" };
        }

        public override bool Matches(string current, string choiceValue)
        {
            if (current == null || choiceValue == null) return false;
            string a = current == physical.ToString() ? Unset : current;
            string b = choiceValue == physical.ToString() ? Unset : choiceValue;
            return a == b;
        }
    }

    /// <summary>
    /// Screen refresh rate through Android's peak_refresh_rate / min_refresh_rate system settings.
    /// realme's own "Standard" mode sets the peak to 60, so both are set.
    /// </summary>
    public class RefreshTweak : SettingTweak
    {
        public override void Prepare(string serial, TweakContext ctx)
        {
            AdbResult r = Adb.Shell(serial, "dumpsys display", 30000);
            double max = 0;
            foreach (Match m in Regex.Matches(r.Output, @"(?:fps|refreshRate)=(\d+(?:\.\d+)?)"))
            {
                double v;
                if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > max && v < 1000) max = v;
            }
            Choices.Clear();
            if (max <= 61)
            {
                Supported = false;
                UnsupportedReason = "This phone's screen only runs at " + (max > 0 ? Math.Round(max) + " Hz" : "one refresh rate") + ".";
                return;
            }
            string hz = Math.Round(max).ToString(CultureInfo.InvariantCulture);
            string top = max.ToString("0.0", CultureInfo.InvariantCulture);
            Choices.Add(new TweakChoice("60 Hz (saves battery)", "60.0|" + Unset));
            Choices.Add(new TweakChoice("Up to " + hz + " Hz (lowers it when nothing moves)", top + "|" + Unset));
            Choices.Add(new TweakChoice("Always " + hz + " Hz (smoothest, more battery)", top + "|" + top));
        }
    }

    /// <summary>The default app for a role (phone, SMS, browser, home screen), through "cmd role".</summary>
    public class RoleTweak : Tweak
    {
        public string Role;
        public string[] RoleDef;   // an entry of Phone.Roles

        public RoleTweak()
        {
            NeedsSecureSettings = false;
        }

        public override void Prepare(string serial, TweakContext ctx)
        {
            Choices.Clear();
            if (ctx.Sdk > 0 && ctx.Sdk < 29)
            {
                Supported = false;
                UnsupportedReason = "Needs Android 10 or newer.";
                return;
            }
            List<string> pkgs = Phone.RoleCandidates(serial, RoleDef);
            var labels = pkgs.Select(p => ctx.LabelOf(p) ?? p).ToList();
            for (int i = 0; i < pkgs.Count; i++)
            {
                string label = labels[i];
                if (labels.Count(l => l == label) > 1) label += "  (" + pkgs[i] + ")";
                Choices.Add(new TweakChoice(label, pkgs[i]));
            }
            Choices = Choices.OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public override string Read(string serial)
        {
            return Phone.RoleHolder(serial, Role) ?? Unset;
        }

        public override ActionResult Write(string serial, string value)
        {
            if (value == Unset) return Phone.ClearRoleHolders(serial, Role);
            return Phone.SetRoleHolder(serial, Role, value);
        }

        public override bool IsDefault(string value)
        {
            return false;
        }
    }

    public static class Tweaks
    {
        public const string BatteryPrefix = "battery:";
        public const string GrantPrefix = "grant:";

        public static List<Tweak> Create()
        {
            var list = new List<Tweak>();

            var anim = new SettingTweak
            {
                Id = "animation", Section = "Speed and display", Title = "Animation speed",
                Description = "How fast windows and menus open and close. Faster makes the phone feel quicker.",
                Keys = new[] { "window_animation_scale", "transition_animation_scale", "animator_duration_scale" }
            };
            foreach (string k in anim.Keys) anim.DefaultWhenUnset[k] = "1.0";
            anim.Choices.Add(new TweakChoice("Off (instant)", "0"));
            anim.Choices.Add(new TweakChoice("Fast (0.5×)", "0.5"));
            anim.Choices.Add(new TweakChoice("Normal (1×, phone default)", "1.0"));
            anim.Choices.Add(new TweakChoice("Slow (1.5×)", "1.5"));
            list.Add(anim);

            list.Add(new DensityTweak
            {
                Id = "density", Section = "Speed and display", Title = "Screen size",
                Description = "How big everything on the screen looks. Smaller fits more on the screen.",
                ConfirmText = "Changing the screen size rearranges the home screen, and open apps restart to fit the new size.\n\nChange it?"
            });

            var refresh = new RefreshTweak
            {
                Id = "refresh", Section = "Speed and display", Title = "Refresh rate",
                Description = "How smooth scrolling and animations look. Higher uses more battery.",
                Namespace = "system", Keys = new[] { "peak_refresh_rate", "min_refresh_rate" }
            };
            list.Add(refresh);

            var dns = new DnsTweak
            {
                Id = "private-dns", Section = "Internet", Title = "Private DNS (ad blocking)",
                Description = "Look up websites through another DNS server, for every app, on Wi-Fi and mobile data. " +
                              "AdGuard blocks most ads and trackers, even inside apps.",
                Keys = new[] { "private_dns_mode", "private_dns_specifier" },
                CustomLabel = "Custom server...",
                CustomPrompt = "Private DNS server hostname, for example dns.nextdns.io or abc123.dns.nextdns.io:",
                CheckInternet = true
            };
            dns.DefaultWhenUnset["private_dns_mode"] = "opportunistic";
            dns.Choices.Add(new TweakChoice("Automatic (phone default)", "opportunistic|*"));
            dns.Choices.Add(new TweakChoice("Off", "off|*"));
            dns.Choices.Add(new TweakChoice("AdGuard — blocks ads and trackers", "hostname|dns.adguard-dns.com"));
            dns.Choices.Add(new TweakChoice("AdGuard Family — also blocks adult sites", "hostname|family.adguard-dns.com"));
            dns.Choices.Add(new TweakChoice("Cloudflare — fast, no blocking", "hostname|one.one.one.one"));
            dns.Choices.Add(new TweakChoice("Quad9 — blocks dangerous sites", "hostname|dns.quad9.net"));
            list.Add(dns);

            foreach (string[] role in Phone.Roles)
            {
                string what = role[1];
                var t = new RoleTweak
                {
                    Id = "role:" + role[0], Section = "Default apps", Role = role[0], RoleDef = role,
                    Title = char.ToUpperInvariant(what[0]) + what.Substring(1),
                    Description = role[0].EndsWith("DIALER") ? "Which app makes and answers calls."
                        : role[0].EndsWith("SMS") ? "Which app sends and receives text messages."
                        : role[0].EndsWith("BROWSER") ? "Which app opens web links."
                        : "Which app is your home screen."
                };
                if (role[0].EndsWith("DIALER"))
                    t.AfterText = "Make a test call, and ask someone to call you, before you disable or uninstall the old phone app. " +
                                  "If the new one can't show incoming calls, the old one is what shows them.";
                if (role[0].EndsWith("HOME"))
                    t.ConfirmText = "If the new home screen doesn't work well, come back here to switch back.\n\nChange the home screen?";
                list.Add(t);
            }

            var phantom = new SettingTweak
            {
                Id = "phantom-procs", Section = "Advanced", Title = "Child process limit",
                Description = "Android 12 and newer stop apps that start many background processes (Termux, Linux environments) " +
                              "with \"signal 9\". Turn the limit off if that happens to you.",
                Keys = new[] { "settings_enable_monitor_phantom_procs" },
                AfterText = "Restart the affected app (or the phone) if it still gets stopped."
            };
            phantom.DefaultWhenUnset["settings_enable_monitor_phantom_procs"] = "true";
            phantom.Choices.Add(new TweakChoice("On (Android default)", Tweak.Unset));
            phantom.Choices.Add(new TweakChoice("Off (don't stop child processes)", "false"));
            list.Add(phantom);

            return list;
        }

        /// <summary>Applies an availability rule that depends on the Android version.</summary>
        public static void ApplySdk(List<Tweak> tweaks, int sdk)
        {
            foreach (Tweak t in tweaks)
            {
                if (t.Id == "phantom-procs" && sdk > 0 && sdk < 32)
                {
                    t.Supported = false;
                    t.UnsupportedReason = "Only Android 12L and newer have this limit as a setting.";
                }
                if (t.Id == "private-dns" && sdk > 0 && sdk < 28)
                {
                    t.Supported = false;
                    t.UnsupportedReason = "Needs Android 9 or newer.";
                }
            }
        }

        /// <summary>Puts one remembered setting back. Tweak ids come from the list; battery and permission records are handled here.</summary>
        public static ActionResult Restore(string serial, TweakRecord rec, List<Tweak> tweaks)
        {
            if (rec.Id.StartsWith(BatteryPrefix))
                return Phone.SetBatteryExemption(serial, rec.Id.Substring(BatteryPrefix.Length), rec.Original == "1");
            if (rec.Id.StartsWith(GrantPrefix))
            {
                string[] f = rec.Id.Substring(GrantPrefix.Length).Split(':');
                if (f.Length != 2) return ActionResult.Fail("bad record");
                return Phone.SetPermission(serial, f[0], f[1], rec.Original == "1");
            }
            if (rec.Id.StartsWith(AppControls.OpPrefix))
            {
                string[] f = rec.Id.Substring(AppControls.OpPrefix.Length).Split(':');
                if (f.Length != 2) return ActionResult.Fail("bad record");
                return AppControls.SetOp(serial, f[0], f[1], rec.Original.Length > 0 ? rec.Original : AppControls.DefaultMode);
            }
            if (rec.Id.StartsWith(AppControls.NetPrefix))
                return AppControls.SetNetworking(serial, rec.Id.Substring(AppControls.NetPrefix.Length), rec.Original != "0");
            ActionResult sw = SystemSwitches.Restore(serial, rec);
            if (sw != null) return sw;
            Tweak t = tweaks.FirstOrDefault(x => x.Id == rec.Id);
            if (t == null) return ActionResult.Fail("unknown setting " + rec.Id);
            return t.Write(serial, rec.Original);
        }

        /// <summary>
        /// True when the phone refuses setting changes over ADB (realme/OPPO/OnePlus until "Disable permission
        /// monitoring" is on). Deletes a setting that doesn't exist, so nothing changes either way.
        /// </summary>
        public static bool SettingsBlocked(string serial)
        {
            AdbResult r = Adb.Shell(serial, "settings delete global debloater_write_check", 20000);
            string lower = r.Combined.ToLowerInvariant();
            return lower.Contains("permission denial") || lower.Contains("securityexception");
        }

        /// <summary>Can the phone look up a website name? null = couldn't tell (no ping on the phone).</summary>
        public static bool? CanResolve(string serial)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                System.Threading.Thread.Sleep(attempt == 0 ? 3000 : 2500); // Private DNS checks the new server first
                AdbResult r = Adb.Shell(serial, "ping -c 1 -W 3 www.google.com", 20000);
                string lower = r.Combined.ToLowerInvariant();
                if (lower.Contains("unknown host") || lower.Contains("bad address") || lower.Contains("name or service not known")) continue;
                if (lower.Contains("ping") && (lower.Contains("bytes from") || lower.Contains("packet") || lower.Contains("ping www.google.com"))) return true;
                return null;
            }
            return false;
        }
    }
}
