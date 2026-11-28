using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>
    /// Main window: after apps are removed, watch the phone's crash log for things that break because of it.
    /// </summary>
    public partial class MainForm
    {
        const int HealthDelayMs = 60000;
        int healthGen;
        DateTime? healthPendingSince; // earliest change not checked yet

        /// <summary>Checks the phone a minute after a batch of changes (later batches restart the wait).</summary>
        async void ScheduleHealthCheck(string s, DateTime sinceUtc)
        {
            if (healthPendingSince == null || sinceUtc < healthPendingSince.Value) healthPendingSince = sinceUtc;
            int gen = ++healthGen;
            Log("Health check: watching the phone for a minute in case something breaks because of these changes...");
            await Task.Delay(HealthDelayMs);
            if (gen != healthGen || IsDisposed || serial != s || healthPendingSince == null) return;
            if (busy || loading)
            {
                ScheduleHealthCheck(s, healthPendingSince.Value);
                return;
            }
            DateTime since = healthPendingSince.Value;
            healthPendingSince = null;
            await RunHealthCheckAsync(s, since, false);
        }

        /// <summary>More › Check phone health: everything since the first change made in the last 24 hours.</summary>
        async void HealthCheckClicked()
        {
            if (!CanAct()) return;
            Dictionary<string, string> recent = RecentChanges(DateTime.Now.AddHours(-24));
            DateTime sinceLocal = DateTime.Now.AddHours(-24);
            DateTime first;
            if (FirstChangeTime(DateTime.Now.AddHours(-24), out first)) sinceLocal = first;
            SetStatus("Checking the phone for crashes...");
            Log("Health check: looking for crashes since " + sinceLocal.ToString("HH:mm") +
                (recent.Count > 0 ? " (" + recent.Count + " app(s) changed since then)" : "") + "...");
            await RunHealthCheckAsync(serial, sinceLocal.ToUniversalTime(), true);
        }

        async Task RunHealthCheckAsync(string s, DateTime sinceUtc, bool manual)
        {
            List<CrashReport> reports;
            try
            {
                // A little earlier than the first change: the phone's clock may differ slightly from the PC's.
                reports = await Task.Run(() => Phone.ReadCrashes(s, sinceUtc.AddSeconds(-30)));
            }
            catch (Exception ex)
            {
                Log("Health check failed: " + ex.Message);
                if (manual) MessageBox.Show(this, "Couldn't read the phone's crash log:\n\n" + ex.Message, "Phone health",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (serial != s || IsDisposed) return;

            Dictionary<string, string> changed = RecentChanges(sinceUtc.ToLocalTime().AddHours(-24));
            var serious = new List<string>();
            var minor = new List<string>();
            var suspects = new Dictionary<string, string>(); // package -> label

            foreach (CrashReport c in reports.OrderByDescending(x => x.Crashes + x.Freezes))
            {
                string basePkg = c.Process.Split(':')[0];
                // The removed app's own process dying while it was removed isn't a problem.
                if (changed.ContainsKey(basePkg) || basePkg.IndexOf("debloater", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                string text = c.Text.ToString();
                List<string> mentioned = changed.Keys.Where(p => p != basePkg && text.Contains(p)).ToList();
                string line = ProcessName(c.Process) + " " + Times(c) +
                              (c.Exception.Length > 0 ? ": " + ShortException(c.Exception) : "") +
                              (mentioned.Count > 0 ? " — mentions " + string.Join(", ", mentioned.Select(p => changed[p]).ToArray()) : "");
                if (mentioned.Count > 0 || c.Crashes >= 2 || c.Freezes >= 2)
                {
                    serious.Add(line);
                    foreach (string p in mentioned) suspects[p] = changed[p];
                }
                else
                {
                    minor.Add(line);
                }
            }

            if (serious.Count == 0 && minor.Count == 0)
            {
                Log("Health check: OK, nothing has crashed or frozen on the phone since your changes.");
                SetStatus("Phone health: no crashes since your changes");
                if (manual) MessageBox.Show(this, "Nothing has crashed or frozen on the phone since " +
                                                  sinceUtc.ToLocalTime().ToString("HH:mm") + ".", "Phone health",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            foreach (string l in serious) Log("Health check: PROBLEM: " + l);
            foreach (string l in minor) Log("Health check: " + l + " (probably unrelated)");

            if (serious.Count == 0)
            {
                SetStatus("Phone health: OK (" + minor.Count + " one-off crash(es), probably unrelated)");
                if (manual)
                    MessageBox.Show(this, "Nothing looks broken. A few things crashed once since " + sinceUtc.ToLocalTime().ToString("HH:mm") +
                                          ", which happens on every phone:\n\n" + Bullets(minor), "Phone health",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetStatus("Phone health: something keeps crashing since your changes");
            var sb = new StringBuilder();
            sb.AppendLine("Since your changes, this keeps crashing or freezing on the phone:");
            sb.AppendLine();
            sb.Append(Bullets(serious));

            // Suspects that are still on the phone (removed system apps, disabled or restricted apps) can be restored here.
            List<AppEntry> restorable = suspects.Keys
                .Select(p => { AppEntry a; return byPkg.TryGetValue(p, out a) ? a : null; })
                .Where(a => a != null && (!a.Installed || !a.Enabled || a.BgRestricted))
                .ToList();
            List<string> elsewhere = suspects.Keys.Where(p => !restorable.Any(a => a.Package == p)).Select(p => suspects[p]).ToList();

            sb.AppendLine();
            if (restorable.Count > 0)
            {
                sb.AppendLine("It mentions " + string.Join(", ", restorable.Select(a => a.Label).ToArray()) +
                              ", which you changed with Debloater. Restore " + (restorable.Count == 1 ? "it" : "them") + " now?");
                if (elsewhere.Count > 0) sb.AppendLine("(" + string.Join(", ", elsewhere.ToArray()) + ": use Undo changes.)");
                if (MessageBox.Show(this, sb.ToString(), "Phone health", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes
                    && CanAct())
                {
                    await RunJobsAsync(BuildJobs(restorable, AppAction.Restore), false);
                }
                return;
            }
            if (elsewhere.Count > 0)
                sb.AppendLine("It mentions " + string.Join(", ", elsewhere.ToArray()) + ". Use Undo changes to put " +
                              (elsewhere.Count == 1 ? "it" : "them") + " back if you notice problems.");
            else
                sb.AppendLine("It doesn't name any app you changed, so it may be unrelated. If you notice problems, " +
                              "use Undo changes to put recently changed apps back.");
            MessageBox.Show(this, sb.ToString(), "Phone health", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        /// <summary>Packages changed (removed / disabled / restricted) on this phone since a local time, with their labels.</summary>
        Dictionary<string, string> RecentChanges(DateTime sinceLocal)
        {
            var result = new Dictionary<string, string>();
            if (deviceInfo == null) return result;
            foreach (HistoryEntry h in History.Read())
            {
                DateTime t;
                if (!h.Ok || h.DeviceId != deviceInfo.DeviceId || !Adb.IsSafePackageName(h.Package)) continue;
                if (!ChangingActions.Contains(h.Action)) continue;
                if (!DateTime.TryParseExact(h.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                if (t < sinceLocal) continue;
                result[h.Package] = string.IsNullOrEmpty(h.Label) ? h.Package : h.Label;
            }
            return result;
        }

        bool FirstChangeTime(DateTime sinceLocal, out DateTime first)
        {
            first = DateTime.MaxValue;
            if (deviceInfo == null) return false;
            foreach (HistoryEntry h in History.Read())
            {
                DateTime t;
                if (!h.Ok || h.DeviceId != deviceInfo.DeviceId || !ChangingActions.Contains(h.Action)) continue;
                if (!DateTime.TryParseExact(h.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                if (t >= sinceLocal && t < first) first = t;
            }
            return first != DateTime.MaxValue;
        }

        string ProcessName(string process)
        {
            string basePkg = process.Split(':')[0];
            AppEntry a;
            if (byPkg.TryGetValue(basePkg, out a) && a.Label != basePkg) return a.Label + " (" + process + ")";
            return process;
        }

        static string Times(CrashReport c)
        {
            var parts = new List<string>();
            if (c.Crashes > 0) parts.Add("crashed " + (c.Crashes == 1 ? "once" : c.Crashes + " times"));
            if (c.Freezes > 0) parts.Add("froze " + (c.Freezes == 1 ? "once" : c.Freezes + " times"));
            return string.Join(" and ", parts.ToArray());
        }

        static string ShortException(string ex)
        {
            int dot = ex.LastIndexOf('.');
            return dot >= 0 && !ex.StartsWith("signal") ? ex.Substring(dot + 1) : ex;
        }

        static string Bullets(List<string> lines)
        {
            var sb = new StringBuilder();
            foreach (string l in lines.Take(8)) sb.AppendLine("  • " + l);
            if (lines.Count > 8) sb.AppendLine("  ...and " + (lines.Count - 8) + " more (see the log)");
            return sb.ToString();
        }
    }
}
