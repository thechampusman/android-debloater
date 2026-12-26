using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>
    /// Main window: smart install. Each APK is copied to the phone once, checked there with Android's own
    /// parser (will it install, will it work, who signed it), then installed from that copy.
    /// </summary>
    public partial class MainForm
    {
        async void InstallPaths(string[] paths)
        {
            if (serial == null || deviceInfo == null || busy || loading)
            {
                MessageBox.Show(this, "Connect your phone first (and wait for the app list to finish loading).", "Install",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetStatus("Looking for APK files...");
            ApkCollection found;
            try { found = await Task.Run(() => ApkSets.Collect(paths)); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Couldn't read those files:\n" + ex.Message, "Install");
                return;
            }
            if (found.Sets.Count == 0)
            {
                SetStatus("No APK files found");
                MessageBox.Show(this, "No .apk, .apks, .xapk or .apkm files found there." +
                                      (found.Skipped.Count > 0 ? "\n\nSkipped: " + string.Join(", ", found.Skipped.Take(8).ToArray()) : ""),
                    "Install", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (found.Skipped.Count > 0) Log("Skipped (not an app file): " + string.Join(", ", found.Skipped.ToArray()));

            string s = serial;
            DeviceInfo info = deviceInfo;
            List<InstallPlan> plans;
            busy = true;
            UpdateCounts();
            try
            {
                plans = await CheckSetsAsync(s, found.Sets);
            }
            finally
            {
                busy = false;
                progressBar.Visible = false;
                UpdateCounts();
            }

            List<InstallPlan> chosen = null;
            if (serial == s)
            {
                SetStatus("Checked " + plans.Count + " app(s). Choose what to install.");
                using (var f = new InstallCheckForm(plans, info.Name))
                {
                    if (f.ShowDialog(this) == DialogResult.OK) chosen = f.Selected;
                }
            }
            if (chosen == null || chosen.Count == 0 || serial != s || busy || loading)
            {
                await Task.Run(() => { Phone.CleanupInstallFiles(s); Phone.Cleanup(s); });
                ApkSets.CleanupTemp();
                SetStatus("Install cancelled");
                return;
            }

            List<Job> jobs = chosen.Select(p => new Job
            {
                Label = p.Name,
                Package = p.Package,
                Action = AppAction.Install,
                Files = p.Set.Files,
                RemoteFiles = p.Remote,
                InstallFlags = p.Verdict.InstallFlags,
                Tag = p
            }).ToList();
            List<Job> installed = await RunJobsAsync(jobs, false);
            await Task.Run(() => { Phone.CleanupInstallFiles(s); Phone.Cleanup(s); });
            ApkSets.CleanupTemp();
            if (serial != s) return;

            await AfterInstallAsync(s, info, installed);
            if (installed.Count > 0 && serial == s && !busy && !loading) await LoadAppsAsync(false);
        }

        async Task<List<InstallPlan>> CheckSetsAsync(string s, List<ApkSet> sets)
        {
            var plans = new List<InstallPlan>();
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Maximum = sets.Count;
            progressBar.Value = 0;
            progressBar.Visible = true;

            SetStatus("Getting ready to check " + sets.Count + " app(s)...");
            ActionResult helper;
            try { helper = await Task.Run(() => Phone.PrepareHelper(s)); }
            catch (Exception ex) { helper = ActionResult.Fail(ex.Message); }
            if (!helper.Ok) Log("Can't check apps before installing: " + helper.Message);

            for (int i = 0; i < sets.Count; i++)
            {
                ApkSet set = sets[i];
                int index = i;
                var plan = new InstallPlan { Set = set };
                plans.Add(plan);
                string step = "Checking " + (i + 1) + " of " + sets.Count + ": " + set.Name;

                ApkCheck check;
                if (serial != s)
                {
                    check = new ApkCheck { Error = "the phone was disconnected" };
                }
                else
                {
                    long bytes = set.Files.Sum(f => SafeLength(f));
                    SetStatus(step + " — copying to the phone (" + Theme.FormatBytes(bytes) + ")...");
                    List<string> remotes = null;
                    ActionResult push;
                    try
                    {
                        push = await Task.Run(() =>
                        {
                            List<string> r;
                            ActionResult res = Phone.PushForInstall(s, set.Files, index, null, out r);
                            remotes = r;
                            return res;
                        });
                    }
                    catch (Exception ex)
                    {
                        push = ActionResult.Fail(ex.Message);
                    }
                    if (push.Ok) plan.Remote = remotes;

                    if (push.Ok && helper.Ok)
                    {
                        SetStatus(step + " — reading it on the phone...");
                        string baseRemote = remotes[InstallCheck.BaseIndex(set.Files)];
                        try { check = await Task.Run(() => Phone.InspectApk(s, baseRemote, 64)); }
                        catch (Exception ex) { check = new ApkCheck { Error = ex.Message }; }
                    }
                    else
                    {
                        check = new ApkCheck { Error = push.Ok ? helper.Message : push.Message };
                    }
                }
                plan.Check = check;
                HashSet<string> abis = await Task.Run(() => InstallCheck.NativeAbis(set.Files));
                plan.Verdict = InstallCheck.Analyze(check, abis);
                Log("Checked " + plan.Name + (plan.Package != null ? " (" + plan.Package + " " + check.VersionName + ")" : "") + ": " +
                    plan.Verdict.Summary + (check.Error != null ? " — " + check.Error : "") + ".");
                progressBar.Value = i + 1;
            }
            return plans;
        }

        static long SafeLength(string file)
        {
            try { return new FileInfo(file).Length; }
            catch (Exception) { return 0; }
        }

        /// <summary>After installing: offer to make new apps the default (phone, SMS, browser, home) and give ADB-only permissions.</summary>
        async Task AfterInstallAsync(string s, DeviceInfo info, List<Job> installed)
        {
            List<Job> apps = installed.Where(j => j.Package != null && Adb.IsSafePackageName(j.Package)).ToList();
            if (apps.Count == 0) return;

            // ---- default apps
            SetStatus("Checking which default apps the new app(s) can be...");
            var offers = new List<KeyValuePair<Job, string[]>>();
            var holders = new Dictionary<string, string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (string[] role in Phone.Roles)
                    {
                        List<string> candidates = Phone.RoleCandidates(s, role);
                        string holder = Phone.RoleHolder(s, role[0]);
                        lock (holders) holders[role[0]] = holder;
                        foreach (Job j in apps)
                        {
                            if (candidates.Contains(j.Package) && holder != j.Package)
                                lock (offers) offers.Add(new KeyValuePair<Job, string[]>(j, role));
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                Log("Couldn't check default apps: " + ex.Message);
            }

            foreach (KeyValuePair<Job, string[]> offer in offers)
            {
                if (serial != s) return;
                Job j = offer.Key;
                string role = offer.Value[0], what = offer.Value[1];
                string holder = holders[role];
                string holderName = holder == null ? "none" : LabelOf(holder);
                var sb = new StringBuilder();
                sb.AppendLine("Make " + j.Label + " your default " + what + "?");
                sb.AppendLine();
                sb.AppendLine("Now: " + holderName + ". You can switch back any time in Tweaks › Default apps.");
                if (role.EndsWith("DIALER") && holder != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("Keep " + holderName + " installed until you've made a test call and someone has called you: if " +
                                  j.Label + " can't show incoming calls, " + holderName + " is what shows them.");
                }
                if (MessageBox.Show(this, sb.ToString(), "Default " + what, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) continue;

                string id = "role:" + role;
                TweakStore.Remember(info.DeviceId, id, "Default " + what, holder ?? Tweak.Unset);
                string pkg = j.Package;
                ActionResult r;
                try { r = await Task.Run(() => Phone.SetRoleHolder(s, role, pkg)); }
                catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
                History.Write(info, AppAction.Tweak, "", "Default " + what + ": " + holderName + " → " + j.Label, r);
                Log((r.Ok ? "OK     " : "FAILED ") + "Default " + what + ": " + j.Label + (r.Ok ? "" : " — " + r.Message));
                if (r.Ok)
                {
                    holders[role] = pkg;
                    if (TweakStore.Original(info.DeviceId, id) == pkg) TweakStore.Forget(info.DeviceId, id);
                    defaultApps.Remove(holder ?? "");
                    if (role.EndsWith("DIALER") || role.EndsWith("SMS") || role.EndsWith("HOME")) defaultApps[pkg] = what;
                }
                else
                {
                    if (TweakStore.Original(info.DeviceId, id) == (holder ?? Tweak.Unset)) TweakStore.Forget(info.DeviceId, id);
                    MessageBox.Show(this, "Couldn't make " + j.Label + " the default " + what + ":\n\n" + r.Message, "Default " + what,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }

            // ---- permissions only ADB can give
            foreach (Job j in apps)
            {
                if (serial != s) return;
                var plan = j.Tag as InstallPlan;
                if (plan == null || plan.Verdict.AdbGrantable.Count == 0) continue;
                List<string> perms = plan.Verdict.AdbGrantable;
                string text = j.Label + " asks for permissions that only ADB can give:\n\n" +
                              string.Join("\n", perms.Select(p => "  • " + InstallCheck.Friendly(p)).ToArray()) +
                              "\n\nGive them now? Only do this if you trust the app. Undo all tweaks (in Tweaks) takes them back.";
                if (MessageBox.Show(this, text, "Permissions", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    continue;
                var fails = new List<string>();
                foreach (string perm in perms)
                {
                    string p = perm, pkg = j.Package;
                    string id = Tweaks.GrantPrefix + pkg + ":" + p;
                    string shortName = p.Substring(p.LastIndexOf('.') + 1);
                    TweakStore.Remember(info.DeviceId, id, "Permission " + shortName + " for " + j.Label, "0");
                    ActionResult r;
                    try { r = await Task.Run(() => Phone.SetPermission(s, pkg, p, true)); }
                    catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
                    History.Write(info, AppAction.Tweak, "", "Grant " + shortName + " to " + j.Label, r);
                    Log((r.Ok ? "OK     " : "FAILED ") + "Grant " + shortName + " to " + j.Label + (r.Ok ? "" : " — " + r.Message));
                    if (!r.Ok)
                    {
                        TweakStore.Forget(info.DeviceId, id);
                        fails.Add(shortName + ": " + r.Message);
                    }
                }
                if (fails.Count > 0)
                    MessageBox.Show(this, "Some permissions couldn't be given:\n\n" + string.Join("\n", fails.Select(f => "• " + f).ToArray()),
                        "Permissions", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            SetStatus("Done");
        }

        string LabelOf(string pkg)
        {
            AppEntry a;
            return pkg != null && byPkg.TryGetValue(pkg, out a) ? a.Label : pkg;
        }

        // =====================================================================================
        // Tweaks window and default apps
        // =====================================================================================

        /// <summary>Current default phone / SMS / home apps: package -> what it is. Disabling them gets an extra warning.</summary>
        readonly Dictionary<string, string> defaultApps = new Dictionary<string, string>();

        async Task RefreshDefaultAppsAsync(string s, int gen)
        {
            var found = new Dictionary<string, string>();
            try
            {
                await Task.Run(() =>
                {
                    foreach (string[] role in Phone.Roles)
                    {
                        if (role[0].EndsWith("BROWSER")) continue;
                        string holder = Phone.RoleHolder(s, role[0]);
                        if (holder != null) found[holder] = role[1];
                    }
                });
            }
            catch (Exception)
            {
                return;
            }
            if (gen != loadGen || serial != s) return;
            defaultApps.Clear();
            foreach (KeyValuePair<string, string> kv in found) defaultApps[kv.Key] = kv.Value;
        }

        void OpenAppControls(AppEntry e)
        {
            if (e == null || !e.Installed || serial == null || deviceInfo == null || busy || loading) return;
            busy = true;
            UpdateCounts();
            bool? restricted;
            try
            {
                using (var f = new AppControlsForm(serial, deviceInfo, e, Log))
                {
                    f.ShowDialog(this);
                    restricted = f.BackgroundRestricted;
                }
            }
            finally
            {
                busy = false;
                UpdateCounts();
            }
            if (restricted.HasValue && restricted.Value != e.BgRestricted)
            {
                e.BgRestricted = restricted.Value;
                StyleItem(e);
                UpdateDetails();
            }
        }

        void OpenAdvanced()
        {
            if (serial == null || deviceInfo == null || busy || loading) return;
            busy = true;
            UpdateCounts();
            try
            {
                using (var f = new AdvancedForm(serial, deviceInfo, Log)) f.ShowDialog(this);
            }
            finally
            {
                busy = false;
                UpdateCounts();
            }
        }

        void OpenTweaks()
        {
            if (serial == null || deviceInfo == null || busy || loading) return;
            string s = serial;
            busy = true;
            UpdateCounts();
            try
            {
                using (var f = new TweaksForm(s, deviceInfo, apps.ToList(), Log)) f.ShowDialog(this);
            }
            finally
            {
                busy = false;
                UpdateCounts();
            }
            Task ignored = RefreshDefaultAppsAsync(s, loadGen);
        }
    }
}
