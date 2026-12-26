using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Debloater
{
    /// <summary>One entry of Android's settings tables (global, secure, system).</summary>
    public class SettingEntry
    {
        public string Table;
        public string Key;
        public string Value;
    }

    /// <summary>One feature flag ("device_config"): namespace/name=value.</summary>
    public class FlagEntry
    {
        public string Namespace;
        public string Name;
        public string Value;

        public string Id
        {
            get { return Namespace + "/" + Name; }
        }
    }

    /// <summary>One runtime resource overlay ("cmd overlay list").</summary>
    public class OverlayEntry
    {
        public string Target;
        public string Package;
        public bool Enabled;
        public bool Mutable = true;   // "---" in the list = can't be changed (fixed by the system)
        public bool Fabricated;
    }

    /// <summary>
    /// Phone-wide hidden switches through commands the ADB shell is allowed to run: the settings tables,
    /// feature flags and overlays. Every change is remembered so "Undo all tweaks" can put it back.
    /// All methods block; call them from a background thread.
    /// </summary>
    public static class SystemSwitches
    {
        public const string SettingPrefix = "set:";     // set:table:key -> value before (Tweak.Unset = wasn't set)
        public const string FlagPrefix = "flag:";       // flag:namespace/name -> value before (Tweak.Unset = wasn't set)
        public const string OverlayPrefix = "overlay:"; // overlay:package -> "1"/"0" before
        public const string SyncId = "flag-sync";       // feature-flag sync mode before Debloater changed it

        public static readonly string[] Tables = { "global", "secure", "system" };

        static readonly Regex SafeKey = new Regex(@"^[A-Za-z0-9_.:\-]{1,200}$");
        static readonly Regex SafeNs = new Regex(@"^[A-Za-z0-9_.\-]{1,120}$");
        static readonly Regex SafePkg = new Regex(@"^[A-Za-z0-9_.\-]{1,200}$");

        // ---------------------------------------------------------------- shell quoting

        /// <summary>Quotes a value for the phone's shell (single quotes; works through "adb shell").</summary>
        public static string ShellQuote(string value)
        {
            return "'" + (value ?? "").Replace("'", "'\\''") + "'";
        }

        static AdbResult RunShell(string serial, string cmd, int timeoutMs)
        {
            // adb shell joins its arguments with spaces and runs them with sh -c, so pass the command as one argument.
            return Adb.Shell(serial, WindowsArg(cmd), timeoutMs);
        }

        /// <summary>Quotes one argument for the Windows command line so adb.exe receives it unchanged.</summary>
        static string WindowsArg(string arg)
        {
            const char Slash = '\\';
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == Slash)
                {
                    slashes++;
                    continue;
                }
                if (c == '"')
                {
                    sb.Append(Slash, slashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append(Slash, slashes);
                    sb.Append(c);
                }
                slashes = 0;
            }
            sb.Append(Slash, slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        static bool Failed(AdbResult r)
        {
            string lower = r.Combined.ToLowerInvariant();
            return r.ExitCode != 0 || lower.Contains("exception") || lower.Contains("permission denial") || lower.Contains("error:");
        }

        // ---------------------------------------------------------------- settings tables

        public static List<SettingEntry> ListSettings(string serial)
        {
            var list = new List<SettingEntry>();
            foreach (string table in Tables)
            {
                AdbResult r = Adb.Shell(serial, "settings list " + table, 60000);
                foreach (string raw in r.Output.Replace("\r", "").Split('\n'))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string value = raw.Substring(eq + 1);
                    list.Add(new SettingEntry { Table = table, Key = raw.Substring(0, eq), Value = value == "null" ? Tweak.Unset : value });
                }
            }
            return list;
        }

        /// <summary>The setting's value, or Tweak.Unset if it isn't set.</summary>
        public static string GetSetting(string serial, string table, string key)
        {
            if (!Tables.Contains(table) || !SafeKey.IsMatch(key ?? "")) throw new ArgumentException("bad setting");
            AdbResult r = Adb.Shell(serial, "settings get " + table + " " + key, 20000);
            if (r.ExitCode != 0 && r.Output.Trim().Length == 0) throw new InvalidOperationException(FirstLine(r.Combined));
            string v = r.Output.Replace("\r", "").TrimEnd('\n');
            return v.Length == 0 || v == "null" ? Tweak.Unset : v;
        }

        public static ActionResult PutSetting(string serial, string table, string key, string value)
        {
            if (!Tables.Contains(table) || !SafeKey.IsMatch(key ?? "")) return ActionResult.Fail("Invalid setting name");
            if (value != null && (value.Contains("\n") || value.Contains("\r"))) return ActionResult.Fail("The value can't have line breaks");
            string cmd = value == null || value == Tweak.Unset
                ? "settings delete " + table + " " + key
                : "settings put " + table + " " + key + " " + ShellQuote(value);
            AdbResult r = RunShell(serial, cmd, 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            return Failed(r) ? ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined))) : new ActionResult { Ok = true, Message = "done" };
        }

        // ---------------------------------------------------------------- feature flags

        public static List<FlagEntry> ListFlags(string serial)
        {
            var list = new List<FlagEntry>();
            AdbResult r = Adb.Shell(serial, "device_config list", 90000);
            foreach (string raw in r.Output.Replace("\r", "").Split('\n'))
            {
                int slash = raw.IndexOf('/');
                int eq = raw.IndexOf('=');
                if (slash <= 0 || eq <= slash) continue;
                list.Add(new FlagEntry { Namespace = raw.Substring(0, slash), Name = raw.Substring(slash + 1, eq - slash - 1), Value = raw.Substring(eq + 1) });
            }
            return list;
        }

        public static string GetFlag(string serial, string ns, string name)
        {
            if (!SafeNs.IsMatch(ns ?? "") || !SafeKey.IsMatch(name ?? "")) throw new ArgumentException("bad flag");
            AdbResult r = Adb.Shell(serial, "device_config get " + ns + " " + name, 20000);
            string v = r.Output.Replace("\r", "").TrimEnd('\n');
            return v.Length == 0 || v == "null" ? Tweak.Unset : v;
        }

        public static ActionResult PutFlag(string serial, string ns, string name, string value)
        {
            if (!SafeNs.IsMatch(ns ?? "") || !SafeKey.IsMatch(name ?? "")) return ActionResult.Fail("Invalid flag name");
            if (value != null && (value.Contains("\n") || value.Contains("\r"))) return ActionResult.Fail("The value can't have line breaks");
            string cmd = value == null || value == Tweak.Unset
                ? "device_config delete " + ns + " " + name
                : "device_config put " + ns + " " + name + " " + ShellQuote(value);
            AdbResult r = RunShell(serial, cmd, 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + FirstLine(r.Combined.Replace("Exception occurred while executing", "")));
            if (r.Combined.Contains("must add flag to the allowlist"))
                return ActionResult.Fail("This Android version only lets ADB change the feature flags Google has allowed, and this one isn't one of them.");
            return Failed(r) ? ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined))) : new ActionResult { Ok = true, Message = "done" };
        }

        /// <summary>
        /// Google can push its own flag values and overwrite changes. "persistent" stops that until it's set back to "none".
        /// Returns the current mode ("none", "persistent", "until_reboot"), or null if the phone can't tell.
        /// </summary>
        public static string GetFlagSync(string serial)
        {
            AdbResult r = Adb.Shell(serial, "device_config get_sync_disabled_for_tests", 20000);
            string v = r.Output.Trim().ToLowerInvariant();
            if (v == "none" || v == "persistent" || v == "until_reboot") return v;
            return null;
        }

        public static ActionResult SetFlagSync(string serial, string mode)
        {
            if (mode != "none" && mode != "persistent" && mode != "until_reboot") return ActionResult.Fail("Invalid sync mode");
            string cmd = "device_config set_sync_disabled_for_tests " + mode;
            AdbResult r = Adb.Shell(serial, cmd, 20000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            return Failed(r) ? ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined))) : new ActionResult { Ok = true, Message = "done" };
        }

        // ---------------------------------------------------------------- overlays

        static readonly Regex OverlayLine = new Regex(@"^\s*\[(.)\]\s+(\S+)", RegexOptions.Compiled);

        /// <summary>
        /// "cmd overlay list": a target package line, then its overlays as "[x] pkg" (on), "[ ] pkg" (off) or
        /// "--- pkg" (can't be changed).
        /// </summary>
        public static List<OverlayEntry> ListOverlays(string serial)
        {
            var list = new List<OverlayEntry>();
            AdbResult r = Adb.Shell(serial, "cmd overlay list", 60000);
            if (Failed(r) && r.Output.Trim().Length == 0) throw new InvalidOperationException(FirstLine(r.Combined));
            string target = null;
            foreach (string raw in r.Output.Replace("\r", "").Split('\n'))
            {
                if (raw.Trim().Length == 0) continue;
                if (!raw.StartsWith(" ") && !raw.StartsWith("[") && !raw.StartsWith("---"))
                {
                    target = raw.Trim();
                    continue;
                }
                string t = raw.Trim();
                if (t.StartsWith("---"))
                {
                    list.Add(new OverlayEntry { Target = target, Package = t.Substring(3).Trim(), Mutable = false, Enabled = true });
                    continue;
                }
                Match m = OverlayLine.Match(t);
                if (!m.Success) continue;
                string pkg = m.Groups[2].Value;
                list.Add(new OverlayEntry
                {
                    Target = target, Package = pkg, Enabled = m.Groups[1].Value == "x",
                    Fabricated = pkg.Contains(":")
                });
            }
            return list;
        }

        public static ActionResult SetOverlay(string serial, string pkg, bool enabled)
        {
            if (!SafePkg.IsMatch(pkg ?? "") && !(pkg ?? "").Contains(":")) return ActionResult.Fail("Invalid overlay name");
            if ((pkg ?? "").IndexOfAny(new[] { ' ', ';', '&', '|', '\'', '"', '`', '$' }) >= 0) return ActionResult.Fail("Invalid overlay name");
            string cmd = "cmd overlay " + (enabled ? "enable " : "disable ") + "--user 0 " + pkg;
            AdbResult r = Adb.Shell(serial, cmd, 30000);
            AppLog.Write("  adb shell " + cmd + "  ->  exit " + r.ExitCode + ": " + r.Combined);
            return Failed(r) ? ActionResult.Fail(Phone.Explain(r.Combined, FirstLine(r.Combined))) : new ActionResult { Ok = true, Message = "done" };
        }

        // ---------------------------------------------------------------- undo

        /// <summary>Puts back one remembered change of this file's kinds; null if the record isn't one of them.</summary>
        public static ActionResult Restore(string serial, TweakRecord rec)
        {
            if (rec.Id.StartsWith(SettingPrefix))
            {
                string rest = rec.Id.Substring(SettingPrefix.Length);
                int colon = rest.IndexOf(':');
                if (colon <= 0) return ActionResult.Fail("bad record");
                return PutSetting(serial, rest.Substring(0, colon), rest.Substring(colon + 1), rec.Original);
            }
            if (rec.Id.StartsWith(FlagPrefix))
            {
                string rest = rec.Id.Substring(FlagPrefix.Length);
                int slash = rest.IndexOf('/');
                if (slash <= 0) return ActionResult.Fail("bad record");
                return PutFlag(serial, rest.Substring(0, slash), rest.Substring(slash + 1), rec.Original);
            }
            if (rec.Id.StartsWith(OverlayPrefix))
                return SetOverlay(serial, rec.Id.Substring(OverlayPrefix.Length), rec.Original == "1");
            if (rec.Id == SyncId)
                return SetFlagSync(serial, string.IsNullOrEmpty(rec.Original) ? "none" : rec.Original);
            return null;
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
