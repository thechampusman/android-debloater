using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Shared plumbing for the app tabs: running a phone job with status updates, and granting ADB-only permissions.</summary>
    abstract class AppTabBase : TabPage, IAdvancedTab
    {
        protected readonly AdvancedForm Owner;
        bool loaded;

        protected static int S(int px)
        {
            return Theme.S(px);
        }

        protected AppTabBase(AdvancedForm owner, string title)
        {
            Owner = owner;
            Text = title;
            BackColor = Theme.Surface;
            Padding = new Padding(S(12));
        }

        public async Task EnsureLoadedAsync()
        {
            if (loaded) return;
            loaded = true;
            await RefreshAsync();
        }

        protected abstract Task RefreshAsync();

        /// <summary>Runs work on a background thread; it reports progress through the status line.</summary>
        protected async Task<T> RunAsync<T>(string status, Func<Action<string>, T> work)
        {
            Owner.Working = true;
            Owner.UseWaitCursor = true;
            Owner.SetStatus(status);
            Action<string> report = m => { try { Owner.BeginInvoke((Action)(() => Owner.SetStatus(m))); } catch (Exception) { } };
            try { return await Task.Run(() => work(report)); }
            finally
            {
                Owner.Working = false;
                Owner.UseWaitCursor = false;
            }
        }

        protected static Label TextLabel(string text, Color color, float size, bool bold, int width)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                UseMnemonic = false,
                ForeColor = color,
                Font = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", size),
                MaximumSize = new Size(width, 0),
                Margin = new Padding(0, 0, 0, S(6))
            };
        }

        /// <summary>Installs a curated app, then offers the permissions only ADB can give it.</summary>
        protected async Task<bool> InstallAsync(PowerApp app, bool testKey)
        {
            string s = Owner.Serial;
            ActionResult r;
            try { r = await RunAsync("Installing " + app.Name + "...", report => PowerInstall.Install(s, app, testKey, report, null)); }
            catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
            History.Write(Owner.Device, AppAction.Install, app.Package, app.Name, r);
            Owner.Log((r.Ok ? "OK     " : "FAILED ") + "Install " + app.Name + (r.Ok ? "" : " — " + r.Message));
            Owner.SetStatus(r.Ok ? r.Message : "");
            if (!r.Ok)
            {
                MessageBox.Show(Owner, "Couldn't install " + app.Name + ":\n\n" + r.Message, "Install", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            await OfferGrantsAsync(app);
            return true;
        }

        async Task OfferGrantsAsync(PowerApp app)
        {
            string s = Owner.Serial;
            List<AppPermission> perms;
            try { perms = await RunAsync("Reading " + app.Name + "'s permissions...", report => AppControls.ReadPermissions(s, app.Package)); }
            catch (Exception) { return; }
            List<AppPermission> missing = perms.Where(p => p.AdbOnly && !p.Granted).ToList();
            Owner.SetStatus("");
            if (missing.Count == 0) return;
            string text = app.Name + " asks for permissions that only ADB can give:\n\n" +
                          string.Join("\n", missing.Select(p => "  • " + InstallCheck.Friendly(p.Name)).ToArray()) +
                          "\n\nGive them now? Undo all tweaks (in Tweaks) takes them back.";
            if (MessageBox.Show(Owner, text, "Permissions", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (AppPermission p in missing)
            {
                string id = Tweaks.GrantPrefix + app.Package + ":" + p.Name;
                TweakStore.Remember(Owner.Device.DeviceId, id, "Permission " + p.ShortName + " for " + app.Name, "0");
                string perm = p.Name;
                ActionResult g = await RunAsync("Giving " + p.ShortName + "...", report => Phone.SetPermission(s, app.Package, perm, true));
                History.Write(Owner.Device, AppAction.Tweak, app.Package, "Grant " + p.ShortName + " to " + app.Name, g);
                Owner.Log((g.Ok ? "OK     " : "FAILED ") + "Grant " + p.ShortName + " to " + app.Name + (g.Ok ? "" : " — " + g.Message));
                if (!g.Ok) TweakStore.Forget(Owner.Device.DeviceId, id);
            }
            Owner.SetStatus("");
        }

        protected async Task OpenOnPhone(string pkg)
        {
            string s = Owner.Serial;
            ActionResult r = await RunAsync("Opening it on the phone...", report => Phone.Execute(s, pkg, false, AppAction.Launch));
            Owner.SetStatus(r.Ok ? "Opened on the phone." : "Couldn't open it: " + r.Message);
        }

        protected static void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception) { }
        }
    }

    // =========================================================================================
    // Shizuku and the curated apps
    // =========================================================================================

    class AppsTab : AppTabBase
    {
        readonly Label shizukuStatus, details;
        readonly Button installShizuku, startShizuku, openShizuku, install, open, page;
        readonly CheckBox autoStart;
        readonly ListView list;
        readonly ContextMenuStrip buildMenu;
        readonly Label detailTitle, detailWarning, detailNote, detailSource;
        ShizukuState shizuku = new ShizukuState();
        Dictionary<string, string> versions = new Dictionary<string, string>(); // package -> version (installed only)
        HashSet<string> clients = new HashSet<string>();

        public AppsTab(AdvancedForm owner)
            : base(owner, "Shizuku apps")
        {
            // ---- Shizuku
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 0, 0, S(8)) };
            top.Controls.Add(TextLabel("Shizuku", Theme.Accent, 11.5f, true, S(980)));
            top.Controls.Add(TextLabel("Shizuku lets the apps below use ADB-level access on the phone, without root. It stops when the phone " +
                                       "restarts; Debloater starts it again.", Theme.Ink, 9.75f, false, S(980)));
            shizukuStatus = TextLabel("Reading...", Theme.Ink, 10f, true, S(980));
            top.Controls.Add(shizukuStatus);
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            installShizuku = Theme.MakeButton("Install Shizuku ▾", Theme.Accent, Color.White, false);
            startShizuku = Theme.MakeButton("▶  Start Shizuku", Color.White, Theme.Ink, true);
            openShizuku = Theme.MakeButton("Open on phone", Color.White, Theme.Ink, true);
            autoStart = new CheckBox
            {
                Text = "Start Shizuku when a phone connects",
                AutoSize = true,
                Checked = AppSettings.GetBool("ShizukuAutoStart", true),
                Margin = new Padding(S(10), S(8), 0, 0)
            };
            autoStart.CheckedChanged += delegate { AppSettings.SetBool("ShizukuAutoStart", autoStart.Checked); };
            row.Controls.AddRange(new Control[] { installShizuku, startShizuku, openShizuku, autoStart });
            top.Controls.Add(row);

            buildMenu = new ContextMenuStrip();
            buildMenu.Items.Add(new ToolStripMenuItem("thedjchi's build (recommended: works on every phone, can start itself after a restart)", null,
                async delegate { await InstallShizukuAsync(PowerApps.ForkShizuku); }));
            buildMenu.Items.Add(new ToolStripMenuItem("Official build (not for MediaTek phones or Android 17)", null,
                async delegate { await InstallShizukuAsync(PowerApps.OfficialShizuku); }));
            installShizuku.Click += delegate { if (!Owner.Working) buildMenu.Show(installShizuku, new Point(0, installShizuku.Height)); };
            startShizuku.Click += async delegate { if (!Owner.Working) await StartShizukuAsync(); };
            openShizuku.Click += async delegate { if (!Owner.Working) await OpenOnPhone(Shizuku.Package); };

            // ---- the list
            list = new BufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.75f),
                ShowGroups = true
            };
            list.Columns.Add("App", S(190));
            list.Columns.Add("What it unlocks", S(300));
            list.Columns.Add("On this phone", S(130));
            list.SelectedIndexChanged += delegate { ShowDetails(); };

            // ---- details
            var side = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = S(330),
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Padding = new Padding(S(12))
            };
            int w = S(296);
            detailTitle = TextLabel("", Theme.Ink, 12f, true, w);
            details = TextLabel("Click an app to see what it does.", Theme.Ink, 9.75f, false, w);
            detailNote = TextLabel("", Theme.Muted, 9.25f, false, w);
            detailWarning = TextLabel("", Color.FromArgb(146, 64, 14), 9.25f, false, w);
            detailWarning.BackColor = Color.FromArgb(254, 243, 199);
            detailWarning.Padding = new Padding(S(6));
            detailSource = TextLabel("", Theme.Muted, 8.75f, false, w);
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(w, 0), Margin = new Padding(0, S(6), 0, 0) };
            install = Theme.MakeButton("Install", Theme.Accent, Color.White, false);
            open = Theme.MakeButton("Open on phone", Color.White, Theme.Ink, true);
            page = Theme.MakeButton("Project page ↗", Color.White, Theme.Ink, true);
            buttons.Controls.AddRange(new Control[] { install, open, page });
            side.Controls.AddRange(new Control[] { detailTitle, details, detailNote, detailWarning, detailSource, buttons });
            install.Click += async delegate { if (!Owner.Working) await InstallClickedAsync(); };
            open.Click += async delegate { PowerApp a = Selected(); if (a != null && !Owner.Working) await OpenOnPhone(a.Package); };
            page.Click += delegate { PowerApp a = Selected(); if (a != null) OpenUrl("https://github.com/" + a.Repo); };
            var spacer = new Panel { Dock = DockStyle.Right, Width = S(10) };

            Controls.Add(list);
            Controls.Add(spacer);
            Controls.Add(side);
            Controls.Add(top);
            ShowDetails();
        }

        protected override async Task RefreshAsync()
        {
            string s = Owner.Serial;
            string[] pkgs = PowerApps.Apps.Select(a => a.Package).ToArray();
            try
            {
                await RunAsync("Reading Shizuku and apps from the phone...", report =>
                {
                    shizuku = Shizuku.Read(s);
                    var v = new Dictionary<string, string>();
                    foreach (string p in pkgs)
                    {
                        string ver = PowerInstall.InstalledVersion(s, p);
                        if (ver != null) v[p] = ver;
                    }
                    versions = v;
                    clients = shizuku.Version != null ? new HashSet<string>(Shizuku.Clients(s)) : new HashSet<string>();
                    return true;
                });
                Owner.SetStatus("");
            }
            catch (Exception ex)
            {
                Owner.SetStatus("Couldn't read the phone: " + ex.Message);
            }
            Fill();
        }

        void Fill()
        {
            if (shizuku.Version == null)
                shizukuStatus.Text = "Not installed.";
            else
                shizukuStatus.Text = "Installed: " + shizuku.Version + " (" + shizuku.Build + ")   ·   " +
                                     (shizuku.Running ? "running (" + shizuku.RunningAs + ")" : "not running") +
                                     "   ·   " + clients.Count + (clients.Count == 1 ? " app on the phone uses it" : " apps on the phone use it");
            shizukuStatus.ForeColor = shizuku.Running ? Theme.Good : Theme.Ink;
            installShizuku.Text = shizuku.Version == null ? "Install Shizuku ▾" : "Update or change build ▾";
            startShizuku.Enabled = shizuku.Version != null;
            startShizuku.Text = shizuku.Running ? "↻  Restart Shizuku" : "▶  Start Shizuku";
            openShizuku.Enabled = shizuku.Version != null;

            int sdk = Owner.Device.Sdk;
            string keep = Selected() != null ? Selected().Package : null;
            list.BeginUpdate();
            list.Items.Clear();
            list.Groups.Clear();
            var groups = new Dictionary<string, ListViewGroup>();
            foreach (PowerApp a in PowerApps.Apps)
            {
                ListViewGroup g;
                if (!groups.TryGetValue(a.Section, out g))
                {
                    g = new ListViewGroup(a.Section, a.Section);
                    groups[a.Section] = g;
                    list.Groups.Add(g);
                }
                string ver;
                string state = versions.TryGetValue(a.Package, out ver) ? "Installed " + ver
                    : (sdk > 0 && a.MinSdk > sdk ? "Needs Android " + InstallCheck.AndroidName(a.MinSdk) : "—");
                var item = new ListViewItem(new[] { a.Name, a.Summary, state }, g) { Tag = a, ToolTipText = a.Summary };
                if (versions.ContainsKey(a.Package)) item.ForeColor = Theme.Good;
                else if (sdk > 0 && a.MinSdk > sdk) item.ForeColor = Theme.Muted;
                list.Items.Add(item);
                if (a.Package == keep) item.Selected = true;
            }
            list.EndUpdate();
            ShowDetails();
        }

        PowerApp Selected()
        {
            return list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as PowerApp : null;
        }

        void ShowDetails()
        {
            PowerApp a = Selected();
            bool have = a != null;
            detailTitle.Visible = have;
            detailNote.Visible = have && (a.Note.Length > 0 || a.TestedOn.Length > 0);
            detailWarning.Visible = have && a.Warning.Length > 0;
            detailSource.Visible = have;
            install.Visible = open.Visible = page.Visible = have;
            if (!have)
            {
                details.Text = "Click an app to see what it does. Every app here is open source and comes from its developer's own " +
                               "GitHub releases; Debloater installs it only if it's signed with that developer's key.";
                return;
            }
            string ver;
            bool installed = versions.TryGetValue(a.Package, out ver);
            detailTitle.Text = a.Name;
            details.Text = a.Summary + "\n\n" + a.Uses + (a.NeedsShizuku && shizuku.Version == null ? "\n\nInstall Shizuku first (above)." : "");
            detailNote.Text = (a.Note + (a.TestedOn.Length > 0 ? (a.Note.Length > 0 ? "\n\n" : "") + "Tested on: " + a.TestedOn : "")).Trim();
            detailWarning.Text = "⚠  " + a.Warning;
            detailSource.Text = "From github.com/" + a.Repo + " · by " + a.Developer + " · " + a.License +
                                (installed ? "\nOn this phone: " + ver : "");
            install.Text = installed ? "Update / reinstall" : "Install";
            install.Enabled = !(Owner.Device.Sdk > 0 && a.MinSdk > Owner.Device.Sdk);
            open.Enabled = installed;
        }

        async Task InstallClickedAsync()
        {
            PowerApp a = Selected();
            if (a == null) return;
            if (a.Warning.Length > 0 &&
                MessageBox.Show(Owner, a.Warning + "\n\nInstall " + a.Name + "?", a.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await InstallAsync(a, false);
            await RefreshAsync();
        }

        async Task InstallShizukuAsync(PowerApp build)
        {
            if (Owner.Working) return;
            string other = build == PowerApps.ForkShizuku ? "official" : "thedjchi's build";
            if (shizuku.Version != null && shizuku.Build != (build == PowerApps.ForkShizuku ? "thedjchi's build" : "official"))
            {
                if (MessageBox.Show(Owner, "This phone has Shizuku's " + (shizuku.Build.Length > 0 ? shizuku.Build : other) + ". Android only lets one be installed, " +
                                           "so Debloater removes it first. Apps you allowed in Shizuku will ask again.\n\nReplace it with " + build.Name + "?",
                        "Shizuku", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                string s = Owner.Serial;
                ActionResult u = await RunAsync("Removing the other Shizuku...", report => Phone.Execute(s, Shizuku.Package, false, AppAction.Uninstall));
                History.Write(Owner.Device, AppAction.Uninstall, Shizuku.Package, "Shizuku (" + shizuku.Build + ")", u);
                if (!u.Ok)
                {
                    MessageBox.Show(Owner, "Couldn't remove the other Shizuku:\n\n" + u.Message, "Shizuku", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            if (await InstallAsync(build, false)) await StartShizukuAsync();
            else await RefreshAsync();
        }

        async Task StartShizukuAsync()
        {
            string s = Owner.Serial;
            ActionResult r = await RunAsync("Starting Shizuku...", report => Shizuku.Start(s));
            Owner.Log((r.Ok ? "OK     " : "FAILED ") + "Start Shizuku" + (r.Ok ? "" : " — " + r.Message));
            if (!r.Ok) MessageBox.Show(Owner, "Shizuku didn't start:\n\n" + r.Message, "Shizuku", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            await RefreshAsync();
        }
    }

    // =========================================================================================
    // Device owner
    // =========================================================================================

    class OwnerTab : AppTabBase
    {
        readonly Label status, checks;
        readonly Dictionary<string, Button> setup = new Dictionary<string, Button>();
        OwnerState state;
        readonly Dictionary<string, string> versions = new Dictionary<string, string>();

        public OwnerTab(AdvancedForm owner)
            : base(owner, "Device owner")
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            int w = S(960);
            panel.Controls.Add(TextLabel("Device owner", Theme.Accent, 11.5f, true, w));
            panel.Controls.Add(TextLabel(
                "A device owner is the app companies use to manage work phones. Made the device owner, OwnDroid or Dhizuku get powers " +
                "no other app has without root: fully hide apps, stop apps being uninstalled, give or deny any permission without asking, " +
                "turn off the camera or USB, lock the phone to one app, and more.", Theme.Ink, 9.75f, false, w));
            status = TextLabel("Reading...", Theme.Ink, 10.5f, true, w);
            panel.Controls.Add(status);
            checks = TextLabel("", Theme.Ink, 9.75f, false, w);
            panel.Controls.Add(checks);

            foreach (PowerApp a in DeviceOwner.Apps)
            {
                var row = new TableLayoutPanel
                {
                    ColumnCount = 2, AutoSize = true, MinimumSize = new Size(w, 0), MaximumSize = new Size(w, 0),
                    Margin = new Padding(0, S(10), 0, 0), BackColor = Color.White, Padding = new Padding(S(10))
                };
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
                text.Controls.Add(TextLabel(a.Name, Theme.Ink, 10.5f, true, S(700)));
                text.Controls.Add(TextLabel(a.Summary, Theme.Ink, 9.5f, false, S(700)));
                text.Controls.Add(TextLabel("From github.com/" + a.Repo + " · by " + a.Developer + " · " + a.License, Theme.Muted, 8.75f, false, S(700)));
                var b = Theme.MakeButton("Set up " + a.Name, Theme.Accent, Color.White, false);
                b.Anchor = AnchorStyles.Right;
                PowerApp app = a;
                b.Click += async delegate { if (!Owner.Working) await SetupClickedAsync(app); };
                setup[a.Package] = b;
                row.Controls.Add(text, 0, 0);
                row.Controls.Add(b, 1, 0);
                panel.Controls.Add(row);
            }
            panel.Controls.Add(TextLabel(
                "\nTo undo it later, open the app on the phone and use its option to stop being the device owner, then uninstall it. " +
                "Android doesn't let Debloater or anyone else remove a device owner from outside; if the app itself can't, only a " +
                "factory reset can.", Theme.Muted, 9.25f, false, w));
            var refresh = Theme.MakeButton("↻ Check again", Color.White, Theme.Ink, true);
            refresh.Click += async delegate { if (!Owner.Working) await RefreshAsync(); };
            panel.Controls.Add(refresh);
            Controls.Add(panel);
        }

        protected override async Task RefreshAsync()
        {
            string s = Owner.Serial;
            try
            {
                state = await RunAsync("Checking the phone...", report =>
                {
                    OwnerState st = DeviceOwner.Read(s);
                    foreach (PowerApp a in DeviceOwner.Apps)
                    {
                        string v = PowerInstall.InstalledVersion(s, a.Package);
                        lock (versions)
                        {
                            if (v != null) versions[a.Package] = v;
                            else versions.Remove(a.Package);
                        }
                    }
                    return st;
                });
                Owner.SetStatus("");
            }
            catch (Exception ex)
            {
                Owner.SetStatus("Couldn't read the phone: " + ex.Message);
                return;
            }
            Fill();
        }

        PowerApp OwnerApp()
        {
            return state == null || state.OwnerPackage == null ? null : DeviceOwner.Apps.FirstOrDefault(a => a.Package == state.OwnerPackage);
        }

        void Fill()
        {
            PowerApp current = OwnerApp();
            status.Text = state.OwnerPackage == null ? "This phone has no device owner."
                : "Device owner: " + (current != null ? current.Name : state.OwnerPackage) + ".";
            status.ForeColor = state.OwnerPackage == null ? Theme.Ink : Theme.Good;

            var lines = new List<string>();
            if (state.OwnerPackage == null)
            {
                if (state.ExtraUsers.Count == 0) lines.Add("✔  The phone has only one user.");
                else
                    lines.Add("✖  The phone has other users: " + string.Join(", ", state.ExtraUsers.ToArray()) + ". Android refuses a device owner " +
                              "until they're gone: delete cloned apps (app cloning), the work profile and the private space in Settings, then press Check again.");
                if (state.AccountTypes.Count == 0) lines.Add("✔  No accounts are signed in.");
                else
                    lines.Add("⚠  Signed-in accounts: " + string.Join(", ", state.AccountTypes.Distinct().ToArray()) + ". Android normally refuses then; " +
                              "Debloater uses a workaround, so you don't have to sign out. If Android still refuses, sign out, set it up, and sign in again.");
                if (state.ColorOS) lines.Add("ⓘ  realme, OPPO and OnePlus phones only accept the test-key build, so Debloater installs that one.");
                if (state.Miui) lines.Add("ⓘ  Xiaomi: first turn on Developer options › \"USB debugging (Security settings)\".");
                if (state.Samsung) lines.Add("⚠  Samsung phones usually refuse a device owner set up this way.");
            }
            checks.Text = string.Join("\n", lines.ToArray());

            foreach (PowerApp a in DeviceOwner.Apps)
            {
                Button b = setup[a.Package];
                if (state.OwnerPackage == a.Package)
                {
                    b.Text = "Open " + a.Name;
                    b.Enabled = true;
                }
                else
                {
                    b.Text = (versions.ContainsKey(a.Package) ? "Make " : "Install and make ") + a.Name + " the owner";
                    b.Enabled = state.OwnerPackage == null && state.ExtraUsers.Count == 0;
                }
            }
        }

        async Task SetupClickedAsync(PowerApp app)
        {
            if (state == null) return;
            if (state.OwnerPackage == app.Package)
            {
                await OpenOnPhone(app.Package);
                return;
            }
            string text = "Make " + app.Name + " the device owner of this phone?\n\n" +
                          "• It gets powers over the whole phone. Only do this with an app you trust.\n" +
                          "• Settings and the lock screen may say the phone is managed by an organization.\n" +
                          "• You can't uninstall " + app.Name + " until you turn off device owner inside it. If that ever fails, only a factory reset removes it." +
                          (state.AccountTypes.Count > 0 ? "\n• Because accounts are signed in, Debloater briefly marks the phone's setup as unfinished, then finished again." : "");
            if (MessageBox.Show(Owner, text, "Device owner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            if (!versions.ContainsKey(app.Package) && !await InstallAsync(app, state.ColorOS))
            {
                await RefreshAsync();
                return;
            }

            string s = Owner.Serial;
            bool accounts = state.AccountTypes.Count > 0;
            ActionResult r = await RunAsync("Making " + app.Name + " the device owner...", report =>
            {
                string receiver = DeviceOwner.FindReceiver(s, app.Package);
                if (receiver == null) return ActionResult.Fail(app.Name + " isn't installed properly (no device-admin part found). Install it again.");
                return DeviceOwner.Activate(s, receiver, accounts);
            });
            History.Write(Owner.Device, AppAction.Tweak, app.Package, "Device owner: " + app.Name, r);
            Owner.Log((r.Ok ? "OK     " : "FAILED ") + "Device owner: " + app.Name + (r.Ok ? "" : " — " + r.Message));
            Owner.SetStatus("");
            if (r.Ok)
            {
                MessageBox.Show(Owner, app.Name + " is now the device owner. It opens on the phone now.", "Device owner",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                await OpenOnPhone(app.Package);
            }
            else
            {
                MessageBox.Show(Owner, "Android didn't accept " + app.Name + " as device owner:\n\n" + r.Message, "Device owner",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            await RefreshAsync();
        }
    }
}
