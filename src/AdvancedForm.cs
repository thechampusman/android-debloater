using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>
    /// Advanced phone controls in one window: hidden settings, feature flags and overlays. Every change is
    /// remembered, so "Undo all tweaks" (in Tweaks) puts it back.
    /// </summary>
    class AdvancedForm : Form
    {
        internal readonly string Serial;
        internal readonly DeviceInfo Device;
        internal readonly Action<string> Log;
        readonly TabControl tabs;
        readonly Label status;
        internal bool Working;

        static int S(int px)
        {
            return Theme.S(px);
        }

        public AdvancedForm(string serial, DeviceInfo device, Action<string> log)
        {
            Serial = serial;
            Device = device;
            Log = log;

            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Advanced — " + device.Name;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(1040), S(720));
            MinimumSize = new Size(S(760), S(460));
            ShowInTaskbar = false;
            MinimizeBox = false;

            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(S(14), S(5)) };
            tabs.TabPages.Add(new SettingsTab(this));
            tabs.TabPages.Add(new FlagsTab(this));
            tabs.TabPages.Add(new OverlaysTab(this));
            tabs.TabPages.Add(new AppsTab(this));
            tabs.TabPages.Add(new OwnerTab(this));
            tabs.TabPages.Add(new ModulesTab(this));
            tabs.Selecting += delegate(object s, TabControlCancelEventArgs e) { if (Working) e.Cancel = true; };
            tabs.SelectedIndexChanged += async delegate { await CurrentTab().EnsureLoadedAsync(); };

            var bottom = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(S(14), S(8), S(12), S(10))
            };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status = new Label { AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(S(4), 0, S(8), 0) };
            var close = Theme.MakeButton("Close", Theme.Accent, Color.White, false);
            close.Anchor = AnchorStyles.Right;
            close.Click += delegate { Close(); };
            bottom.Controls.Add(status, 0, 0);
            bottom.Controls.Add(close, 1, 0);
            CancelButton = close;

            Controls.Add(tabs);
            Controls.Add(bottom);
        }

        IAdvancedTab CurrentTab()
        {
            return (IAdvancedTab)tabs.SelectedTab;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            await CurrentTab().EnsureLoadedAsync();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (Working) e.Cancel = true; // finish the change on the phone first
            base.OnFormClosing(e);
        }

        internal void SetStatus(string text)
        {
            status.Text = text ?? "";
        }

        /// <summary>
        /// Runs one change on the phone: remembers the value from before Debloater's first change, writes the
        /// new one, logs it, and forgets the record when the value is back to the original.
        /// </summary>
        internal async Task<ActionResult> ChangeAsync(string id, string label, string before, string after, string beforeText, string afterText,
            Func<ActionResult> write)
        {
            TweakStore.Remember(Device.DeviceId, id, label, before);
            Working = true;
            UseWaitCursor = true;
            SetStatus("Changing " + label + "...");
            ActionResult r;
            try { r = await Task.Run(write); }
            catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
            string change = label + ": " + beforeText + " → " + afterText;
            History.Write(Device, AppAction.Tweak, "", change, r);
            Log((r.Ok ? "OK     " : "FAILED ") + change + (r.Ok ? "" : " — " + r.Message));
            string original = TweakStore.Original(Device.DeviceId, id);
            if (r.Ok ? original == after : original == before) TweakStore.Forget(Device.DeviceId, id);
            Working = false;
            UseWaitCursor = false;
            SetStatus(r.Ok ? "Changed " + label + "." : "");
            if (!r.Ok)
                MessageBox.Show(this, "Couldn't change " + label + ":\n\n" + r.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return r;
        }

        internal HashSet<string> ChangedIds()
        {
            return new HashSet<string>(TweakStore.All(Device.DeviceId).Select(x => x.Id));
        }

        internal static string Show(string value)
        {
            return value == null ? "?" : (value == Tweak.Unset ? "(not set)" : value);
        }
    }

    /// <summary>A tab with an intro, a search box, a list and buttons. Loads when first opened.</summary>
    /// <summary>A tab of the Advanced window; it reads from the phone the first time it's opened.</summary>
    interface IAdvancedTab
    {
        Task EnsureLoadedAsync();
    }

    abstract class SwitchTab : TabPage, IAdvancedTab
    {
        protected readonly AdvancedForm Owner;
        protected readonly ListView List;
        protected readonly TextBox Search;
        protected readonly CheckBox OnlyChanged;
        protected readonly FlowLayoutPanel Buttons;
        protected readonly FlowLayoutPanel Header;
        protected readonly Label Banner;
        bool loaded;
        protected bool Filling;

        protected static int S(int px)
        {
            return Theme.S(px);
        }

        protected SwitchTab(AdvancedForm owner, string title, string intro, string[] columns, int[] widths)
        {
            Owner = owner;
            Text = title;
            BackColor = Theme.Surface;
            Padding = new Padding(S(12));

            Header = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 0, 0, S(8))
            };
            var introLabel = new Label { Text = intro, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(S(980), 0), ForeColor = Theme.Ink, Margin = new Padding(0, 0, 0, S(8)) };
            Banner = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                Visible = false,
                MaximumSize = new Size(S(980), 0),
                BackColor = Color.FromArgb(254, 243, 199),
                ForeColor = Color.FromArgb(120, 53, 15),
                Padding = new Padding(S(10), S(6), S(10), S(6)),
                Margin = new Padding(0, 0, 0, S(8))
            };
            var searchRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            Search = new TextBox { Width = S(420), Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, 0, S(12), 0) };
            Search.HandleCreated += delegate { NativeMethods.SendMessage(Search.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1, "Search..."); };
            var timer = new Timer { Interval = 250 };
            timer.Tick += delegate { timer.Stop(); Fill(); };
            Search.TextChanged += delegate { timer.Stop(); timer.Start(); };
            OnlyChanged = new CheckBox { Text = "Only what Debloater changed", AutoSize = true, Margin = new Padding(0, S(4), S(12), 0) };
            OnlyChanged.CheckedChanged += delegate { Fill(); };
            searchRow.Controls.AddRange(new Control[] { Search, OnlyChanged });
            Header.Controls.AddRange(new Control[] { introLabel, Banner, searchRow });

            List = new BufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.75f),
                ShowItemToolTips = true
            };
            for (int i = 0; i < columns.Length; i++) List.Columns.Add(columns[i], S(widths[i]));
            List.SelectedIndexChanged += delegate { UpdateButtons(); };

            Buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(0, S(8), 0, 0) };

            Controls.Add(List);
            Controls.Add(Header);
            Controls.Add(Buttons);
        }

        protected Button AddButton(string text, Action onClick)
        {
            Button b = Theme.MakeButton(text, Color.White, Theme.Ink, true);
            b.Click += delegate { if (!Owner.Working) onClick(); };
            Buttons.Controls.Add(b);
            return b;
        }

        public async Task EnsureLoadedAsync()
        {
            if (loaded) return;
            loaded = true;
            await ReloadAsync();
        }

        protected async Task ReloadAsync()
        {
            Owner.Working = true;
            Owner.UseWaitCursor = true;
            Owner.SetStatus("Reading from the phone...");
            string error = null;
            try { await LoadDataAsync(); }
            catch (Exception ex) { error = ex.Message; }
            Owner.Working = false;
            Owner.UseWaitCursor = false;
            Owner.SetStatus(error == null ? "" : "Couldn't read it: " + error);
            Fill();
        }

        protected abstract Task LoadDataAsync();
        protected abstract void Fill();
        protected abstract void UpdateButtons();

        protected bool MatchesSearch(params string[] fields)
        {
            string q = Search.Text.Trim();
            if (q.Length == 0) return true;
            foreach (string part in q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!fields.Any(f => f != null && f.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)) return false;
            }
            return true;
        }

        protected object SelectedTag()
        {
            return List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag : null;
        }
    }

    // =========================================================================================
    // Hidden settings
    // =========================================================================================

    class SettingsTab : SwitchTab
    {
        List<SettingEntry> all = new List<SettingEntry>();
        readonly Button change, reset, delete;

        public SettingsTab(AdvancedForm owner)
            : base(owner, "Hidden settings",
                "Every setting Android keeps in its settings tables, including the many that Settings never shows. " +
                "Only change what you understand: a wrong value can break a feature until it's put back. " +
                "Undo all tweaks (in Tweaks) puts back everything Debloater changed.",
                new[] { "Setting", "Table", "Value" }, new[] { 380, 80, 460 })
        {
            change = AddButton("Change value...", ChangeClicked);
            reset = AddButton("Put back original", ResetClicked);
            delete = AddButton("Remove...", DeleteClicked);
            AddButton("Add a setting...", AddClicked);
            AddButton("↻ Refresh", async delegate { await ReloadAsync(); });
            List.DoubleClick += delegate { if (!Owner.Working) ChangeClicked(); };
        }

        protected override async Task LoadDataAsync()
        {
            string s = Owner.Serial;
            bool blocked = false;
            all = await Task.Run(() =>
            {
                blocked = Tweaks.SettingsBlocked(s);
                return SystemSwitches.ListSettings(s);
            });
            Banner.Text = "This phone blocks changing settings over ADB. On realme, OPPO and OnePlus, open Settings › Additional settings › " +
                          "Developer options and turn on \"Disable permission monitoring\", then press Refresh.";
            Banner.Visible = blocked;
        }

        protected override void Fill()
        {
            HashSet<string> changed = Owner.ChangedIds();
            Filling = true;
            List.BeginUpdate();
            List.Items.Clear();
            foreach (SettingEntry e in all.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
            {
                bool mine = changed.Contains(SystemSwitches.SettingPrefix + e.Table + ":" + e.Key);
                if (OnlyChanged.Checked && !mine) continue;
                if (!MatchesSearch(e.Key, e.Value, e.Table)) continue;
                var item = new ListViewItem(new[] { e.Key, e.Table, AdvancedForm.Show(e.Value) }) { Tag = e, ToolTipText = e.Table + "/" + e.Key + " = " + AdvancedForm.Show(e.Value) };
                if (mine) item.Font = new Font(List.Font, FontStyle.Bold);
                List.Items.Add(item);
            }
            // Settings Debloater removed don't show up in the list any more, but can still be put back.
            foreach (TweakRecord r in TweakStore.All(Owner.Device.DeviceId).Where(x => x.Id.StartsWith(SystemSwitches.SettingPrefix)))
            {
                string rest = r.Id.Substring(SystemSwitches.SettingPrefix.Length);
                int colon = rest.IndexOf(':');
                if (colon <= 0) continue;
                string table = rest.Substring(0, colon), key = rest.Substring(colon + 1);
                if (all.Any(x => x.Table == table && x.Key == key)) continue;
                if (!MatchesSearch(key, table)) continue;
                var e = new SettingEntry { Table = table, Key = key, Value = Tweak.Unset };
                var item = new ListViewItem(new[] { key, table, "(removed)" }) { Tag = e, Font = new Font(List.Font, FontStyle.Bold) };
                List.Items.Add(item);
            }
            List.EndUpdate();
            Filling = false;
            UpdateButtons();
        }

        protected override void UpdateButtons()
        {
            var e = SelectedTag() as SettingEntry;
            change.Enabled = e != null;
            delete.Enabled = e != null && e.Value != Tweak.Unset;
            reset.Enabled = e != null && TweakStore.Original(Owner.Device.DeviceId, Id(e)) != null;
        }

        static string Id(SettingEntry e)
        {
            return SystemSwitches.SettingPrefix + e.Table + ":" + e.Key;
        }

        async Task SetAsync(SettingEntry e, string value)
        {
            string s = Owner.Serial, table = e.Table, key = e.Key;
            string before = e.Value ?? Tweak.Unset;
            ActionResult r = await Owner.ChangeAsync(Id(e), "Setting " + table + "/" + key, before, value,
                AdvancedForm.Show(before), AdvancedForm.Show(value), () => SystemSwitches.PutSetting(s, table, key, value));
            if (r.Ok)
            {
                string now;
                try { now = await Task.Run(() => SystemSwitches.GetSetting(s, table, key)); }
                catch (Exception) { now = value; }
                e.Value = now;
                if (now != Tweak.Unset && !all.Contains(e)) all.Add(e);
                if (now == Tweak.Unset) all.Remove(e);
            }
            Fill();
        }

        async void ChangeClicked()
        {
            var e = SelectedTag() as SettingEntry;
            if (e == null) return;
            string v = InputPrompt.Ask(Owner, "Change setting", e.Table + "/" + e.Key + "\nNew value:", e.Value == Tweak.Unset ? "" : e.Value);
            if (v == null || v == e.Value) return;
            await SetAsync(e, v);
        }

        async void ResetClicked()
        {
            var e = SelectedTag() as SettingEntry;
            if (e == null) return;
            string original = TweakStore.Original(Owner.Device.DeviceId, Id(e));
            if (original == null) return;
            await SetAsync(e, original);
        }

        async void DeleteClicked()
        {
            var e = SelectedTag() as SettingEntry;
            if (e == null) return;
            if (MessageBox.Show(Owner, "Remove " + e.Table + "/" + e.Key + "?\n\nThe phone then uses its built-in default for it.", "Remove setting",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await SetAsync(e, Tweak.Unset);
        }

        async void AddClicked()
        {
            string name = InputPrompt.Ask(Owner, "Add a setting", "Table and name, for example global/enable_freeform_support:", "");
            if (name == null) return;
            name = name.Trim();
            int slash = name.IndexOf('/');
            string table = slash > 0 ? name.Substring(0, slash).Trim().ToLowerInvariant() : "";
            string key = slash > 0 ? name.Substring(slash + 1).Trim() : "";
            if (!SystemSwitches.Tables.Contains(table) || key.Length == 0)
            {
                MessageBox.Show(Owner, "Write it as table/name, where table is global, secure or system.", "Add a setting");
                return;
            }
            SettingEntry existing = all.FirstOrDefault(x => x.Table == table && x.Key == key);
            string v = InputPrompt.Ask(Owner, "Add a setting", table + "/" + key + "\nValue:", existing != null ? existing.Value : "");
            if (v == null) return;
            await SetAsync(existing ?? new SettingEntry { Table = table, Key = key, Value = Tweak.Unset }, v);
        }
    }

    // =========================================================================================
    // Feature flags
    // =========================================================================================

    class FlagsTab : SwitchTab
    {
        List<FlagEntry> all = new List<FlagEntry>();
        readonly Button change, reset, delete;
        readonly CheckBox keep;
        string syncMode;

        public FlagsTab(AdvancedForm owner)
            : base(owner, "Feature flags",
                "Switches Android and Google use to turn features on and off, often before they're finished. " +
                "Turning on an unfinished feature can make parts of the phone misbehave. " +
                "Undo all tweaks (in Tweaks) puts back everything Debloater changed.",
                new[] { "Flag", "Group", "Value" }, new[] { 420, 200, 300 })
        {
            keep = new CheckBox
            {
                Text = "Keep my changes (stop Google and the phone maker changing flags in the background)",
                AutoSize = true,
                Margin = new Padding(0, S(8), 0, 0)
            };
            keep.CheckedChanged += async delegate { await KeepChangedAsync(); };
            Header.Controls.Add(keep);
            change = AddButton("Change value...", ChangeClicked);
            reset = AddButton("Put back original", ResetClicked);
            delete = AddButton("Remove...", DeleteClicked);
            AddButton("Add a flag...", AddClicked);
            AddButton("↻ Refresh", async delegate { await ReloadAsync(); });
            List.DoubleClick += delegate { if (!Owner.Working) ChangeClicked(); };
        }

        protected override async Task LoadDataAsync()
        {
            string s = Owner.Serial;
            string mode = null;
            all = await Task.Run(() =>
            {
                mode = SystemSwitches.GetFlagSync(s);
                return SystemSwitches.ListFlags(s);
            });
            syncMode = mode;
            Filling = true;
            keep.Enabled = mode != null;
            keep.Checked = mode == "persistent";
            Filling = false;
            Banner.Text = "This phone didn't list any feature flags.";
            Banner.Visible = all.Count == 0;
        }

        async Task KeepChangedAsync()
        {
            if (Filling || syncMode == null) return;
            string want = keep.Checked ? "persistent" : "none";
            if (want == syncMode) return;
            string s = Owner.Serial, before = syncMode;
            ActionResult r = await Owner.ChangeAsync(SystemSwitches.SyncId, "Keep feature-flag changes", before, want, before, want,
                () => SystemSwitches.SetFlagSync(s, want));
            if (r.Ok) syncMode = want;
            Filling = true;
            keep.Checked = syncMode == "persistent";
            Filling = false;
        }

        protected override void Fill()
        {
            HashSet<string> changed = Owner.ChangedIds();
            Filling = true;
            List.BeginUpdate();
            List.Items.Clear();
            foreach (FlagEntry e in all.OrderBy(x => x.Namespace).ThenBy(x => x.Name))
            {
                bool mine = changed.Contains(SystemSwitches.FlagPrefix + e.Id);
                if (OnlyChanged.Checked && !mine) continue;
                if (!MatchesSearch(e.Name, e.Namespace, e.Value)) continue;
                var item = new ListViewItem(new[] { e.Name, e.Namespace, e.Value }) { Tag = e, ToolTipText = e.Id + " = " + e.Value };
                if (mine) item.Font = new Font(List.Font, FontStyle.Bold);
                List.Items.Add(item);
            }
            List.EndUpdate();
            Filling = false;
            UpdateButtons();
        }

        protected override void UpdateButtons()
        {
            var e = SelectedTag() as FlagEntry;
            change.Enabled = e != null;
            delete.Enabled = e != null && e.Value != Tweak.Unset;
            reset.Enabled = e != null && TweakStore.Original(Owner.Device.DeviceId, SystemSwitches.FlagPrefix + e.Id) != null;
        }

        async Task SetAsync(FlagEntry e, string value)
        {
            string s = Owner.Serial, ns = e.Namespace, name = e.Name;
            string before = e.Value ?? Tweak.Unset;
            ActionResult r = await Owner.ChangeAsync(SystemSwitches.FlagPrefix + e.Id, "Flag " + e.Id, before, value,
                AdvancedForm.Show(before), AdvancedForm.Show(value), () => SystemSwitches.PutFlag(s, ns, name, value));
            if (r.Ok)
            {
                string now;
                try { now = await Task.Run(() => SystemSwitches.GetFlag(s, ns, name)); }
                catch (Exception) { now = value; }
                e.Value = now;
                if (!all.Contains(e)) all.Add(e);
            }
            Fill();
        }

        async void ChangeClicked()
        {
            var e = SelectedTag() as FlagEntry;
            if (e == null) return;
            string v = InputPrompt.Ask(Owner, "Change flag", e.Id + "\nNew value:", e.Value == Tweak.Unset ? "" : e.Value);
            if (v == null || v == e.Value) return;
            await SetAsync(e, v);
        }

        async void ResetClicked()
        {
            var e = SelectedTag() as FlagEntry;
            if (e == null) return;
            string original = TweakStore.Original(Owner.Device.DeviceId, SystemSwitches.FlagPrefix + e.Id);
            if (original == null) return;
            await SetAsync(e, original);
        }

        async void DeleteClicked()
        {
            var e = SelectedTag() as FlagEntry;
            if (e == null) return;
            if (MessageBox.Show(Owner, "Remove flag " + e.Id + "?\n\nThe phone then uses its built-in default.", "Remove flag",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            await SetAsync(e, Tweak.Unset);
        }

        async void AddClicked()
        {
            string name = InputPrompt.Ask(Owner, "Add a flag", "Group and name, for example systemui/some_flag:", "");
            if (name == null) return;
            name = name.Trim();
            int slash = name.IndexOf('/');
            if (slash <= 0 || slash == name.Length - 1)
            {
                MessageBox.Show(Owner, "Write it as group/name.", "Add a flag");
                return;
            }
            string ns = name.Substring(0, slash).Trim(), flag = name.Substring(slash + 1).Trim();
            FlagEntry existing = all.FirstOrDefault(x => x.Namespace == ns && x.Name == flag);
            string v = InputPrompt.Ask(Owner, "Add a flag", ns + "/" + flag + "\nValue:", existing != null ? existing.Value : "");
            if (v == null) return;
            await SetAsync(existing ?? new FlagEntry { Namespace = ns, Name = flag, Value = Tweak.Unset }, v);
        }
    }

    // =========================================================================================
    // Overlays
    // =========================================================================================

    class OverlaysTab : SwitchTab
    {
        List<OverlayEntry> all = new List<OverlayEntry>();

        public OverlaysTab(AdvancedForm owner)
            : base(owner, "Overlays",
                "Overlays restyle the system and apps: navigation modes, icon shapes, fonts, accent colors and more, " +
                "including hidden ones from the phone maker. Tick to turn one on, untick to turn it off. " +
                "Greyed ones are fixed by the system.",
                new[] { "Overlay", "Changes", "What it is" }, new[] { 430, 260, 240 })
        {
            List.CheckBoxes = true;
            List.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                if (Filling) return;
                var o = List.Items[e.Index].Tag as OverlayEntry;
                if (o == null || !o.Mutable || Owner.Working) e.NewValue = e.CurrentValue;
            };
            List.ItemChecked += async delegate(object s, ItemCheckedEventArgs e) { await CheckedAsync(e.Item); };
            AddButton("↻ Refresh", async delegate { await ReloadAsync(); });
        }

        protected override async Task LoadDataAsync()
        {
            string s = Owner.Serial;
            all = await Task.Run(() => SystemSwitches.ListOverlays(s));
            Banner.Text = "This phone didn't list any overlays.";
            Banner.Visible = all.Count == 0;
        }

        public static string Kind(OverlayEntry o)
        {
            string p = o.Package.ToLowerInvariant();
            if (o.Fabricated) return "Made by an app";
            if (p.Contains("display.cutout.emulation")) return "Simulated screen notch";
            if (p.Contains("systemui.navbar")) return "Navigation mode";
            if (p.Contains("theme.icon") || p.Contains("iconpack")) return "Icon shape or style";
            if (p.Contains("theme.font") || p.Contains(".font.")) return "Font";
            if (p.Contains("theme.color") || p.Contains("accent")) return "Accent color";
            if (p.Contains("roundedcorner") || p.Contains("rounded")) return "Rounded corners";
            if (p.Contains("darktheme") || p.Contains("dark")) return "Dark theme";
            if (p.Contains(".emulation.")) return "Screen shape of another phone";
            if (p.Contains("auto_generated_rro")) return "Phone maker's settings";
            if (p.Contains("gestural") || p.Contains("navbar") || p.Contains("navigation")) return "Navigation";
            if (p.Contains("statusbar") || p.Contains("status_bar")) return "Status bar";
            return "";
        }

        protected override void Fill()
        {
            HashSet<string> changed = Owner.ChangedIds();
            Filling = true;
            List.BeginUpdate();
            List.Items.Clear();
            foreach (OverlayEntry o in all.OrderBy(x => x.Target).ThenBy(x => x.Package))
            {
                bool mine = changed.Contains(SystemSwitches.OverlayPrefix + o.Package);
                if (OnlyChanged.Checked && !mine) continue;
                string kind = Kind(o);
                if (!MatchesSearch(o.Package, o.Target, kind)) continue;
                var item = new ListViewItem(new[] { o.Package, o.Target ?? "", kind }) { Tag = o, Checked = o.Enabled, ToolTipText = o.Package };
                if (!o.Mutable) item.ForeColor = Theme.Muted;
                if (mine) item.Font = new Font(List.Font, FontStyle.Bold);
                List.Items.Add(item);
            }
            List.EndUpdate();
            Filling = false;
        }

        protected override void UpdateButtons()
        {
        }

        async Task CheckedAsync(ListViewItem item)
        {
            var o = item.Tag as OverlayEntry;
            if (Filling || o == null || !o.Mutable || item.Checked == o.Enabled) return;
            bool want = item.Checked;
            if (!want && !Owner.ChangedIds().Contains(SystemSwitches.OverlayPrefix + o.Package) &&
                MessageBox.Show(Owner, "The phone turned " + o.Package + " on itself. Turning it off can change how the phone looks or works " +
                                       "until it's turned back on.\n\nTurn it off?", "Overlay", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                Fill();
                return;
            }
            string s = Owner.Serial, pkg = o.Package;
            ActionResult r = await Owner.ChangeAsync(SystemSwitches.OverlayPrefix + pkg, "Overlay " + pkg, o.Enabled ? "1" : "0", want ? "1" : "0",
                o.Enabled ? "on" : "off", want ? "on" : "off", () => SystemSwitches.SetOverlay(s, pkg, want));
            if (r.Ok) o.Enabled = want;
            Fill();
        }
    }
}
