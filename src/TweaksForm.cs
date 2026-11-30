using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Handy and hidden phone settings. Every change can be reset; "Undo all tweaks" puts everything back.</summary>
    class TweaksForm : Form
    {
        class Row
        {
            public Tweak Tweak;
            public ComboBox Combo;
            public Label Note;
            public LinkLabel Reset;
            public string Current;      // raw value on the phone; null = couldn't read it
            public string Error;
            public string Message;      // result of the last change
            public Color MessageColor;
            public bool Blocked;        // the phone refuses setting changes over ADB
        }

        class Item
        {
            public string Text;
            public string Value;
            public bool Custom;

            public override string ToString()
            {
                return Text;
            }
        }

        readonly string serial;
        readonly DeviceInfo device;
        readonly List<AppEntry> apps;
        readonly Action<string> log;
        readonly TweakContext ctx;
        readonly List<Tweak> tweaks;
        readonly List<Row> rows = new List<Row>();
        readonly List<Label> wrapLabels = new List<Label>();
        readonly TableLayoutPanel table;
        readonly Label status;
        readonly Button undoAllButton;
        Button batteryButton;
        Label batteryNote;
        LinkLabel batteryReset;
        Dictionary<string, string> exemptions; // package -> "user" / "system"; null = couldn't read
        readonly HashSet<string> systemApps = new HashSet<string>();
        readonly Panel banner;
        bool working, suppress, settingsBlocked;

        const string BlockedNote = "Blocked by the phone. See the note at the top.";

        static int S(int px)
        {
            return Theme.S(px);
        }

        public TweaksForm(string serial, DeviceInfo device, List<AppEntry> apps, Action<string> log)
        {
            this.serial = serial;
            this.device = device;
            this.apps = apps;
            this.log = log;
            var labels = new Dictionary<string, string>();
            foreach (AppEntry a in apps)
            {
                labels[a.Package] = a.Label;
                if (a.IsSystem) systemApps.Add(a.Package);
            }
            ctx = new TweakContext
            {
                Sdk = device.Sdk,
                LabelOf = p =>
                {
                    string l;
                    return labels.TryGetValue(p, out l) ? l : p;
                }
            };
            tweaks = Tweaks.Create();
            Tweaks.ApplySdk(tweaks, device.Sdk);

            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Tweaks — " + device.Name;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(880), S(700));
            MinimumSize = new Size(S(720), S(420));
            ShowInTaskbar = false;
            MinimizeBox = false;

            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(58),
                Padding = new Padding(S(18), S(12), S(18), 0),
                ForeColor = Theme.Ink,
                Text = "Changes apply to the phone right away. Reset puts back what the phone had before Debloater changed it, " +
                       "and Undo all tweaks puts everything back."
            };

            banner = new Panel { Dock = DockStyle.Top, AutoSize = true, Visible = false, Padding = new Padding(S(18), 0, S(18), S(8)) };
            var bannerInner = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.FromArgb(254, 243, 199),
                Padding = new Padding(S(12), S(8), S(12), S(8))
            };
            var bannerText = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(S(800), 0),
                ForeColor = Color.FromArgb(120, 53, 15),
                Text = "realme blocks changing settings over ADB, so animation speed, screen size, refresh rate, Private DNS and " +
                       "the child process limit can't be changed yet. Default apps and battery exemptions still work.\n\n" +
                       "To unblock: on the phone open Settings › Additional settings › Developer options and turn on " +
                       "\"Disable permission monitoring\". Then press Check again."
            };
            var retry = new LinkLabel { Text = "Check again", AutoSize = true, Margin = new Padding(S(3), S(6), 0, 0) };
            retry.LinkClicked += async delegate { if (!working) await LoadAllAsync(); };
            bannerInner.Controls.AddRange(new Control[] { bannerText, retry });
            banner.Controls.Add(bannerInner);

            var scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(S(18), 0, S(18), S(8)) };
            table = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                Margin = Padding.Empty
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(330)));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(64)));
            scroller.Controls.Add(table);
            scroller.Resize += delegate { FitLabels(scroller); };

            string section = null;
            foreach (Tweak t in tweaks)
            {
                if (t.Section == "Advanced" && batteryButton == null)
                {
                    AddSection("Battery");
                    AddBatteryRow();
                }
                if (t.Section != section)
                {
                    AddSection(t.Section);
                    section = t.Section;
                }
                AddRow(t);
            }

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
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            undoAllButton = Theme.MakeButton("↶  Undo all tweaks", Color.White, Theme.Ink, true);
            undoAllButton.Click += delegate { UndoAllClicked(); };
            var close = Theme.MakeButton("Close", Theme.Accent, Color.White, false);
            close.Click += delegate { Close(); };
            buttons.Controls.AddRange(new Control[] { undoAllButton, close });
            bottom.Controls.Add(status, 0, 0);
            bottom.Controls.Add(buttons, 1, 0);
            CancelButton = close;

            Controls.Add(scroller);
            Controls.Add(banner);
            Controls.Add(intro);
            Controls.Add(bottom);
            SetEnabled(false);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FitLabels(table.Parent);
            await LoadAllAsync();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (working) e.Cancel = true; // finish the change on the phone first
            base.OnFormClosing(e);
        }

        // =====================================================================================
        // Layout
        // =====================================================================================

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
            table.SetColumnSpan(h, 3);
        }

        int NewRow()
        {
            int r = table.RowCount;
            table.RowCount = r + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return r;
        }

        FlowLayoutPanel TextBlock(string title, string description, out Label note)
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
                Font = new Font("Segoe UI Semibold", 10f),
                ForeColor = Theme.Ink,
                Margin = new Padding(0, S(10), 0, 0)
            };
            var desc = new Label { Text = description, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, S(2), 0, 0) };
            note = new Label { Text = "", AutoSize = true, Visible = false, Margin = new Padding(0, S(3), 0, S(2)) };
            left.Controls.AddRange(new Control[] { titleLabel, desc, note });
            wrapLabels.Add(desc);
            wrapLabels.Add(note);
            return left;
        }

        void AddRow(Tweak t)
        {
            Label note;
            FlowLayoutPanel left = TextBlock(t.Title, t.Description, out note);
            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(318),
                DropDownWidth = S(400),
                Margin = new Padding(S(4), S(12), S(4), 0)
            };
            combo.Items.Add(new Item { Text = "Reading..." });
            combo.SelectedIndex = 0;
            var reset = new LinkLabel { Text = "Reset", AutoSize = true, Visible = false, Margin = new Padding(S(6), S(15), 0, 0) };
            var row = new Row { Tweak = t, Combo = combo, Note = note, Reset = reset };
            combo.SelectedIndexChanged += delegate { ComboChanged(row); };
            reset.LinkClicked += delegate { ResetClicked(row); };
            new ToolTip().SetToolTip(reset, "Put back what the phone had before Debloater changed it.");

            int r = NewRow();
            table.Controls.Add(left, 0, r);
            table.Controls.Add(combo, 1, r);
            table.Controls.Add(reset, 2, r);
            rows.Add(row);
        }

        void AddBatteryRow()
        {
            FlowLayoutPanel left = TextBlock("Battery exemptions",
                "Let chosen apps run in the background without Android's battery limits, for apps whose notifications arrive late. " +
                "realme's own battery manager can still close apps: also allow them under App info › Battery usage.", out batteryNote);
            batteryButton = Theme.MakeButton("Choose apps...", Color.White, Theme.Ink, true);
            batteryButton.Margin = new Padding(S(4), S(10), S(4), 0);
            batteryButton.Click += delegate { BatteryClicked(); };
            batteryReset = new LinkLabel { Text = "Reset", AutoSize = true, Visible = false, Margin = new Padding(S(6), S(15), 0, 0) };
            batteryReset.LinkClicked += delegate { BatteryResetClicked(); };
            int r = NewRow();
            table.Controls.Add(left, 0, r);
            table.Controls.Add(batteryButton, 1, r);
            table.Controls.Add(batteryReset, 2, r);
        }

        void FitLabels(Control scroller)
        {
            if (scroller == null) return;
            int w = scroller.ClientSize.Width - scroller.Padding.Horizontal - S(330) - S(64) - S(24);
            w = Math.Max(S(220), w);
            table.SuspendLayout();
            foreach (Label l in wrapLabels) l.MaximumSize = new Size(w, 0);
            table.ResumeLayout();
        }

        void SetEnabled(bool on)
        {
            foreach (Row r in rows)
            {
                r.Combo.Enabled = on && r.Tweak.Supported && r.Current != null && !r.Blocked;
                r.Reset.Enabled = on;
            }
            if (batteryButton != null) batteryButton.Enabled = on && exemptions != null;
            if (batteryReset != null) batteryReset.Enabled = on;
            undoAllButton.Enabled = on && TweakStore.All(device.DeviceId).Count > 0;
            UseWaitCursor = !on && working;
        }

        static void SetNote(Label note, string text, Color color)
        {
            note.Visible = !string.IsNullOrEmpty(text);
            note.Text = text ?? "";
            note.ForeColor = color;
        }

        // =====================================================================================
        // Reading
        // =====================================================================================

        async Task LoadAllAsync()
        {
            working = true;
            SetEnabled(false);
            status.Text = "Reading the phone's settings...";

            var reads = new List<Task<string>>();
            foreach (Row row in rows)
            {
                Row r = row;
                r.Error = null;
                reads.Add(Task.Run(() =>
                {
                    try
                    {
                        if (r.Tweak.Supported) r.Tweak.Prepare(serial, ctx);
                        return r.Tweak.Supported ? r.Tweak.Read(serial) : null;
                    }
                    catch (Exception ex)
                    {
                        r.Error = ex.Message;
                        return null;
                    }
                }));
            }
            Task<Dictionary<string, string>> battery = Task.Run(() =>
            {
                try { return Phone.BatteryExemptions(serial); }
                catch (Exception) { return null; }
            });
            Task<bool> blocked = Task.Run(() =>
            {
                try { return Tweaks.SettingsBlocked(serial); }
                catch (Exception) { return false; }
            });

            string[] values = await Task.WhenAll(reads);
            settingsBlocked = await blocked;
            banner.Visible = settingsBlocked;
            if (settingsBlocked) log("Tweaks: the phone blocks setting changes over ADB (Disable permission monitoring is off).");
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].Current = values[i];
                rows[i].Blocked = settingsBlocked && rows[i].Tweak.NeedsSecureSettings;
                Populate(rows[i]);
            }
            exemptions = await battery;
            UpdateBatteryRow();

            working = false;
            SetEnabled(true);
            int changed = TweakStore.All(device.DeviceId).Count;
            status.Text = changed > 0 ? changed + " setting(s) on this phone were changed by Debloater." : "Nothing here has been changed by Debloater yet.";
        }

        void Populate(Row row)
        {
            suppress = true;
            Tweak t = row.Tweak;
            ComboBox c = row.Combo;
            c.Items.Clear();
            if (!t.Supported || row.Current == null)
            {
                c.Items.Add(new Item { Text = !t.Supported ? "Not available on this phone" : "Couldn't read it" });
                c.SelectedIndex = 0;
                c.Enabled = false;
                row.Reset.Visible = false;
                SetNote(row.Note, !t.Supported ? t.UnsupportedReason : row.Error, !t.Supported ? Theme.Muted : Theme.Danger);
                suppress = false;
                return;
            }

            TweakChoice match = t.ChoiceFor(row.Current);
            if (match == null) c.Items.Add(new Item { Text = "Now: " + t.Describe(row.Current), Value = row.Current });
            foreach (TweakChoice ch in t.Choices) c.Items.Add(new Item { Text = ch.Label, Value = ch.Value });
            if (t.CustomLabel != null) c.Items.Add(new Item { Text = t.CustomLabel, Custom = true });
            int sel = 0;
            if (match != null)
            {
                for (int i = 0; i < c.Items.Count; i++)
                {
                    var it = (Item)c.Items[i];
                    if (!it.Custom && it.Value == match.Value)
                    {
                        sel = i;
                        break;
                    }
                }
            }
            c.SelectedIndex = sel;
            c.Enabled = !working && !row.Blocked;

            string orig = TweakStore.Original(device.DeviceId, t.Id);
            if (orig != null && t.Matches(row.Current, orig))
            {
                TweakStore.Forget(device.DeviceId, t.Id); // back to how it was
                orig = null;
            }
            row.Reset.Visible = orig != null;
            var parts = new List<string>();
            if (row.Blocked) parts.Add(BlockedNote);
            if (row.Message != null) parts.Add(row.Message);
            if (orig != null) parts.Add("Changed by Debloater. Before: " + t.Describe(orig) + ".");
            SetNote(row.Note, string.Join("  ", parts.ToArray()),
                row.Blocked ? Theme.Amber : (row.Message != null ? row.MessageColor : Theme.Purple));
            suppress = false;
        }

        void UpdateBatteryRow()
        {
            if (exemptions == null)
            {
                SetNote(batteryNote, "Couldn't read the phone's battery settings.", Theme.Danger);
                batteryReset.Visible = false;
                return;
            }
            int mine = exemptions.Count(kv => kv.Value == "user" && !systemApps.Contains(kv.Key));
            int byUs = TweakStore.All(device.DeviceId).Count(r => r.Id.StartsWith(Tweaks.BatteryPrefix));
            SetNote(batteryNote, (mine == 0 ? "None of your apps are exempted." : mine + " of your apps exempted.") +
                                 (byUs > 0 ? "  " + byUs + " changed by Debloater." : ""), byUs > 0 ? Theme.Purple : Theme.Muted);
            batteryReset.Visible = byUs > 0;
        }

        // =====================================================================================
        // Changing
        // =====================================================================================

        async void ComboChanged(Row row)
        {
            if (suppress || working) return;
            var item = row.Combo.SelectedItem as Item;
            if (item == null) return;
            Tweak t = row.Tweak;
            string value = item.Value;
            if (item.Custom)
            {
                string text = InputPrompt.Ask(this, t.Title, t.CustomPrompt, "");
                value = text == null ? null : t.ParseCustom(text);
                if (text != null && value == null)
                    MessageBox.Show(this, "\"" + text.Trim() + "\" doesn't look like a server name (for example dns.nextdns.io).", t.Title,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (value == null || t.Matches(row.Current, value))
            {
                Populate(row);
                return;
            }
            if (t.ConfirmText != null && !t.IsDefault(value) &&
                MessageBox.Show(this, t.ConfirmText, t.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                Populate(row);
                return;
            }
            await ApplyAsync(row, value);
        }

        async void ResetClicked(Row row)
        {
            if (working) return;
            string orig = TweakStore.Original(device.DeviceId, row.Tweak.Id);
            if (orig != null) await ApplyAsync(row, orig);
        }

        async Task ApplyAsync(Row row, string value)
        {
            Tweak t = row.Tweak;
            string before = row.Current;
            working = true;
            SetEnabled(false);
            status.Text = "Changing " + t.Title.ToLowerInvariant() + "...";
            TweakStore.Remember(device.DeviceId, t.Id, t.Title, before); // keeps the first original only

            ActionResult r;
            try { r = await Task.Run(() => t.Write(serial, value)); }
            catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
            string now = null;
            try { now = await Task.Run(() => t.Read(serial)); }
            catch (Exception) { }
            if (now != null) row.Current = now;
            if (r.Ok && now != null && !t.Matches(now, value))
                r = ActionResult.Fail("The phone didn't keep it (it's " + t.Describe(now) + "). It may manage this setting itself.");

            History.Write(device, AppAction.Tweak, "", t.Title + ": " + t.Describe(before) + " → " + t.Describe(value), r);
            log((r.Ok ? "OK     " : "FAILED ") + "Tweak  " + t.Title + ": " + t.Describe(value) + (r.Ok ? "" : " — " + r.Message));
            row.Message = r.Ok ? "✓ Now: " + t.Describe(row.Current) + "." : "✖ " + r.Message;
            row.MessageColor = r.Ok ? Theme.Good : Theme.Danger;

            working = false;
            Populate(row);
            SetEnabled(true);
            status.Text = r.Ok ? t.Title + ": " + t.Describe(row.Current) : t.Title + " wasn't changed.";
            if (!r.Ok) return;

            if (t.CheckInternet && !t.IsDefault(value)) await CheckInternetAsync(row, before);
            else if (t.AfterText != null) MessageBox.Show(this, t.AfterText, t.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        async Task CheckInternetAsync(Row row, string before)
        {
            working = true;
            SetEnabled(false);
            status.Text = "Checking that the phone can still reach websites...";
            bool? ok = await Task.Run(() => Tweaks.CanResolve(serial));
            working = false;
            SetEnabled(true);
            if (ok == true)
            {
                status.Text = "✓ The new DNS server works: the phone can reach websites.";
                return;
            }
            if (ok == null)
            {
                status.Text = "Couldn't test the new DNS server. Open a website on the phone to check.";
                return;
            }
            status.Text = "The phone can't look up websites with this DNS server.";
            log("Tweak  " + row.Tweak.Title + ": the phone can't look up websites with it.");
            if (MessageBox.Show(this, "The phone can't look up websites with this DNS server, so apps and websites won't load.\n\n" +
                                      "Switch back to " + row.Tweak.Describe(before) + "?", row.Tweak.Title,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                await ApplyAsync(row, before);
        }

        // =====================================================================================
        // Battery exemptions
        // =====================================================================================

        async void BatteryClicked()
        {
            if (working || exemptions == null) return;
            // Your apps, plus system apps with an icon. The phone exempts many of its own services (Phone,
            // System UI...) and lists them like user choices; those are shown as built in and can't be changed.
            List<AppEntry> candidates = apps
                .Where(a => a.Installed && (!a.IsSystem || a.Launchable == 1))
                .OrderBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var view = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in exemptions)
                view[kv.Key] = systemApps.Contains(kv.Key) ? "system" : kv.Value;
            HashSet<string> chosen;
            using (var f = new BatteryForm(candidates, view))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                chosen = f.Chosen;
            }

            var changes = new List<AppEntry>();
            foreach (AppEntry a in candidates)
            {
                string kind;
                view.TryGetValue(a.Package, out kind);
                if (kind == "system") continue;
                if ((kind == "user") != chosen.Contains(a.Package)) changes.Add(a);
            }
            if (changes.Count == 0) return;

            working = true;
            SetEnabled(false);
            var fails = new List<string>();
            int ok = 0;
            foreach (AppEntry a in changes)
            {
                bool want = chosen.Contains(a.Package);
                string pkg = a.Package;
                string id = Tweaks.BatteryPrefix + pkg;
                status.Text = (want ? "Exempting " : "Removing the exemption of ") + a.Label + "...";
                TweakStore.Remember(device.DeviceId, id, "Battery exemption: " + a.Label, want ? "0" : "1");
                ActionResult r;
                try { r = await Task.Run(() => Phone.SetBatteryExemption(serial, pkg, want)); }
                catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
                History.Write(device, AppAction.Tweak, "", "Battery exemption " + (want ? "on" : "off") + ": " + a.Label, r);
                string nowState = r.Ok == want ? "1" : "0";
                if (TweakStore.Original(device.DeviceId, id) == nowState) TweakStore.Forget(device.DeviceId, id);
                if (r.Ok) ok++;
                else fails.Add(a.Label + ": " + r.Message);
            }
            log("Tweak  Battery exemptions: " + ok + " of " + changes.Count + " changed.");
            try { exemptions = await Task.Run(() => Phone.BatteryExemptions(serial)); }
            catch (Exception) { }
            working = false;
            UpdateBatteryRow();
            SetEnabled(true);
            status.Text = "Battery exemptions: " + ok + " of " + changes.Count + " changed.";
            if (fails.Count > 0)
                MessageBox.Show(this, "Some changes didn't work:\n\n" + string.Join("\n", fails.Take(10).Select(x => "• " + x).ToArray()),
                    "Battery exemptions", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        async void BatteryResetClicked()
        {
            if (working) return;
            List<TweakRecord> recs = TweakStore.All(device.DeviceId).Where(r => r.Id.StartsWith(Tweaks.BatteryPrefix)).ToList();
            if (recs.Count == 0) return;
            await RestoreAsync(recs);
            try { exemptions = await Task.Run(() => Phone.BatteryExemptions(serial)); }
            catch (Exception) { }
            UpdateBatteryRow();
            SetEnabled(true);
        }

        // =====================================================================================
        // Undo
        // =====================================================================================

        async void UndoAllClicked()
        {
            if (working) return;
            List<TweakRecord> recs = TweakStore.All(device.DeviceId);
            if (recs.Count == 0) return;
            string list = string.Join("\n", recs.Take(12).Select(r => "• " + r.Label).ToArray()) +
                          (recs.Count > 12 ? "\n...and " + (recs.Count - 12) + " more" : "");
            if (MessageBox.Show(this, "Put these back the way they were before Debloater changed them?\n\n" + list, "Undo all tweaks",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            await RestoreAsync(recs);
            foreach (Row r in rows) r.Message = null;
            await LoadAllAsync();
        }

        async Task RestoreAsync(List<TweakRecord> recs)
        {
            working = true;
            SetEnabled(false);
            var fails = new List<string>();
            int ok = 0;
            foreach (TweakRecord rec in recs)
            {
                TweakRecord x = rec;
                status.Text = "Putting back " + x.Label + "...";
                ActionResult r;
                try { r = await Task.Run(() => Tweaks.Restore(serial, x, tweaks)); }
                catch (Exception ex) { r = ActionResult.Fail(ex.Message); }
                History.Write(device, AppAction.Tweak, "", "Undo: " + x.Label, r);
                if (r.Ok)
                {
                    ok++;
                    TweakStore.Forget(device.DeviceId, x.Id);
                }
                else fails.Add(x.Label + ": " + r.Message);
            }
            log("Tweaks put back: " + ok + " of " + recs.Count + (fails.Count > 0 ? " (" + fails.Count + " failed)" : "") + ".");
            working = false;
            status.Text = ok + " of " + recs.Count + " put back.";
            if (fails.Count > 0)
                MessageBox.Show(this, "Some settings couldn't be put back:\n\n" + string.Join("\n", fails.Take(10).Select(f => "• " + f).ToArray()),
                    "Undo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Picks the apps that are exempt from battery optimization.</summary>
    class BatteryForm : Form
    {
        readonly ListView list;
        readonly TextBox search;
        readonly List<AppEntry> candidates;
        readonly Dictionary<string, string> exemptions;
        readonly HashSet<string> want = new HashSet<string>();
        bool filling;
        public HashSet<string> Chosen = new HashSet<string>();

        static int S(int px)
        {
            return Theme.S(px);
        }

        public BatteryForm(List<AppEntry> candidates, Dictionary<string, string> exemptions)
        {
            this.candidates = candidates;
            this.exemptions = exemptions;
            foreach (KeyValuePair<string, string> kv in exemptions) want.Add(kv.Key);

            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Battery exemptions";
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(760), S(560));
            MinimumSize = new Size(S(520), S(360));
            ShowInTaskbar = false;
            MinimizeBox = false;

            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(58),
                Padding = new Padding(S(14), S(12), S(14), 0),
                ForeColor = Theme.Ink,
                Text = "Ticked apps run in the background without Android's battery limits. Exempt apps use more battery, " +
                       "so only tick apps whose notifications arrive late. Built-in exemptions can't be changed."
            };
            search = new TextBox { Dock = DockStyle.Top };
            var searchHolder = new Panel { Dock = DockStyle.Top, Height = S(34), Padding = new Padding(S(14), S(4), S(14), S(4)) };
            searchHolder.Controls.Add(search);
            search.TextChanged += delegate { Fill(); };

            list = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle };
            list.Columns.Add("App", S(250));
            list.Columns.Add("Package name", S(280));
            list.Columns.Add("Now", S(150));
            list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                if (filling) return;
                string pkg = (string)list.Items[e.Index].Tag;
                string kind;
                if (exemptions.TryGetValue(pkg, out kind) && kind == "system") e.NewValue = CheckState.Checked;
            };
            list.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                if (filling) return;
                string pkg = (string)e.Item.Tag;
                if (e.Item.Checked) want.Add(pkg);
                else want.Remove(pkg);
            };
            var listHolder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(14), S(2), S(14), 0) };
            listHolder.Controls.Add(list);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(S(10), S(8), S(10), S(10)) };
            var cancel = Theme.MakeButton("Cancel", Color.White, Theme.Ink, true);
            cancel.DialogResult = DialogResult.Cancel;
            var save = Theme.MakeButton("Save", Theme.Accent, Color.White, false);
            save.Click += delegate
            {
                Chosen = new HashSet<string>(want.Where(p =>
                {
                    string kind;
                    return !(exemptions.TryGetValue(p, out kind) && kind == "system");
                }));
                DialogResult = DialogResult.OK;
            };
            bottom.Controls.AddRange(new Control[] { cancel, save });

            Controls.Add(listHolder);
            Controls.Add(searchHolder);
            Controls.Add(intro);
            Controls.Add(bottom);
            AcceptButton = save;
            CancelButton = cancel;
            Fill();
        }

        void Fill()
        {
            filling = true;
            list.BeginUpdate();
            list.Items.Clear();
            string q = search.Text.Trim();
            IEnumerable<AppEntry> shown = candidates
                .Where(a => q.Length == 0 || a.Label.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                            a.Package.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(a => exemptions.ContainsKey(a.Package) ? 0 : 1)
                .ThenBy(a => a.Label, StringComparer.CurrentCultureIgnoreCase);
            foreach (AppEntry a in shown)
            {
                string kind;
                exemptions.TryGetValue(a.Package, out kind);
                var it = new ListViewItem(a.Label);
                it.SubItems.Add(a.Package);
                it.SubItems.Add(kind == "system" ? "Exempt (built in)" : (kind == "user" ? "Exempt" : ""));
                it.Tag = a.Package;
                it.Checked = want.Contains(a.Package);
                if (kind == "system") it.ForeColor = Theme.Muted;
                list.Items.Add(it);
            }
            list.EndUpdate();
            filling = false;
        }
    }

    /// <summary>A one-line text question.</summary>
    static class InputPrompt
    {
        public static string Ask(IWin32Window owner, string title, string text, string initial)
        {
            using (var f = new Form())
            {
                f.AutoScaleMode = AutoScaleMode.None;
                Theme.ApplyIcon(f);
                f.Text = title;
                f.Font = new Font("Segoe UI", 9.75f);
                f.BackColor = Theme.Surface;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.StartPosition = FormStartPosition.CenterParent;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.ClientSize = new Size(Theme.S(480), Theme.S(150));
                var label = new Label { Text = text, Location = new Point(Theme.S(14), Theme.S(12)), Size = new Size(Theme.S(452), Theme.S(42)) };
                var box = new TextBox { Text = initial ?? "", Location = new Point(Theme.S(14), Theme.S(58)), Width = Theme.S(452) };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(Theme.S(8)) };
                var cancel = Theme.MakeButton("Cancel", Color.White, Theme.Ink, true);
                cancel.DialogResult = DialogResult.Cancel;
                var ok = Theme.MakeButton("OK", Theme.Accent, Color.White, false);
                ok.DialogResult = DialogResult.OK;
                buttons.Controls.AddRange(new Control[] { cancel, ok });
                f.Controls.AddRange(new Control[] { label, box, buttons });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
