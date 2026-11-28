using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Main window: everything that changes the phone.</summary>
    public partial class MainForm
    {
        // =====================================================================================
        // Words
        // =====================================================================================

        static string Verb(AppAction a)
        {
            switch (a)
            {
                case AppAction.Uninstall: return "Uninstall";
                case AppAction.Disable: return "Disable";
                case AppAction.Enable: return "Enable";
                case AppAction.Restore: return "Restore";
                case AppAction.RestrictBackground: return "Restrict background";
                case AppAction.AllowBackground: return "Allow background";
                case AppAction.Reinstall: return "Reinstall from backup";
                case AppAction.Install: return "Install";
                case AppAction.ForceStop: return "Force stop";
                case AppAction.ClearData: return "Clear data";
                case AppAction.Launch: return "Open";
                case AppAction.PlayStore: return "Open Play Store page";
                case AppAction.Tweak: return "Tweak";
                default: return "Open app info";
            }
        }

        /// <summary>Actions that change the phone in a way Undo and the health check care about.</summary>
        static bool IsChange(AppAction a)
        {
            return a == AppAction.Uninstall || a == AppAction.Disable || a == AppAction.RestrictBackground;
        }

        static string VerbIng(AppAction a)
        {
            switch (a)
            {
                case AppAction.Uninstall: return "Uninstalling";
                case AppAction.Disable: return "Disabling";
                case AppAction.Enable: return "Enabling";
                case AppAction.Restore: return "Restoring";
                case AppAction.RestrictBackground: return "Restricting background";
                case AppAction.AllowBackground: return "Allowing background";
                case AppAction.Reinstall: return "Reinstalling";
                case AppAction.Install: return "Installing";
                case AppAction.ForceStop: return "Stopping";
                case AppAction.ClearData: return "Clearing data of";
                case AppAction.Launch: return "Opening";
                case AppAction.PlayStore: return "Opening the Play Store page of";
                default: return "Opening app info for";
            }
        }

        static string Done(AppAction a)
        {
            switch (a)
            {
                case AppAction.Uninstall: return "uninstalled";
                case AppAction.Disable: return "disabled";
                case AppAction.Enable: return "enabled";
                case AppAction.Restore: return "restored";
                case AppAction.RestrictBackground: return "restricted";
                case AppAction.AllowBackground: return "allowed in background";
                case AppAction.Reinstall: return "reinstalled";
                case AppAction.Install: return "installed";
                default: return "done";
            }
        }

        // =====================================================================================
        // Bulk actions (bottom buttons + context menu)
        // =====================================================================================

        /// <summary>Turns chosen apps into jobs. "Restore" means "back to normal", so it may need up to two steps per app.</summary>
        static List<Job> BuildJobs(List<AppEntry> targets, AppAction action)
        {
            var jobs = new List<Job>();
            foreach (AppEntry a in targets)
            {
                switch (action)
                {
                    case AppAction.Uninstall:
                        // The phone refuses to uninstall protected apps, so disable them instead (Confirm says so).
                        if (a.Installed && a.UninstallBlocked) { if (a.Enabled) jobs.Add(NewJob(a, AppAction.Disable)); }
                        else if (a.Installed) jobs.Add(NewJob(a, AppAction.Uninstall));
                        break;
                    case AppAction.Disable:
                        if (a.Installed && a.Enabled) jobs.Add(NewJob(a, AppAction.Disable));
                        break;
                    case AppAction.RestrictBackground:
                        if (a.Installed && !a.BgRestricted) jobs.Add(NewJob(a, AppAction.RestrictBackground));
                        break;
                    case AppAction.Restore:
                        if (!a.Installed)
                        {
                            jobs.Add(NewJob(a, AppAction.Restore));
                        }
                        else
                        {
                            if (!a.Enabled) jobs.Add(NewJob(a, AppAction.Enable));
                            if (a.BgRestricted) jobs.Add(NewJob(a, AppAction.AllowBackground));
                        }
                        break;
                }
            }
            return jobs;
        }

        static Job NewJob(AppEntry a, AppAction action)
        {
            return new Job { App = a, Package = a.Package, Label = a.Label, Action = action };
        }

        static string NothingToDo(AppAction a)
        {
            switch (a)
            {
                case AppAction.Uninstall: return "The chosen apps are already removed (or disabled, if the phone doesn't allow uninstalling them). " +
                                                 "Switch the filter to \"Removed\" to restore them.";
                case AppAction.Disable: return "The chosen apps are already disabled or removed.";
                case AppAction.RestrictBackground: return "The chosen apps are already restricted or removed.";
                default: return "The chosen apps are already normal (installed, enabled and allowed in the background).";
            }
        }

        async void ActionButtonClicked(AppAction action)
        {
            List<AppEntry> targets = apps.Where(a => a.Checked).ToList();
            if (targets.Count == 0) targets = SelectedEntries();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "Tick the checkbox next to the apps you want to change first.\n\n" +
                                      "Tip: search for something like \"heytap\" or \"facebook\", tick the apps, " +
                                      "search again and tick more — the ticks are kept.",
                    "Nothing selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            await StartBulkAsync(targets, action);
        }

        async void ContextAction(AppAction action)
        {
            await StartBulkAsync(SelectedEntries(), action);
        }

        async Task StartBulkAsync(List<AppEntry> targets, AppAction action)
        {
            if (!CanAct() || targets.Count == 0) return;
            List<Job> jobs = BuildJobs(targets, action);
            if (jobs.Count == 0)
            {
                MessageBox.Show(this, NothingToDo(action), "Nothing to do", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int skipped = targets.Count - jobs.Select(j => j.Package).Distinct().Count();
            if (!Confirm(jobs, action, skipped)) return;
            await RunJobsAsync(jobs, false);
        }

        bool Confirm(List<Job> jobs, AppAction action, int skipped)
        {
            List<AppEntry> chosen = jobs.Select(j => j.App).Distinct().ToList();
            var sb = new StringBuilder();
            sb.AppendLine(Verb(action) + " " + chosen.Count + (chosen.Count == 1 ? " app?" : " apps?"));
            sb.AppendLine();
            int shown = 0;
            foreach (AppEntry a in chosen)
            {
                if (shown == 14)
                {
                    sb.AppendLine("     ...and " + (chosen.Count - shown) + " more");
                    break;
                }
                sb.AppendLine("     • " + a.Label + "   (" + a.Package + ")");
                shown++;
            }
            if (skipped > 0)
            {
                sb.AppendLine();
                sb.AppendLine(skipped + " other chosen app(s) will be skipped because they're already in that state.");
            }

            bool risky = action == AppAction.Uninstall || action == AppAction.Disable || action == AppAction.RestrictBackground;
            List<AppEntry> unsafeApps = risky ? chosen.Where(a => a.Safety == Safety.Unsafe).ToList() : new List<AppEntry>();
            List<AppEntry> careful = risky ? chosen.Where(a => a.Safety == Safety.Expert || a.Safety == Safety.Advanced).ToList() : new List<AppEntry>();

            if (unsafeApps.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("⚠  UNSAFE apps selected — changing these can break calls, Wi-Fi, the home screen or stop the phone from starting:");
                foreach (AppEntry a in unsafeApps.Take(10)) sb.AppendLine("     • " + a.Label + "   (" + a.Package + ")");
                if (unsafeApps.Count > 10) sb.AppendLine("     ...and " + (unsafeApps.Count - 10) + " more");
            }
            if (careful.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Careful — rated Advanced/Expert, you may lose features: " +
                              string.Join(", ", careful.Select(a => a.Label).Take(10).ToArray()) + (careful.Count > 10 ? ", ..." : ""));
            }

            // The current default phone / SMS / home app: removing it leaves the phone without one.
            List<AppEntry> defaults = action == AppAction.Uninstall || action == AppAction.Disable
                ? chosen.Where(a => defaultApps.ContainsKey(a.Package)).ToList()
                : new List<AppEntry>();
            foreach (AppEntry a in defaults)
            {
                string what = defaultApps[a.Package];
                sb.AppendLine();
                sb.AppendLine("⚠  " + a.Label + " is your default " + what + ". " +
                              (what == "phone app" ? "Without it you may not be able to make or answer calls. "
                                  : what == "SMS app" ? "Without it you may not get text messages (including login codes). "
                                  : "Without it the phone may have no home screen. ") +
                              "Pick another one first in Tweaks › Default apps.");
            }

            sb.AppendLine();
            if (action == AppAction.Uninstall)
            {
                List<AppEntry> uninstalling = jobs.Where(j => j.Action == AppAction.Uninstall).Select(j => j.App).ToList();
                List<AppEntry> disabling = jobs.Where(j => j.Action == AppAction.Disable).Select(j => j.App).ToList();
                List<AppEntry> userApps = uninstalling.Where(a => !a.IsSystem).ToList();
                int fromStore = userApps.Count(a => a.FromPlayStore && skipStoreBackupMenuItem.Checked);
                sb.AppendLine("System apps are only removed for your user (they stay on the phone) and can be brought back any time with Restore or Undo.");
                if (userApps.Count > 0)
                {
                    if (!backupMenuItem.Checked)
                        sb.AppendLine(userApps.Count + " app(s) you installed yourself will be uninstalled completely (backups are turned off in More).");
                    else if (fromStore == 0)
                        sb.AppendLine(userApps.Count + " app(s) you installed yourself will be backed up to this PC first, so Undo can reinstall them.");
                    else
                    {
                        if (userApps.Count > fromStore)
                            sb.AppendLine((userApps.Count - fromStore) + " app(s) you installed yourself will be backed up to this PC first, so Undo can reinstall them.");
                        sb.AppendLine(fromStore + " app(s) came from the Play Store, so they aren't backed up — Undo opens their Play Store page instead.");
                    }
                }
                if (disabling.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("The phone doesn't allow uninstalling " + string.Join(", ", disabling.Select(a => a.Label).Take(8).ToArray()) +
                                  (disabling.Count > 8 ? ", ..." : "") + ", so " + (disabling.Count == 1 ? "it" : "they") +
                                  " will be disabled instead.");
                }
            }
            else if (action == AppAction.Disable)
                sb.AppendLine("Disabled apps stay on the phone but can't run. Use Restore to turn them back on.");
            else if (action == AppAction.RestrictBackground)
                sb.AppendLine("These apps will only run while you're using them. Their notifications may be late or missing. Use Restore to undo.");

            bool warn = unsafeApps.Count > 0 || defaults.Count > 0;
            MessageBoxIcon icon = warn ? MessageBoxIcon.Warning : MessageBoxIcon.Question;
            MessageBoxDefaultButton def = warn ? MessageBoxDefaultButton.Button2 : MessageBoxDefaultButton.Button1;
            if (MessageBox.Show(this, sb.ToString(), Verb(action), MessageBoxButtons.YesNo, icon, def) != DialogResult.Yes)
                return false;

            if (unsafeApps.Count > 0)
            {
                return MessageBox.Show(this,
                    "Last check: you're about to " + Verb(action).ToLowerInvariant() + " " + unsafeApps.Count +
                    " app(s) rated UNSAFE. If the phone stops working you may need a factory reset.\n\nReally continue?",
                    "Are you sure?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            }
            return true;
        }

        /// <summary>Runs the jobs one by one and reports the result. Returns the jobs that worked.</summary>
        async Task<List<Job>> RunJobsAsync(List<Job> jobs, bool reloadAfter)
        {
            string s = serial;
            DeviceInfo info = deviceInfo;
            bool backup = backupMenuItem.Checked;
            bool skipStoreBackups = skipStoreBackupMenuItem.Checked;
            DateTime startedUtc = DateTime.UtcNow;
            var changed = new List<Job>(); // successful changes, for the health check afterwards
            var succeeded = new List<Job>();
            busy = true;
            UpdateCounts();
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Maximum = jobs.Count;
            progressBar.Value = 0;
            progressBar.Visible = true;

            var failures = new List<string>();
            var protectedApps = new List<AppEntry>(); // uninstall refused by the phone; offer Disable
            int okCount = 0;
            int done = 0;
            foreach (Job job in jobs)
            {
                if (serial != s)
                {
                    failures.Add("Phone disconnected — stopped before finishing.");
                    break;
                }
                Job j = job;
                SetStatus(VerbIng(j.Action) + " " + (done + 1) + " / " + jobs.Count + ":  " + j.Label);
                ActionResult r = null;
                string newBackup = null;

                bool userUninstall = j.Action == AppAction.Uninstall && j.App != null && !j.App.IsSystem;
                if (userUninstall && backup && skipStoreBackups && j.App.FromPlayStore)
                {
                    Log("Not backing up " + j.Label + ": it's from the Play Store (Undo opens its Play Store page).");
                }
                else if (userUninstall && backup)
                {
                    SetStatus("Backing up " + j.Label + " before uninstalling...");
                    ActionResult b;
                    try { b = await Task.Run(() => Phone.BackupApk(s, j.Package, j.Label, j.App.VersionName)); }
                    catch (Exception ex) { b = ActionResult.Fail(ex.Message); }
                    if (b.Ok)
                    {
                        newBackup = b.Detail;
                        Log("Backed up " + j.Label + " to " + b.Detail);
                    }
                    else r = ActionResult.Fail("APK backup failed, so it was NOT uninstalled (" + b.Message + "). Turn off backups in More to uninstall anyway.");
                }

                if (r == null)
                {
                    try
                    {
                        if (j.Action == AppAction.Reinstall) r = await Task.Run(() => Phone.InstallFromDir(s, j.BackupDir));
                        else if (j.Action == AppAction.Install) r = await Task.Run(() => Phone.Install(s, j.Files, j.RemoteFiles, j.InstallFlags));
                        else r = await Task.Run(() => Phone.Execute(s, j.Package, j.App != null && j.App.IsSystem, j.Action));
                    }
                    catch (Exception ex)
                    {
                        r = ActionResult.Fail(ex.Message);
                    }
                }

                done++;
                progressBar.Value = Math.Min(done, progressBar.Maximum);
                History.Write(info, j.Action, j.Package ?? "", j.Label, r);

                if (r.Ok)
                {
                    okCount++;
                    succeeded.Add(j);
                    ApplyLocalState(j);
                    Log("OK     " + Verb(j.Action) + "  " + j.Label + (j.Package != null ? "  (" + j.Package + ")" : ""));
                    if (IsChange(j.Action)) changed.Add(j);
                }
                else
                {
                    failures.Add(j.Label + (j.Package != null ? " (" + j.Package + ")" : "") + ": " + r.Message);
                    Log("FAILED " + Verb(j.Action) + "  " + j.Label + ": " + r.Message);
                    if (newBackup != null) Backups.Discard(newBackup); // the app is still on the phone
                    if (j.Action == AppAction.Uninstall && j.App != null && r.Message == Phone.ProtectedMessage)
                    {
                        // Remember it, so next time it's marked in the list and disabled straight away.
                        if (info != null) ProtectedApps.Learn(info.DeviceId, j.Package);
                        j.App.UninstallBlocked = true;
                        StyleItem(j.App);
                        if (j.App.Enabled) protectedApps.Add(j.App);
                    }
                }
            }

            progressBar.Visible = false;
            if (reloadAfter && serial == s && okCount > 0)
            {
                busy = false;
                await LoadAppsAsync(false);
            }
            else
            {
                if (serial == s) await RefreshStatesAsync(s);
                busy = false;
                ApplyFilter();
            }

            string summary = okCount + " of " + jobs.Count + " step(s) done" + (failures.Count > 0 ? ", " + failures.Count + " failed" : "");
            SetStatus(summary);
            Log(summary + ".");
            if (changed.Count > 0 && serial == s) ScheduleHealthCheck(s, startedUtc);

            if (failures.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine(summary + ".");
                sb.AppendLine();
                foreach (string f in failures.Take(15)) sb.AppendLine("• " + f);
                if (failures.Count > 15) sb.AppendLine("...and " + (failures.Count - 15) + " more (see the log).");
                if (protectedApps.Count > 0 && serial == s)
                {
                    sb.AppendLine();
                    sb.Append("The phone won't let " + protectedApps.Count + (protectedApps.Count == 1 ? " app" : " apps") +
                              " be uninstalled. Disable " + (protectedApps.Count == 1 ? "it" : "them") + " instead?");
                    if (MessageBox.Show(this, sb.ToString(), "Some steps failed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        succeeded.AddRange(await RunJobsAsync(BuildJobs(protectedApps, AppAction.Disable), false));
                    return succeeded;
                }
                MessageBox.Show(this, sb.ToString(), "Some steps failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return succeeded;
        }

        void ApplyLocalState(Job j)
        {
            AppEntry a = j.App;
            if (a == null) return;
            switch (j.Action)
            {
                case AppAction.Uninstall: a.Installed = false; break;
                case AppAction.Disable: a.Enabled = false; break;
                case AppAction.Enable: a.Enabled = true; break;
                case AppAction.Restore: a.Installed = true; break;
                case AppAction.RestrictBackground: a.BgRestricted = true; break;
                case AppAction.AllowBackground: a.BgRestricted = false; break;
            }
            a.Checked = false;
            if (a.Item != null)
            {
                suppressCheck = true;
                a.Item.Checked = false;
                suppressCheck = false;
            }
            StyleItem(a);
        }

        /// <summary>Re-reads package states so the list always matches the phone.</summary>
        async Task RefreshStatesAsync(string s)
        {
            Phone.PackageStates st;
            try { st = await Task.Run(() => Phone.GetStates(s)); }
            catch (Exception) { return; }
            if (st.All.Count == 0 || serial != s) return;

            foreach (AppEntry a in apps.ToList())
            {
                if (!st.All.Contains(a.Package))
                {
                    // A user app that was fully uninstalled.
                    apps.Remove(a);
                    byPkg.Remove(a.Package);
                    continue;
                }
                a.Installed = st.Installed.Contains(a.Package);
                a.Enabled = !st.Disabled.Contains(a.Package);
                if (st.Restricted != null) a.BgRestricted = st.Restricted.Contains(a.Package);
                StyleItem(a);
            }
        }

        // =====================================================================================
        // Per-app commands (details panel + context menu)
        // =====================================================================================

        async void RunAppCommand(AppEntry e, AppAction action)
        {
            if (e == null || !CanAct()) return;
            if (action == AppAction.ClearData)
            {
                string warn = e.Safety == Safety.Unsafe ? "\n\n⚠ This is a core system app. Clearing its data can cause problems." : "";
                if (MessageBox.Show(this, "Clear all data of " + e.Label + "?\n\nThis deletes its settings, accounts and files on the phone. " +
                                          "It can't be undone." + warn, "Clear data", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }

            string s = serial;
            SetStatus(VerbIng(action) + " " + e.Label + "...");
            ActionResult r;
            try { r = await Task.Run(() => Phone.Execute(s, e.Package, e.IsSystem, action)); }
            catch (Exception ex) { r = ActionResult.Fail(ex.Message); }

            if (action == AppAction.ClearData) History.Write(deviceInfo, action, e.Package, e.Label, r);
            Log((r.Ok ? "OK     " : "FAILED ") + Verb(action) + "  " + e.Label + (r.Ok ? "" : ": " + r.Message));
            SetStatus(r.Ok ? Verb(action) + ": " + e.Label + " — done" : Verb(action) + " failed: " + r.Message);
            if (!r.Ok)
                MessageBox.Show(this, Verb(action) + " failed for " + e.Label + ":\n\n" + r.Message, "Debloater",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            if (r.Ok && action == AppAction.ClearData)
            {
                e.DataBytes = -1;
                e.CacheBytes = -1;
                UpdateDetails();
            }
        }

        void OpenPlayStore(AppEntry e)
        {
            if (e == null) return;
            try { Process.Start("https://play.google.com/store/apps/details?id=" + Uri.EscapeDataString(e.Package)); }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't open the browser:\n" + ex.Message, "Debloater"); }
        }

        // =====================================================================================
        // Undo
        // =====================================================================================

        static readonly string[] ChangingActions =
        {
            AppAction.Uninstall.ToString().ToUpperInvariant(),
            AppAction.Disable.ToString().ToUpperInvariant(),
            AppAction.RestrictBackground.ToString().ToUpperInvariant()
        };

        static string PrettyAction(string historyAction)
        {
            AppAction a;
            return Enum.TryParse(historyAction, true, out a) ? Verb(a) : historyAction;
        }

        List<UndoItem> BuildUndoItems()
        {
            var result = new List<UndoItem>();
            if (deviceInfo == null) return result;
            string id = deviceInfo.DeviceId;

            var order = new List<string>();
            var changes = new Dictionary<string, List<string>>();
            var labels = new Dictionary<string, string>();
            foreach (HistoryEntry h in History.Read())
            {
                if (!h.Ok || h.DeviceId != id || !Adb.IsSafePackageName(h.Package)) continue;
                if (!changes.ContainsKey(h.Package))
                {
                    order.Add(h.Package);
                    changes[h.Package] = new List<string>();
                }
                if (!changes[h.Package].Contains(h.Action)) changes[h.Package].Add(h.Action);
                labels[h.Package] = h.Label;
            }

            foreach (string pkg in order)
            {
                if (!changes[pkg].Any(c => ChangingActions.Contains(c))) continue;
                var item = new UndoItem
                {
                    Package = pkg,
                    Label = labels[pkg],
                    Changes = string.Join(", ", changes[pkg].Select(c => PrettyAction(c)).ToArray())
                };
                AppEntry a;
                if (byPkg.TryGetValue(pkg, out a))
                {
                    item.Label = a.Label;
                    item.Now = a.StatusText;
                    item.Jobs.AddRange(BuildJobs(new List<AppEntry> { a }, AppAction.Restore));
                }
                else
                {
                    item.Now = "Not on phone";
                    string dir = Backups.Latest(pkg);
                    if (dir != null)
                    {
                        item.Jobs.Add(new Job { Package = pkg, Label = item.Label, Action = AppAction.Reinstall, BackupDir = dir });
                        item.UndoText = "Reinstall from backup (" + Path.GetFileName(dir) + ")";
                    }
                    else
                    {
                        // No backup (from the Play Store, or backups were off): open its store page on the phone.
                        item.Jobs.Add(new Job { Package = pkg, Label = item.Label, Action = AppAction.PlayStore });
                        item.UndoText = "Open its Play Store page on the phone (tap Install)";
                    }
                }
                if (item.Possible && item.Jobs.Count == 0) continue; // already back to normal
                if (item.UndoText == null) item.UndoText = string.Join(" + ", item.Jobs.Select(j => Verb(j.Action)).ToArray());
                result.Add(item);
            }
            return result;
        }

        async void UndoClicked()
        {
            if (!CanAct()) return;
            List<UndoItem> items = BuildUndoItems();
            if (items.Count == 0)
            {
                MessageBox.Show(this, "Nothing to undo.\n\nEvery app changed with Debloater on this phone is back to normal " +
                                      "(or nothing has been changed yet).", "Undo changes", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<UndoItem> selected;
            using (var f = new UndoForm(items, deviceInfo.Name))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                selected = f.Selected;
            }
            List<Job> jobs = selected.SelectMany(i => i.Jobs).ToList();
            if (jobs.Count == 0) return;
            // Store pages last: each one replaces the previous on the phone's screen, so open them one at a time.
            List<Job> storePages = jobs.Where(j => j.Action == AppAction.PlayStore).ToList();
            jobs = jobs.Where(j => j.Action != AppAction.PlayStore).ToList();
            bool reinstall = jobs.Any(j => j.Action == AppAction.Reinstall);
            if (jobs.Count > 0) await RunJobsAsync(jobs, reinstall);
            await OpenStorePagesAsync(storePages);
        }

        /// <summary>Opens Play Store pages on the phone one by one, waiting for the user between them.</summary>
        async Task OpenStorePagesAsync(List<Job> pages)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                if (serial == null) return;
                Job p = pages[i];
                string s = serial;
                ActionResult r;
                try { r = await Task.Run(() => Phone.Execute(s, p.Package, false, AppAction.PlayStore)); }
                catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
                Log((r.Ok ? "OK     " : "FAILED ") + Verb(AppAction.PlayStore) + "  " + p.Label + (r.Ok ? "" : ": " + r.Message));
                if (!r.Ok)
                {
                    MessageBox.Show(this, "Couldn't open the Play Store on the phone for " + p.Label + ":\n\n" + r.Message, "Undo",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    continue;
                }
                string text = "The Play Store page of " + p.Label + " is open on your phone. Tap Install there.";
                if (i < pages.Count - 1)
                {
                    text += "\n\nPress OK for the next one (" + pages[i + 1].Label + "), or Cancel to stop.";
                    if (MessageBox.Show(this, text, "Undo (" + (i + 1) + " of " + pages.Count + ")", MessageBoxButtons.OKCancel,
                            MessageBoxIcon.Information) != DialogResult.OK) return;
                }
                else
                {
                    MessageBox.Show(this, text + "\n\nWhen it's installed, press Reload apps.", "Undo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        // =====================================================================================
        // Installing APKs
        // =====================================================================================

        void InstallApksClicked()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Multiselect = true;
                dlg.Title = "Choose apps to install";
                dlg.Filter = "Android apps (*.apk;*.apks;*.xapk;*.apkm)|*.apk;*.apks;*.xapk;*.apkm|All files (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                InstallPaths(dlg.FileNames);
            }
        }

        void OnDragEnterFiles(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) && serial != null && !busy && !loading
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        void OnDragDropFiles(object sender, DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            // Return to Explorer right away; do the work afterwards.
            BeginInvoke(new Action(() => InstallPaths(files)));
        }

        // =====================================================================================
        // Save / load lists, history, backups
        // =====================================================================================

        void OpenHistory()
        {
            try
            {
                History.EnsureFile();
                Process.Start("notepad.exe", "\"" + History.FilePath + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't open the history file:\n" + ex.Message, "Debloater");
            }
        }

        void OpenBackups()
        {
            try
            {
                Directory.CreateDirectory(Backups.Root);
                Process.Start("explorer.exe", "\"" + Backups.Root + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't open the backups folder:\n" + ex.Message, "Debloater");
            }
        }

        void SaveList()
        {
            List<AppEntry> chosen = apps.Where(a => a.Checked).ToList();
            string what = "checked";
            if (chosen.Count == 0)
            {
                chosen = apps.Where(a => !a.Installed || !a.Enabled).ToList();
                what = "removed/disabled";
            }
            if (chosen.Count == 0)
            {
                MessageBox.Show(this, "Nothing to save yet.\n\nTick some apps, or save after you've removed/disabled apps " +
                                      "so you can repeat the same cleanup after your next reset.", "Save list");
                return;
            }

            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = "Text files (*.txt)|*.txt";
                dlg.FileName = "debloat-list.txt";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                var sb = new StringBuilder();
                sb.AppendLine("# Debloater package list - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                if (deviceInfo != null) sb.AppendLine("# Phone: " + deviceInfo.Name);
                sb.AppendLine("# One package per line. Use \"Load list\" in Debloater to tick these apps again.");
                foreach (AppEntry a in chosen.OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase))
                {
                    string state = !a.Installed ? " [removed]" : (!a.Enabled ? " [disabled]" : "");
                    sb.AppendLine(a.Package + "    # " + a.Label + state);
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
                Log("Saved " + chosen.Count + " " + what + " apps to " + dlg.FileName);
                SetStatus("Saved " + chosen.Count + " apps to the list");
            }
        }

        void LoadList()
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                int ticked = 0, alreadyRemoved = 0;
                var missing = new List<string>();
                foreach (string raw in File.ReadAllLines(dlg.FileName))
                {
                    string line = raw;
                    int hash = line.IndexOf('#');
                    if (hash >= 0) line = line.Substring(0, hash);
                    line = line.Trim();
                    if (line.StartsWith("package:")) line = line.Substring(8);
                    if (line.Length == 0 || !Adb.IsSafePackageName(line)) continue;

                    AppEntry a;
                    if (byPkg.TryGetValue(line, out a))
                    {
                        if (!a.Installed) alreadyRemoved++;
                        else
                        {
                            a.Checked = true;
                            ticked++;
                        }
                    }
                    else missing.Add(line);
                }

                filterBox.SelectedIndex = FilterAll;
                searchBox.Text = "";
                searchTimer.Stop();
                ApplyFilter();

                string msg = "Ticked " + ticked + " app(s) from the list.";
                if (alreadyRemoved > 0) msg += "\n" + alreadyRemoved + " are already removed.";
                if (missing.Count > 0) msg += "\n" + missing.Count + " aren't on this phone.";
                if (ticked > 0) msg += "\n\nReview the ticked apps, then press Uninstall or Disable.";
                Log("Loaded list " + dlg.FileName + ": " + ticked + " ticked, " + alreadyRemoved + " already removed, " + missing.Count + " not found.");
                MessageBox.Show(this, msg, "Load list", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }
}
