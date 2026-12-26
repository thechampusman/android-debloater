using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>
    /// One app's advanced controls: internet access, hidden permissions (app ops) and permissions only ADB can give.
    /// Every change is remembered, so "Undo all tweaks" puts it back.
    /// </summary>
    class AppControlsForm : Form
    {
        enum Kind
        {
            Internet,
            Op,
            Permission
        }

        class Row
        {
            public Kind Kind;
            public OpInfo Op;
            public AppPermission Perm;
            public ComboBox Combo;
            public Label Note;
            public string Current;   // raw value on the phone: op mode, or "1"/"0"
            public bool UidLevel;    // the op's app-wide mode is the one in effect
        }

        class Item
        {
            public string Text;
            public string Value;

            public override string ToString()
            {
                return Text;
            }
        }

        readonly string serial;
        readonly DeviceInfo device;
        readonly AppEntry app;
        readonly Action<string> log;
        readonly TableLayoutPanel table;
        readonly Panel scroller;
        readonly Label status;
        readonly List<Row> rows = new List<Row>();
        readonly List<Label> wrapLabels = new List<Label>();
        bool working, suppress;

        /// <summary>Whether the app may run in the background after the window closes; null = not changed here.</summary>
        public bool? BackgroundRestricted { get; private set; }

        static int S(int px)
        {
            return Theme.S(px);
        }

        public AppControlsForm(string serial, DeviceInfo device, AppEntry app, Action<string> log)
        {
            this.serial = serial;
            this.device = device;
            this.app = app;
            this.log = log;

            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "App controls — " + app.Label;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(780), S(660));
            MinimumSize = new Size(S(620), S(400));
            ShowInTaskbar = false;
            MinimizeBox = false;

            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(58),
                Padding = new Padding(S(18), S(12), S(18), 0),
                ForeColor = Theme.Ink,
                UseMnemonic = false,
                Text = "Controls Android keeps hidden, for " + app.Label + ". Changes apply right away; " +
                       "Undo all tweaks (in Tweaks) puts them back."
            };

            scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(S(18), 0, S(18), S(8)) };
            table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = Padding.Empty
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(250)));
            scroller.Controls.Add(table);
            scroller.Resize += delegate { FitLabels(); };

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

            Controls.Add(scroller);
            Controls.Add(intro);
            Controls.Add(bottom);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            await LoadAsync();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working) e.Cancel = true; // finish the change on the phone first
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            string s = serial;
            Task.Run(() => Phone.Cleanup(s));
        }

        // =====================================================================================
        // Loading
        // =====================================================================================

        async Task LoadAsync()
        {
            working = true;
            UseWaitCursor = true;
            status.Text = "Reading " + app.Label + "'s settings from the phone...";
            List<AppPermission> perms = null;
            AppControls.OpModes ops = null;
            AppControls.NetState net = AppControls.NetState.Unsupported;
            string netError = null;
            int sdk = device.Sdk;
            string permError = null, opError = null;
            bool blocked = false; // realme/OPPO/OnePlus "permission monitoring" also blocks app-op and permission changes
            string s = serial, pkg = app.Package;
            await Task.Run(() =>
            {
                try
                {
                    ActionResult h = Phone.PrepareHelper(s);
                    if (!h.Ok) throw new InvalidOperationException(h.Message);
                    perms = AppControls.ReadPermissions(s, pkg);
                }
                catch (Exception ex) { permError = ex.Message; }
                try { ops = AppControls.ReadOps(s, pkg); }
                catch (Exception ex) { opError = ex.Message; }
                try { net = AppControls.ReadNetworking(s, pkg, sdk); }
                catch (Exception ex) { netError = ex.Message; }
                try { blocked = Tweaks.SettingsBlocked(s); }
                catch (Exception) { blocked = false; }
            });
            if (IsDisposed) return;

            var requested = new HashSet<string>(perms != null ? perms.Select(p => p.Name) : Enumerable.Empty<string>());
            table.SuspendLayout();

            // ---- internet
            AddSection("Internet");
            Label netNote;
            var netCombo = AddRow("Internet access",
                "When blocked, the app can't use Wi-Fi or mobile data at all. Android forgets this when the phone restarts; " +
                "Debloater blocks it again the next time the phone connects.", out netNote);
            var netRow = new Row { Kind = Kind.Internet, Combo = netCombo, Note = netNote };
            if (net == AppControls.NetState.Unsupported || netError != null)
            {
                netCombo.Items.Add(new Item { Text = "Not available" });
                netCombo.SelectedIndex = 0;
                netCombo.Enabled = false;
                SetNote(netNote, netError != null ? "This phone doesn't allow it: " + netError : "Needs Android 13 or newer.", Theme.Muted);
            }
            else
            {
                if (net == AppControls.NetState.Unknown) // Android 13 can't read it back: go by what Debloater did
                    netRow.Current = TweakStore.Original(device.DeviceId, AppControls.NetPrefix + app.Package) != null ? "0" : "1";
                else
                    netRow.Current = net == AppControls.NetState.Blocked ? "0" : "1";
                netCombo.Items.Add(new Item { Text = "Allowed", Value = "1" });
                netCombo.Items.Add(new Item { Text = "Blocked", Value = "0" });
                Select(netCombo, netRow.Current);
            }
            Hook(netRow);

            // ---- hidden permissions
            AddSection("Hidden permissions");
            if (blocked)
                AddMessage("This phone blocks changing these over ADB, and the permissions below too. On realme, OPPO and OnePlus, " +
                           "open Settings › Additional settings › Developer options, turn on \"Disable permission monitoring\", " +
                           "then open this window again. Internet blocking above works either way.");
            if (ops == null)
            {
                AddMessage("Couldn't read them: " + opError);
            }
            else
            {
                foreach (OpInfo op in AppControls.Ops)
                {
                    if (op.MinSdk > 0 && device.Sdk > 0 && device.Sdk < op.MinSdk) continue;
                    if (op.UserAppsOnly && app.IsSystem) continue;
                    if (op.Permission != null && perms != null && !op.Permission.Split('|').Any(requested.Contains)) continue;
                    Label note;
                    ComboBox combo = AddRow(op.Title, op.Description, out note);
                    string mode = AppControls.CurrentMode(op, ops);
                    var row = new Row { Kind = Kind.Op, Op = op, Combo = combo, Note = note, Current = mode, UidLevel = AppControls.UsesUidLevel(op, ops) };
                    combo.Items.Add(new Item { Text = "Phone default", Value = AppControls.DefaultMode });
                    combo.Items.Add(new Item { Text = "Allowed", Value = AppControls.Allow });
                    if (op.Foreground) combo.Items.Add(new Item { Text = "Only while the app is open", Value = AppControls.ForegroundMode });
                    combo.Items.Add(new Item { Text = "Blocked", Value = AppControls.Ignore });
                    Select(combo, ShownMode(mode));
                    Hook(row);
                }
            }

            // ---- ADB-only permissions
            AddSection("Permissions only ADB can give");
            if (perms == null)
            {
                AddMessage("Couldn't read the app's permissions: " + permError);
            }
            else
            {
                List<AppPermission> adbOnly = perms.Where(p => p.AdbOnly).OrderBy(p => p.ShortName).ToList();
                if (adbOnly.Count == 0) AddMessage(app.Label + " doesn't ask for any.");
                foreach (AppPermission p in adbOnly)
                {
                    Label note;
                    ComboBox combo = AddRow(InstallCheck.Friendly(p.Name), "Only give it if you trust the app. (" + p.Name + ")", out note);
                    var row = new Row { Kind = Kind.Permission, Perm = p, Combo = combo, Note = note, Current = p.Granted ? "1" : "0" };
                    combo.Items.Add(new Item { Text = "Not given", Value = "0" });
                    combo.Items.Add(new Item { Text = "Given", Value = "1" });
                    Select(combo, row.Current);
                    Hook(row);
                }
            }

            table.ResumeLayout();
            FitLabels();
            working = false;
            UseWaitCursor = false;
            SetEnabled(true);
            status.Text = "";
        }

        /// <summary>The value an op mode is shown as: "deny" and "errored" also block.</summary>
        static string ShownMode(string mode)
        {
            if (mode == "deny" || mode == "errored") return AppControls.Ignore;
            if (mode == AppControls.Allow || mode == AppControls.Ignore || mode == AppControls.ForegroundMode) return mode;
            return AppControls.DefaultMode;
        }

        // =====================================================================================
        // Layout
        // =====================================================================================

        int NewRow()
        {
            int r = table.RowCount;
            table.RowCount = r + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return r;
        }

        void AddSection(string name)
        {
            var h = new Label
            {
                Text = name,
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 11.5f),
                ForeColor = Theme.Accent,
                Margin = new Padding(0, S(table.RowCount == 0 ? 6 : 20), 0, S(2))
            };
            int r = NewRow();
            table.Controls.Add(h, 0, r);
            table.SetColumnSpan(h, 2);
        }

        void AddMessage(string text)
        {
            var l = new Label { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = Theme.Muted, Margin = new Padding(0, S(8), 0, 0) };
            wrapLabels.Add(l);
            int r = NewRow();
            table.Controls.Add(l, 0, r);
            table.SetColumnSpan(l, 2);
        }

        ComboBox AddRow(string title, string description, out Label note)
        {
            var left = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty
            };
            var titleLabel = new Label
            {
                Text = title,
                AutoSize = true,
                UseMnemonic = false,
                Font = new Font("Segoe UI Semibold", 10f),
                ForeColor = Theme.Ink,
                Margin = new Padding(0, S(10), 0, 0)
            };
            var desc = new Label { Text = description, AutoSize = true, UseMnemonic = false, ForeColor = Theme.Muted, Margin = new Padding(0, S(2), 0, 0) };
            note = new Label { Text = "", AutoSize = true, UseMnemonic = false, Visible = false, Margin = new Padding(0, S(3), 0, S(2)) };
            left.Controls.AddRange(new Control[] { titleLabel, desc, note });
            wrapLabels.Add(titleLabel);
            wrapLabels.Add(desc);
            wrapLabels.Add(note);

            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(236),
                Margin = new Padding(S(4), S(12), S(4), 0),
                Enabled = false
            };
            int r = NewRow();
            table.Controls.Add(left, 0, r);
            table.Controls.Add(combo, 1, r);
            return combo;
        }

        void FitLabels()
        {
            int w = Math.Max(S(220), scroller.ClientSize.Width - scroller.Padding.Horizontal - S(250) - S(24));
            table.SuspendLayout();
            foreach (Label l in wrapLabels) l.MaximumSize = new Size(w, 0);
            table.ResumeLayout();
        }

        static void Select(ComboBox combo, string value)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                var it = combo.Items[i] as Item;
                if (it != null && it.Value == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        static void SetNote(Label note, string text, Color color)
        {
            note.Visible = !string.IsNullOrEmpty(text);
            note.Text = text ?? "";
            note.ForeColor = color;
        }

        void SetEnabled(bool on)
        {
            foreach (Row r in rows) r.Combo.Enabled = on && r.Current != null;
        }

        void Hook(Row row)
        {
            rows.Add(row);
            row.Combo.SelectedIndexChanged += async delegate { await ChangedAsync(row); };
        }

        // =====================================================================================
        // Changes
        // =====================================================================================

        string Id(Row row)
        {
            switch (row.Kind)
            {
                case Kind.Internet: return AppControls.NetPrefix + app.Package;
                case Kind.Op: return AppControls.OpPrefix + app.Package + ":" + row.Op.Op;
                default: return Tweaks.GrantPrefix + app.Package + ":" + row.Perm.Name;
            }
        }

        string Title(Row row)
        {
            switch (row.Kind)
            {
                case Kind.Internet: return "Internet for " + app.Label;
                case Kind.Op: return row.Op.Title + " for " + app.Label;
                default: return "Permission " + row.Perm.ShortName + " for " + app.Label;
            }
        }

        static string Describe(Row row, string value)
        {
            foreach (object o in row.Combo.Items)
            {
                var it = (Item)o;
                if (it.Value == (row.Kind == Kind.Op ? ShownMode(value) : value)) return it.Text.ToLowerInvariant();
            }
            return value;
        }

        async Task ChangedAsync(Row row)
        {
            if (suppress || working || row.Current == null) return;
            var item = row.Combo.SelectedItem as Item;
            if (item == null || item.Value == null) return;
            string want = item.Value;
            string shownNow = row.Kind == Kind.Op ? ShownMode(row.Current) : row.Current;
            if (want == shownNow) return;

            bool blocking = (row.Kind == Kind.Internet && want == "0") || (row.Kind == Kind.Op && want == AppControls.Ignore);
            if (blocking && app.IsSystem &&
                MessageBox.Show(this, app.Label + " is built into the phone. Blocking things for built-in apps can stop parts of the phone " +
                                      "working (for example sign-in, messages or updates).\n\nBlock it anyway?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                Revert(row);
                return;
            }
            if (row.Kind == Kind.Permission && want == "1" &&
                MessageBox.Show(this, "Give " + app.Label + " this permission?\n\n" + InstallCheck.Friendly(row.Perm.Name) +
                                      "\n\nOnly do this if you trust the app.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                Revert(row);
                return;
            }

            string id = Id(row), title = Title(row);
            string before = row.Current;
            // App-wide op modes are remembered as "uid:mode", so undo changes the same level back.
            string mark = row.Kind == Kind.Op && row.UidLevel ? AppControls.UidMark : "";
            TweakStore.Remember(device.DeviceId, id, title, mark + before);
            working = true;
            SetEnabled(false);
            UseWaitCursor = true;
            status.Text = "Changing " + title + "...";
            string s = serial, pkg = app.Package;
            Row r = row;
            ActionResult result;
            try
            {
                result = await Task.Run(() =>
                {
                    switch (r.Kind)
                    {
                        case Kind.Internet: return AppControls.SetNetworking(s, pkg, want == "1");
                        case Kind.Op: return AppControls.SetOp(s, pkg, r.Op.Op, mark + want);
                        default: return Phone.SetPermission(s, pkg, r.Perm.Name, want == "1");
                    }
                });
            }
            catch (Exception ex)
            {
                result = ActionResult.Fail(ex.Message);
            }

            string change = title + ": " + Describe(row, before) + " → " + item.Text.ToLowerInvariant();
            History.Write(device, AppAction.Tweak, app.Package, change, result);
            log((result.Ok ? "OK     " : "FAILED ") + change + (result.Ok ? "" : " — " + result.Message));
            if (result.Ok)
            {
                row.Current = want;
                if (TweakStore.Original(device.DeviceId, id) == mark + want) TweakStore.Forget(device.DeviceId, id);
                SetNote(row.Note, "Changed.", Theme.Good);
                if (row.Kind == Kind.Op && row.Op.Op == "RUN_ANY_IN_BACKGROUND") BackgroundRestricted = want == AppControls.Ignore;
            }
            else
            {
                if (TweakStore.Original(device.DeviceId, id) == mark + before) TweakStore.Forget(device.DeviceId, id);
                SetNote(row.Note, "Couldn't change it: " + result.Message, Theme.Danger);
                Revert(row);
            }
            working = false;
            UseWaitCursor = false;
            SetEnabled(true);
            status.Text = "";
        }

        void Revert(Row row)
        {
            suppress = true;
            Select(row.Combo, row.Kind == Kind.Op ? ShownMode(row.Current) : row.Current);
            suppress = false;
        }
    }
}
