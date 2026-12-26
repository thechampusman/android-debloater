using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Right-hand panel with everything known about the selected app, plus per-app actions.</summary>
    class DetailsPanel : Panel
    {
        public event Action<AppEntry, AppAction> CommandRequested;
        public event Action<AppEntry> PlayStoreRequested;
        public event Action<AppEntry> ControlsRequested;

        static readonly string[] RowKeys =
        {
            "Type", "Status", "Background", "Home screen", "Version", "Installed", "Updated", "Last used",
            "App size", "Data", "Cache"
        };

        readonly FlowLayoutPanel stack;
        readonly Panel header;
        readonly PictureBox icon;
        readonly Label nameLabel;
        readonly TextBox pkgBox;
        readonly Label safetyLabel, descLabel, sourceLabel, placeholder, actionsTitle;
        readonly TableLayoutPanel grid;
        readonly Dictionary<string, Label> values = new Dictionary<string, Label>();
        readonly FlowLayoutPanel buttons;
        readonly Button launchButton, infoButton, stopButton, clearButton, storeButton, controlsButton;
        readonly int contentWidth;
        AppEntry current;

        static int S(int px)
        {
            return Theme.S(px);
        }

        public DetailsPanel()
        {
            BackColor = Color.White;
            BorderStyle = BorderStyle.FixedSingle;
            Width = S(360);
            Padding = new Padding(S(14), S(12), S(4), S(12));
            contentWidth = Width - Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - S(6);

            stack = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Color.White
            };

            placeholder = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(contentWidth, 0),
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 10f),
                Margin = new Padding(0, S(6), 0, 0)
            };

            header = new Panel { Width = contentWidth, Height = S(64), Margin = new Padding(0, 0, 0, S(8)) };
            icon = new PictureBox { Location = new Point(0, 0), Size = new Size(S(56), S(56)), SizeMode = PictureBoxSizeMode.Zoom };
            nameLabel = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                Location = new Point(S(66), 0),
                MaximumSize = new Size(contentWidth - S(66), 0),
                Font = new Font("Segoe UI Semibold", 13f),
                ForeColor = Theme.Ink
            };
            pkgBox = new TextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = Theme.Muted,
                Width = contentWidth - S(68),
                Left = S(67)
            };
            header.Controls.Add(icon);
            header.Controls.Add(nameLabel);
            header.Controls.Add(pkgBox);

            safetyLabel = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.5f),
                Padding = new Padding(S(8), S(3), S(8), S(3)),
                Margin = new Padding(0, 0, 0, S(8))
            };
            descLabel = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(contentWidth, 0),
                ForeColor = Color.FromArgb(55, 65, 81),
                Margin = new Padding(0, 0, 0, S(4))
            };
            sourceLabel = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(contentWidth, 0),
                ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 8.5f),
                Margin = new Padding(0, 0, 0, S(12))
            };

            grid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Margin = new Padding(0, 0, 0, S(12))
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(118)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.RowCount = RowKeys.Length;
            for (int i = 0; i < RowKeys.Length; i++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var k = new Label { Text = RowKeys[i], AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(0, S(2), S(6), S(2)) };
                var v = new Label
                {
                    AutoSize = true,
                    UseMnemonic = false,
                    ForeColor = Theme.Ink,
                    MaximumSize = new Size(contentWidth - S(124), 0),
                    Margin = new Padding(0, S(2), 0, S(2))
                };
                values[RowKeys[i]] = v;
                grid.Controls.Add(k, 0, i);
                grid.Controls.Add(v, 1, i);
            }

            actionsTitle = new Label
            {
                Text = "On the phone",
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 9.75f),
                ForeColor = Theme.Ink,
                Margin = new Padding(0, 0, 0, S(2))
            };
            buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                MaximumSize = new Size(contentWidth, 0),
                Width = contentWidth,
                Margin = Padding.Empty
            };
            launchButton = SmallButton("Open app", AppAction.Launch, "Start the app on the phone.");
            infoButton = SmallButton("App info", AppAction.OpenAppInfo, "Open this app's Android settings page on the phone.");
            stopButton = SmallButton("Force stop", AppAction.ForceStop, "Stop the app right now.");
            clearButton = SmallButton("Clear data...", AppAction.ClearData, "Delete the app's data and settings on the phone.");
            storeButton = Theme.MakeButton("Play Store ↗", Color.White, Theme.Ink, true);
            storeButton.Font = new Font("Segoe UI", 9f);
            storeButton.Margin = new Padding(0, S(3), S(6), S(3));
            storeButton.Click += delegate
            {
                Action<AppEntry> h = PlayStoreRequested;
                if (h != null && current != null) h(current);
            };
            new ToolTip().SetToolTip(storeButton, "Open the app's Google Play page in your browser.");
            controlsButton = Theme.MakeButton("App controls...", Color.White, Theme.Ink, true);
            controlsButton.Font = new Font("Segoe UI", 9f);
            controlsButton.Margin = new Padding(0, S(3), S(6), S(3));
            controlsButton.Click += delegate
            {
                Action<AppEntry> h = ControlsRequested;
                if (h != null && current != null) h(current);
            };
            new ToolTip().SetToolTip(controlsButton, "Block its internet, control hidden permissions, give permissions only ADB can give.");
            buttons.Controls.AddRange(new Control[] { launchButton, infoButton, stopButton, clearButton, controlsButton, storeButton });

            stack.Controls.AddRange(new Control[] { placeholder, header, safetyLabel, descLabel, sourceLabel, grid, actionsTitle, buttons });
            Controls.Add(stack);
            ShowNone(false);
        }

        Button SmallButton(string text, AppAction action, string tip)
        {
            Button b = Theme.MakeButton(text, Color.White, Theme.Ink, true);
            b.Font = new Font("Segoe UI", 9f);
            b.Margin = new Padding(0, S(3), S(6), S(3));
            b.Click += delegate
            {
                Action<AppEntry, AppAction> h = CommandRequested;
                if (h != null && current != null) h(current, action);
            };
            new ToolTip().SetToolTip(b, tip);
            return b;
        }

        void SetDetailsVisible(bool visible)
        {
            placeholder.Visible = !visible;
            header.Visible = visible;
            safetyLabel.Visible = visible;
            descLabel.Visible = visible;
            sourceLabel.Visible = visible;
            grid.Visible = visible;
            actionsTitle.Visible = visible;
            buttons.Visible = visible;
        }

        public void ShowNone(bool haveApps)
        {
            current = null;
            placeholder.Text = haveApps
                ? "Click an app to see its details: what it is, whether it's safe to remove, size, version and when you last used it."
                : "App details will appear here.";
            SetDetailsVisible(false);
        }

        public void ShowMulti(int count)
        {
            current = null;
            placeholder.Text = count + " apps selected.\n\nTick the checkboxes and use the buttons at the bottom to change several apps at once.";
            SetDetailsVisible(false);
        }

        public void ShowEntry(AppEntry e, Image fallbackIcon, bool usageKnown, bool canAct)
        {
            stack.SuspendLayout();
            current = e;
            SetDetailsVisible(true);

            icon.Image = e.BigIcon ?? fallbackIcon;
            nameLabel.Text = e.Label;
            pkgBox.Text = e.Package;
            pkgBox.Top = nameLabel.Bottom + S(2);
            header.Height = Math.Max(icon.Bottom, pkgBox.Bottom) + S(4);

            Color c = Theme.SafetyColor(e.Safety);
            safetyLabel.Text = e.Safety == Safety.Unknown ? "Not rated" : e.SafetyText;
            safetyLabel.ForeColor = c;
            safetyLabel.BackColor = Theme.Blend(c, Color.White, 0.88f);

            descLabel.Text = (e.UninstallBlocked && e.Installed ? AppEntry.BlockedNote + "\n\n" : "") +
                             (string.IsNullOrEmpty(e.Description)
                                 ? "No description for this package in the safety lists. If you don't recognise it, leave it alone."
                                 : e.Description);
            sourceLabel.Text = string.IsNullOrEmpty(e.Source) ? "" : "Source: " + e.Source;
            sourceLabel.Visible = sourceLabel.Text.Length > 0;

            values["Type"].Text = e.TypeText;
            values["Status"].Text = !e.Installed ? "Removed (can restore)" : (e.Enabled ? "Enabled" : "Disabled");
            values["Background"].Text = !e.Installed ? "—" : (e.BgRestricted ? "Restricted" : "Allowed");
            values["Home screen"].Text = e.Launchable == 1 ? "Yes" : (e.Launchable == 0 ? "No (runs in the background)" : "—");
            values["Version"].Text = string.IsNullOrEmpty(e.VersionName)
                ? (e.VersionCode > 0 ? e.VersionCode.ToString() : "—")
                : e.VersionName + (e.VersionCode > 0 ? "  (" + e.VersionCode + ")" : "");
            values["Installed"].Text = Theme.FormatDate(e.FirstInstall);
            values["Updated"].Text = Theme.FormatDate(e.LastUpdate);
            if (!usageKnown || e.LastUsed < 0) values["Last used"].Text = "Unknown";
            else if (e.LastUsed == 0) values["Last used"].Text = e.Launchable == 0 ? "Never opened (background app)" : "Never (in the phone's records)";
            else values["Last used"].Text = Theme.FormatAgo(e.LastUsed);
            values["App size"].Text = Theme.FormatBytes(e.AppBytes >= 0 ? e.AppBytes : e.ApkBytes);
            values["Data"].Text = Theme.FormatBytes(e.DataBytes);
            values["Cache"].Text = Theme.FormatBytes(e.CacheBytes);

            launchButton.Enabled = canAct && e.Installed && e.Enabled && e.Launchable != 0;
            infoButton.Enabled = canAct && e.Installed;
            stopButton.Enabled = canAct && e.Installed;
            clearButton.Enabled = canAct && e.Installed;
            controlsButton.Enabled = canAct && e.Installed;
            storeButton.Enabled = true;

            stack.ResumeLayout();
        }

        public AppEntry Current
        {
            get { return current; }
        }
    }
}
