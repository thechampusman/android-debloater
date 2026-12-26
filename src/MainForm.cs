using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Debloater
{
    static class NativeMethods
    {
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string appName, string partList);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public const int EM_SETCUEBANNER = 0x1501;
    }

    class BufferedListView : ListView
    {
        public BufferedListView()
        {
            DoubleBuffered = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { NativeMethods.SetWindowTheme(Handle, "Explorer", null); }
            catch (Exception) { }
        }
    }

    class LoadedItem
    {
        public AppEntry Entry;
        public Bitmap Icon;
        public Image Big;
        public int Total;
    }

    class DeviceItem
    {
        public AdbDevice Device;

        public override string ToString()
        {
            return (Device.Model ?? Device.Serial) + "   [" + Device.Serial + "]";
        }
    }

    /// <summary>Main window: layout, the app list, filtering and sorting.</summary>
    public partial class MainForm : Form
    {
        static readonly Color[] AvatarColors =
        {
            Color.FromArgb(59, 130, 246), Color.FromArgb(16, 185, 129), Color.FromArgb(245, 158, 11),
            Color.FromArgb(239, 68, 68), Color.FromArgb(139, 92, 246), Color.FromArgb(236, 72, 153),
            Color.FromArgb(20, 184, 166), Color.FromArgb(100, 116, 139)
        };

        static readonly string[] FilterNames =
        {
            "All installed apps", "User apps (installed by you)", "System apps", "Safe to remove",
            "Not used in 30 days", "Background restricted", "Disabled apps", "Removed (can restore)", "Everything"
        };

        const int FilterAll = 0, FilterUser = 1, FilterSystem = 2, FilterSafe = 3, FilterUnused = 4,
            FilterRestricted = 5, FilterDisabled = 6, FilterRemoved = 7, FilterEverything = 8;

        static readonly string[] ColumnNames = { "App", "Package name", "Type", "Status", "Safety", "Description" };

        readonly int iconPx, iconSlot, iconRequest;

        Label deviceLabel;
        ComboBox deviceBox;
        Button wifiButton, installAdbButton, reloadButton, tweaksButton, advancedButton;
        TextBox searchBox;
        ComboBox filterBox;
        Label countLabel;
        CheckBox detailsToggle;
        BufferedListView list;
        ImageList images;
        Panel emptyPanel, detailsSpacer;
        Label emptyTitle, emptyBody;
        Button emptyButton;
        Action emptyAction;
        DetailsPanel details;
        Button checkShownButton, uncheckButton, installApksButton, undoButton, moreButton;
        Button restoreButton, restrictButton, disableButton, uninstallButton;
        ContextMenuStrip moreMenu;
        ToolStripMenuItem backupMenuItem;
        ToolStripMenuItem skipStoreBackupMenuItem;
        TextBox logBox;
        ToolStripStatusLabel statusLabel;
        ToolStripProgressBar progressBar;
        Timer deviceTimer, searchTimer, selectionTimer;
        Font boldFont;

        readonly List<AppEntry> apps = new List<AppEntry>();
        readonly Dictionary<string, AppEntry> byPkg = new Dictionary<string, AppEntry>();

        string serial;
        DeviceInfo deviceInfo;
        string lastNoDeviceState;
        List<AdbDevice> readyDevices = new List<AdbDevice>();
        bool busy, loading, polling, installing, suppressCheck, suppressDeviceBox, usageKnown;
        int loadGen;
        int sortColumn;
        bool sortAscending = true;

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            using (Graphics g = CreateGraphics()) Theme.Scale = g.DpiX / 96f;
            iconPx = S(32);
            iconSlot = iconPx + S(6);
            iconRequest = iconPx > 48 ? 96 : 64;

            Text = "Debloater " + typeof(MainForm).Assembly.GetName().Version.ToString(3) + " — remove or disable Android apps";
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(S(1400), (int)(wa.Width * 0.94)), Math.Min(S(860), (int)(wa.Height * 0.92)));
            MinimumSize = new Size(Math.Min(S(900), wa.Width), Math.Min(S(560), wa.Height));
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            Theme.ApplyIcon(this);

            boldFont = new Font("Segoe UI Semibold", 10f);
            BuildUi();

            deviceTimer = new Timer { Interval = 2000 };
            deviceTimer.Tick += async delegate { await PollDevicesAsync(); };
            searchTimer = new Timer { Interval = 220 };
            searchTimer.Tick += delegate { searchTimer.Stop(); ApplyFilter(); };
            selectionTimer = new Timer { Interval = 60 };
            selectionTimer.Tick += delegate { selectionTimer.Stop(); UpdateDetails(); };

            DragEnter += OnDragEnterFiles;
            DragDrop += OnDragDropFiles;

            UpdateCounts();
        }

        static int S(int px)
        {
            return Theme.S(px);
        }

        // =====================================================================================
        // UI construction
        // =====================================================================================

        void BuildUi()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                BackColor = Theme.Surface
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, S(112)));

            root.Controls.Add(BuildHeader(), 0, 0);
            root.Controls.Add(BuildToolbar(), 0, 1);
            root.Controls.Add(BuildContent(), 0, 2);
            root.Controls.Add(BuildActions(), 0, 3);
            root.Controls.Add(BuildLog(), 0, 4);

            var strip = new StatusStrip { SizingGrip = true, BackColor = Color.White };
            statusLabel = new ToolStripStatusLabel("Starting...") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            progressBar = new ToolStripProgressBar { Visible = false, AutoSize = false, Size = new Size(S(220), S(16)) };
            strip.Items.Add(statusLabel);
            strip.Items.Add(progressBar);

            Controls.Add(root);
            Controls.Add(strip);
            root.BringToFront();
        }

        Control BuildHeader()
        {
            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.HeaderBack,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = new Padding(S(18), S(12), S(14), S(12))
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var titles = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.HeaderBack,
                Margin = Padding.Empty,
                Anchor = AnchorStyles.Left
            };
            titles.Controls.Add(new Label
            {
                Text = "Debloater",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 15f),
                Margin = Padding.Empty
            });
            deviceLabel = new Label
            {
                Text = "Starting...",
                AutoSize = true,
                ForeColor = Theme.HeaderSub,
                Margin = new Padding(S(2), S(2), 0, 0)
            };
            titles.Controls.Add(deviceLabel);
            header.Controls.Add(titles, 0, 0);

            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                BackColor = Theme.HeaderBack,
                Margin = Padding.Empty,
                Anchor = AnchorStyles.Right
            };
            deviceBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(280),
                Visible = false,
                Margin = new Padding(S(4), S(8), S(8), S(4))
            };
            deviceBox.SelectedIndexChanged += delegate { DeviceBoxChanged(); };
            wifiButton = Theme.MakeButton("Wi-Fi...", Color.FromArgb(51, 60, 80), Color.White, false);
            wifiButton.Click += delegate { OpenWifiDialog(); };
            installAdbButton = Theme.MakeButton("Install ADB", Theme.Accent, Color.White, false);
            installAdbButton.Visible = false;
            installAdbButton.Click += delegate { InstallAdbClicked(); };
            reloadButton = Theme.MakeButton("↻  Reload apps", Color.FromArgb(51, 60, 80), Color.White, false);
            reloadButton.Enabled = false;
            reloadButton.Click += delegate { ReloadClicked((ModifierKeys & Keys.Shift) == Keys.Shift); };
            tweaksButton = Theme.MakeButton("⚙  Tweaks...", Color.FromArgb(51, 60, 80), Color.White, false);
            tweaksButton.Enabled = false;
            tweaksButton.Click += delegate { OpenTweaks(); };
            advancedButton = Theme.MakeButton("✦  Advanced...", Color.FromArgb(51, 60, 80), Color.White, false);
            advancedButton.Enabled = false;
            advancedButton.Click += delegate { OpenAdvanced(); };
            var tips = new ToolTip();
            tips.SetToolTip(wifiButton, "Connect to the phone over Wi-Fi instead of a cable.");
            tips.SetToolTip(reloadButton, "Read the app list again (F5). Hold Shift to also refresh cached names and icons.");
            tips.SetToolTip(tweaksButton, "Animation speed, ad-blocking DNS, screen size, default apps, battery exemptions and more.");
            tips.SetToolTip(advancedButton, "Hidden settings, feature flags and overlays.");
            buttons.Controls.AddRange(new Control[] { deviceBox, wifiButton, installAdbButton, tweaksButton, advancedButton, reloadButton });
            header.Controls.Add(buttons, 1, 0);
            return header;
        }

        Control BuildToolbar()
        {
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Theme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(S(12), S(12), S(12), S(8))
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            searchBox = new TextBox
            {
                Anchor = AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Segoe UI", 11.5f),
                Margin = new Padding(0, 0, S(10), 0)
            };
            searchBox.HandleCreated += delegate
            {
                NativeMethods.SendMessage(searchBox.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1,
                    "Search by app name, package or description (Ctrl+F)...");
            };
            searchBox.TextChanged += delegate { searchTimer.Stop(); searchTimer.Start(); };
            searchBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    searchTimer.Stop();
                    ApplyFilter();
                    e.SuppressKeyPress = true;
                }
            };

            filterBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 10.5f),
                Width = S(250),
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, S(12), 0)
            };
            filterBox.Items.AddRange(FilterNames);
            filterBox.SelectedIndex = FilterAll;
            filterBox.SelectedIndexChanged += delegate { FilterChanged(); };

            countLabel = new Label { AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, S(12), 0) };

            detailsToggle = new CheckBox
            {
                Appearance = Appearance.Button,
                Text = "Details",
                AutoSize = false,
                Size = new Size(S(88), S(30)),
                TextAlign = ContentAlignment.MiddleCenter,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                Anchor = AnchorStyles.Left,
                Padding = new Padding(S(8), S(1), S(8), S(1)),
                Checked = AppSettings.GetBool("ShowDetails", true),
                Cursor = Cursors.Hand
            };
            detailsToggle.FlatAppearance.BorderColor = Theme.Border;
            detailsToggle.FlatAppearance.CheckedBackColor = Color.FromArgb(219, 234, 254);
            detailsToggle.CheckedChanged += delegate
            {
                AppSettings.SetBool("ShowDetails", detailsToggle.Checked);
                details.Visible = detailsToggle.Checked;
                detailsSpacer.Visible = detailsToggle.Checked;
                FitLastColumn();
                UpdateDetails();
            };

            bar.Controls.Add(searchBox, 0, 0);
            bar.Controls.Add(filterBox, 1, 0);
            bar.Controls.Add(countLabel, 2, 0);
            bar.Controls.Add(detailsToggle, 3, 0);
            return bar;
        }

        Control BuildContent()
        {
            var content = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(S(12), 0, S(12), 0),
                BackColor = Theme.Surface
            };

            images = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(iconSlot, iconSlot) };

            list = new BufferedListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f),
                SmallImageList = images,
                ShowItemToolTips = true
            };
            int[] widths = { 230, 255, 125, 90, 115, 300 };
            for (int i = 0; i < ColumnNames.Length; i++) list.Columns.Add(ColumnNames[i], S(widths[i]));
            UpdateSortHeaders();

            list.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                if (suppressCheck) return;
                var entry = e.Item.Tag as AppEntry;
                if (entry != null) entry.Checked = e.Item.Checked;
                UpdateCounts();
            };
            list.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (sortColumn == e.Column) sortAscending = !sortAscending;
                else
                {
                    sortColumn = e.Column;
                    sortAscending = e.Column != 4;
                }
                UpdateSortHeaders();
                ApplyFilter();
            };
            list.SelectedIndexChanged += delegate { selectionTimer.Stop(); selectionTimer.Start(); };
            list.Resize += delegate { FitLastColumn(); };
            list.ContextMenuStrip = BuildContextMenu();

            emptyPanel = BuildEmptyPanel();
            var holder = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            holder.Controls.Add(list);
            holder.Controls.Add(emptyPanel);

            details = new DetailsPanel { Dock = DockStyle.Right, Visible = detailsToggle.Checked };
            details.CommandRequested += delegate(AppEntry e, AppAction a) { RunAppCommand(e, a); };
            details.PlayStoreRequested += delegate(AppEntry e) { OpenPlayStore(e); };
            details.ControlsRequested += delegate(AppEntry e) { OpenAppControls(e); };
            detailsSpacer = new Panel { Dock = DockStyle.Right, Width = S(10), BackColor = Theme.Surface, Visible = detailsToggle.Checked };

            // Docking goes from the back of the z-order: details, then spacer, then the list fills the rest.
            content.Controls.Add(holder);
            content.Controls.Add(detailsSpacer);
            content.Controls.Add(details);
            return content;
        }

        Panel BuildEmptyPanel()
        {
            var outer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Visible = false
            };
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
            outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 60));

            var box = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Anchor = AnchorStyles.None,
                BackColor = Color.White,
                Padding = new Padding(S(24))
            };
            emptyTitle = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI Semibold", 16f),
                ForeColor = Theme.Ink,
                Margin = new Padding(0, 0, 0, S(10))
            };
            emptyBody = new Label
            {
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(S(640), 0),
                Font = new Font("Segoe UI", 10.5f),
                ForeColor = Color.FromArgb(55, 65, 81),
                Margin = new Padding(0, 0, 0, S(18))
            };
            emptyButton = Theme.MakeButton("", Theme.Accent, Color.White, false);
            emptyButton.Font = new Font("Segoe UI Semibold", 11f);
            emptyButton.Padding = new Padding(S(20), S(6), S(20), S(6));
            emptyButton.Margin = Padding.Empty;
            emptyButton.Click += delegate { if (emptyAction != null) emptyAction(); };

            box.Controls.Add(emptyTitle);
            box.Controls.Add(emptyBody);
            box.Controls.Add(emptyButton);
            outer.Controls.Add(box, 0, 1);
            return outer;
        }

        Control BuildActions()
        {
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Theme.Surface,
                Margin = Padding.Empty,
                Padding = new Padding(S(8), S(8), S(8), S(2))
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var left = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = Padding.Empty, BackColor = Theme.Surface };
            checkShownButton = Theme.MakeButton("Check all shown", Color.White, Theme.Ink, true);
            checkShownButton.Click += delegate { SetCheckedForShown(true); };
            uncheckButton = Theme.MakeButton("Uncheck all", Color.White, Theme.Ink, true);
            uncheckButton.Click += delegate { UncheckAll(); };
            installApksButton = Theme.MakeButton("Install APKs...", Color.White, Theme.Ink, true);
            installApksButton.Click += delegate { InstallApksClicked(); };
            undoButton = Theme.MakeButton("↶  Undo changes...", Color.White, Theme.Ink, true);
            undoButton.Click += delegate { UndoClicked(); };
            moreButton = Theme.MakeButton("More ▾", Color.White, Theme.Ink, true);
            moreMenu = BuildMoreMenu();
            moreButton.Click += delegate { moreMenu.Show(moreButton, new Point(0, moreButton.Height)); };
            left.Controls.AddRange(new Control[] { checkShownButton, uncheckButton, installApksButton, undoButton, moreButton });

            var right = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty, BackColor = Theme.Surface };
            restoreButton = Theme.MakeButton("Restore", Theme.Good, Color.White, false);
            restoreButton.Click += delegate { ActionButtonClicked(AppAction.Restore); };
            restrictButton = Theme.MakeButton("Restrict background", Theme.Purple, Color.White, false);
            restrictButton.Click += delegate { ActionButtonClicked(AppAction.RestrictBackground); };
            disableButton = Theme.MakeButton("Disable", Theme.Warn, Color.White, false);
            disableButton.Click += delegate { ActionButtonClicked(AppAction.Disable); };
            uninstallButton = Theme.MakeButton("Uninstall", Theme.Danger, Color.White, false);
            uninstallButton.Click += delegate { ActionButtonClicked(AppAction.Uninstall); };
            right.Controls.AddRange(new Control[] { restoreButton, restrictButton, disableButton, uninstallButton });

            var tips = new ToolTip();
            tips.SetToolTip(restoreButton, "Bring checked apps back to normal: restore removed apps, enable disabled ones, allow background.");
            tips.SetToolTip(restrictButton, "Keep the app, but stop it running in the background (saves battery, fewer notifications).");
            tips.SetToolTip(disableButton, "Turn the app off. It stays on the phone but can't run. Undo with Restore.");
            tips.SetToolTip(uninstallButton, "Remove the checked apps. System apps can be restored later; user apps are backed up first.");
            tips.SetToolTip(installApksButton, "Install .apk / .apks / .xapk files. You can also drag files or folders onto the window.");
            tips.SetToolTip(undoButton, "See every app changed with Debloater on this phone and put them back.");

            bar.Controls.Add(left, 0, 0);
            bar.Controls.Add(right, 1, 0);
            return bar;
        }

        ContextMenuStrip BuildMoreMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("Save list of apps...", null, delegate { SaveList(); }));
            menu.Items.Add(new ToolStripMenuItem("Load list of apps...", null, delegate { LoadList(); }));
            menu.Items.Add(new ToolStripSeparator());
            var health = new ToolStripMenuItem("Check phone health (crashes since changes)", null, delegate { HealthCheckClicked(); });
            menu.Items.Add(health);
            menu.Items.Add(new ToolStripMenuItem("Open history log", null, delegate { OpenHistory(); }));
            menu.Items.Add(new ToolStripMenuItem("Open APK backups folder", null, delegate { OpenBackups(); }));
            menu.Items.Add(new ToolStripSeparator());
            backupMenuItem = new ToolStripMenuItem("Back up user apps before uninstalling")
            {
                CheckOnClick = true,
                Checked = AppSettings.GetBool("BackupApks", true)
            };
            backupMenuItem.CheckedChanged += delegate { AppSettings.SetBool("BackupApks", backupMenuItem.Checked); };
            menu.Items.Add(backupMenuItem);
            skipStoreBackupMenuItem = new ToolStripMenuItem("    ...except Play Store apps (faster; Undo opens the Play Store)")
            {
                CheckOnClick = true,
                Checked = AppSettings.GetBool("SkipPlayStoreBackups", true)
            };
            skipStoreBackupMenuItem.CheckedChanged += delegate { AppSettings.SetBool("SkipPlayStoreBackups", skipStoreBackupMenuItem.Checked); };
            menu.Items.Add(skipStoreBackupMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Update safety list (UAD-ng)", null, async delegate { await UpdateUadAsync(true); }));
            var refresh = new ToolStripMenuItem("Refresh cached names && icons", null, delegate { ReloadClicked(true); });
            menu.Items.Add(refresh);
            menu.Opening += delegate
            {
                bool haveApps = apps.Count > 0 && !busy && !loading;
                menu.Items[0].Enabled = haveApps;
                menu.Items[1].Enabled = haveApps;
                bool canUsePhone = serial != null && !busy && !loading;
                refresh.Enabled = canUsePhone;
                health.Enabled = canUsePhone && deviceInfo != null;
                skipStoreBackupMenuItem.Enabled = backupMenuItem.Checked;
            };
            return menu;
        }

        Control BuildLog()
        {
            var outer = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(S(12), S(4), S(12), S(10)), BackColor = Theme.Surface };
            var inner = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(17, 22, 34), Padding = new Padding(S(10), S(6), S(4), S(6)) };
            logBox = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = inner.BackColor,
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Consolas", 9.5f),
                WordWrap = true
            };
            inner.Controls.Add(logBox);
            outer.Controls.Add(inner);
            return outer;
        }

        ContextMenuStrip BuildContextMenu()
        {
            var menu = new ContextMenuStrip();
            var copyPkg = new ToolStripMenuItem("Copy package name", null, delegate { CopySelected(true); });
            var copyName = new ToolStripMenuItem("Copy app name", null, delegate { CopySelected(false); });
            var check = new ToolStripMenuItem("Check selected", null, delegate { SetCheckedForSelected(true); });
            var uncheck = new ToolStripMenuItem("Uncheck selected", null, delegate { SetCheckedForSelected(false); });
            var launch = new ToolStripMenuItem("Open app on phone", null, delegate { RunAppCommand(FirstSelected(), AppAction.Launch); });
            var info = new ToolStripMenuItem("App info on phone", null, delegate { RunAppCommand(FirstSelected(), AppAction.OpenAppInfo); });
            var stop = new ToolStripMenuItem("Force stop", null, delegate { RunAppCommand(FirstSelected(), AppAction.ForceStop); });
            var clear = new ToolStripMenuItem("Clear data...", null, delegate { RunAppCommand(FirstSelected(), AppAction.ClearData); });
            var store = new ToolStripMenuItem("Play Store page", null, delegate { OpenPlayStore(FirstSelected()); });
            var controls = new ToolStripMenuItem("App controls...", null, delegate { OpenAppControls(FirstSelected()); });
            var uninstall = new ToolStripMenuItem("Uninstall selected", null, delegate { ContextAction(AppAction.Uninstall); });
            var disable = new ToolStripMenuItem("Disable selected", null, delegate { ContextAction(AppAction.Disable); });
            var restrict = new ToolStripMenuItem("Restrict background of selected", null, delegate { ContextAction(AppAction.RestrictBackground); });
            var restore = new ToolStripMenuItem("Restore selected", null, delegate { ContextAction(AppAction.Restore); });
            menu.Items.AddRange(new ToolStripItem[]
            {
                copyPkg, copyName, new ToolStripSeparator(), check, uncheck, new ToolStripSeparator(),
                launch, info, stop, clear, controls, store, new ToolStripSeparator(),
                uninstall, disable, restrict, restore
            });
            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                List<AppEntry> sel = SelectedEntries();
                if (sel.Count == 0)
                {
                    e.Cancel = true;
                    return;
                }
                bool can = CanAct();
                AppEntry one = sel.Count == 1 ? sel[0] : null;
                launch.Enabled = can && one != null && one.Installed && one.Enabled && one.Launchable != 0;
                info.Enabled = can && one != null && one.Installed;
                stop.Enabled = can && one != null && one.Installed;
                clear.Enabled = can && one != null && one.Installed;
                controls.Enabled = can && one != null && one.Installed;
                store.Enabled = one != null;
                uninstall.Enabled = can && BuildJobs(sel, AppAction.Uninstall).Count > 0;
                disable.Enabled = can && BuildJobs(sel, AppAction.Disable).Count > 0;
                restrict.Enabled = can && BuildJobs(sel, AppAction.RestrictBackground).Count > 0;
                restore.Enabled = can && BuildJobs(sel, AppAction.Restore).Count > 0;
            };
            return menu;
        }

        void FitLastColumn()
        {
            if (list.Columns.Count < ColumnNames.Length) return;
            int last = ColumnNames.Length - 1;
            int used = 0;
            for (int i = 0; i < last; i++) used += list.Columns[i].Width;
            int w = list.ClientSize.Width - used - SystemInformation.VerticalScrollBarWidth - 4;
            list.Columns[last].Width = Math.Max(S(160), w);
        }

        void UpdateSortHeaders()
        {
            for (int i = 0; i < list.Columns.Count; i++)
            {
                string arrow = i == sortColumn ? (sortAscending ? "  ▲" : "  ▼") : "";
                list.Columns[i].Text = ColumnNames[i] + arrow;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                searchBox.Focus();
                searchBox.SelectAll();
                return true;
            }
            if (keyData == Keys.F5 || keyData == (Keys.Shift | Keys.F5))
            {
                if (reloadButton.Enabled) ReloadClicked(keyData != Keys.F5);
                return true;
            }
            if (keyData == Keys.Escape && searchBox.Focused && searchBox.Text.Length > 0)
            {
                searchBox.Text = "";
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // =====================================================================================
        // Empty / status states
        // =====================================================================================

        void ShowEmpty(string title, string body, string buttonText, Action action)
        {
            emptyTitle.Text = title;
            emptyBody.Text = body;
            emptyAction = action;
            emptyButton.Visible = buttonText != null;
            if (buttonText != null) emptyButton.Text = buttonText;
            list.Visible = false;
            emptyPanel.Visible = true;
            details.ShowNone(false);
        }

        void ShowList()
        {
            emptyPanel.Visible = false;
            list.Visible = true;
        }

        void ShowNoDevice(string state)
        {
            if (state == "unauthorized")
            {
                deviceLabel.Text = "Phone found — waiting for you to allow USB debugging";
                ShowEmpty("Check your phone",
                    "Unlock your phone and tap Allow on the \"Allow USB debugging?\" popup " +
                    "(tick \"Always allow from this computer\").\n\n" +
                    "No popup? Unplug the cable and plug it back in. If it still doesn't appear, open " +
                    "Developer options, tap \"Revoke USB debugging authorisations\", then reconnect.",
                    null, null);
            }
            else if (state == "offline")
            {
                deviceLabel.Text = "Phone connection is offline";
                ShowEmpty("Phone is offline", "Unplug the USB cable and plug it in again. Make sure the phone is unlocked.", null, null);
            }
            else if (state != null && state.StartsWith("other:"))
            {
                deviceLabel.Text = "Phone is in \"" + state.Substring(6) + "\" mode";
                ShowEmpty("Phone isn't ready",
                    "Your phone was found, but it's in \"" + state.Substring(6) + "\" mode. Boot it normally and unlock it.",
                    null, null);
            }
            else
            {
                deviceLabel.Text = "Waiting for phone...";
                ShowEmpty("Connect your phone",
                    "1.  On the phone open Settings › About device › Version and tap Build number 7 times.\n" +
                    "2.  Open Settings › Additional settings › Developer options and turn on USB debugging.\n" +
                    "3.  Plug the phone into this PC with a USB cable (pick \"File transfer\" if asked).\n" +
                    "4.  Tap Allow on the \"Allow USB debugging?\" popup on the phone.\n\n" +
                    "The phone will show up here automatically. (Menu names are for realme UI; other phones are similar.)\n" +
                    "No cable? Use the Wi-Fi button at the top.",
                    "Connect over Wi-Fi...", OpenWifiDialog);
            }
        }

        string statusBeforeHint; // status to put back when the user leaves a filter that shows a hint

        void SetStatus(string text)
        {
            statusBeforeHint = null;
            statusLabel.Text = text;
        }

        void Log(string text)
        {
            if (logBox.TextLength > 300000) logBox.Text = logBox.Text.Substring(150000);
            logBox.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + Environment.NewLine);
            AppLog.Write(text);
        }

        // =====================================================================================
        // List items
        // =====================================================================================

        void ResetApps()
        {
            suppressCheck = true;
            list.Items.Clear();
            suppressCheck = false;
            apps.Clear();
            byPkg.Clear();
            images.Images.Clear();
        }

        void AddLoadedApp(AppEntry e, Bitmap icon, Image big)
        {
            if (byPkg.ContainsKey(e.Package)) return;
            PackageHints.Apply(e);
            e.UninstallBlocked = deviceInfo != null && ProtectedApps.IsBlocked(deviceInfo.DeviceId, e.Package);
            e.BigIcon = big;
            if (icon == null) icon = MakeAvatar(e);
            images.Images.Add(icon);
            e.IconIndex = images.Images.Count - 1;
            apps.Add(e);
            byPkg.Add(e.Package, e);
            CreateItem(e);
            if (loading && Matches(e, searchBox.Text.Trim()))
            {
                suppressCheck = true;
                list.Items.Add(e.Item);
                suppressCheck = false;
            }
        }

        static Bitmap MakeSlotIcon(Image src, int size, int slot)
        {
            var bmp = new Bitmap(slot, slot, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                int off = (slot - size) / 2;
                g.DrawImage(src, new Rectangle(off, off, size, size));
            }
            return bmp;
        }

        Bitmap MakeAvatar(AppEntry e)
        {
            var bmp = new Bitmap(iconSlot, iconSlot, PixelFormat.Format32bppArgb);
            string basis = e.Label == e.Package ? e.Package.Substring(e.Package.LastIndexOf('.') + 1) : e.Label;
            string letter = basis.Length > 0 ? basis.Substring(0, 1).ToUpperInvariant() : "?";
            Color c = AvatarColors[(e.Package.GetHashCode() & 0x7fffffff) % AvatarColors.Length];
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                int off = (iconSlot - iconPx) / 2;
                var rect = new RectangleF(off + 1, off + 1, iconPx - 2, iconPx - 2);
                using (GraphicsPath path = RoundedRect(rect, iconPx * 0.28f))
                using (var brush = new SolidBrush(c))
                {
                    g.FillPath(brush, path);
                }
                using (var font = new Font("Segoe UI Semibold", iconPx * 0.44f, GraphicsUnit.Pixel))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(letter, font, Brushes.White, rect, sf);
                }
            }
            return bmp;
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        void CreateItem(AppEntry e)
        {
            var item = new ListViewItem(e.Label);
            item.UseItemStyleForSubItems = false;
            for (int i = 1; i < ColumnNames.Length; i++) item.SubItems.Add("");
            item.SubItems[1].Text = e.Package;
            item.ImageIndex = e.IconIndex;
            item.Tag = e;
            e.Item = item;
            StyleItem(e);
        }

        void StyleItem(AppEntry e)
        {
            ListViewItem it = e.Item;
            if (it == null) return;
            it.Text = e.Label;
            it.SubItems[2].Text = e.TypeText;
            it.SubItems[3].Text = e.StatusText;
            it.SubItems[4].Text = e.SafetyText;
            it.SubItems[5].Text = e.ListNote;

            it.ForeColor = e.Installed ? Theme.Ink : Theme.Muted;
            it.SubItems[1].ForeColor = Theme.Muted;
            it.SubItems[2].ForeColor = e.IsSystem ? Theme.Muted : Theme.Accent;

            if (!e.Installed) it.SubItems[3].ForeColor = Theme.Danger;
            else if (!e.Enabled) it.SubItems[3].ForeColor = Theme.Warn;
            else if (e.BgRestricted) it.SubItems[3].ForeColor = Theme.Purple;
            else it.SubItems[3].ForeColor = Theme.Good;

            Color sc = Theme.SafetyColor(e.Safety);
            it.SubItems[4].ForeColor = sc;
            it.SubItems[4].Font = e.Safety == Safety.Unsafe ? boldFont : list.Font;
            it.SubItems[5].ForeColor = e.Safety == Safety.Unsafe ? Theme.Danger : Theme.Muted;

            it.ToolTipText = e.Label + "\n" + e.Package + "\n" + e.TypeText + " · " + e.StatusText +
                             (e.SafetyText.Length > 0 ? " · " + e.SafetyText : "") +
                             (e.ListNote.Length == 0 ? "" : "\n" + e.ListNote);
        }

        static bool NotUsedRecently(AppEntry e)
        {
            if (e.Launchable == 0 || e.LastUsed < 0) return false;
            return e.LastUsed == 0 || Theme.NowMs() - e.LastUsed > 30L * 24 * 60 * 60 * 1000;
        }

        bool Matches(AppEntry e, string query)
        {
            bool pass;
            switch (filterBox.SelectedIndex)
            {
                case FilterUser: pass = e.Installed && !e.IsSystem; break;
                case FilterSystem: pass = e.Installed && e.IsSystem; break;
                case FilterSafe: pass = e.Installed && e.Safety == Safety.Recommended; break;
                case FilterUnused: pass = e.Installed && NotUsedRecently(e); break;
                case FilterRestricted: pass = e.Installed && e.BgRestricted; break;
                case FilterDisabled: pass = e.Installed && !e.Enabled; break;
                case FilterRemoved: pass = !e.Installed; break;
                case FilterEverything: pass = true; break;
                default: pass = e.Installed; break;
            }
            if (!pass) return false;
            if (query.Length == 0) return true;
            return e.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   e.Package.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (e.Note != null && e.Note.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        int CompareEntries(AppEntry a, AppEntry b)
        {
            int r;
            switch (sortColumn)
            {
                case 1: r = string.Compare(a.Package, b.Package, StringComparison.OrdinalIgnoreCase); break;
                case 2: r = string.Compare(a.TypeText, b.TypeText, StringComparison.OrdinalIgnoreCase); break;
                case 3: r = string.Compare(a.StatusText, b.StatusText, StringComparison.OrdinalIgnoreCase); break;
                case 4: r = ((int)a.Safety).CompareTo((int)b.Safety); break;
                case 5: r = string.Compare(a.Note, b.Note, StringComparison.CurrentCultureIgnoreCase); break;
                default: r = 0; break;
            }
            if (!sortAscending) r = -r;
            if (r == 0) r = string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase) * (sortColumn == 0 && !sortAscending ? -1 : 1);
            if (r == 0) r = string.Compare(a.Package, b.Package, StringComparison.OrdinalIgnoreCase);
            return r;
        }

        void FilterChanged()
        {
            ApplyFilter();
            string hint = null;
            if (filterBox.SelectedIndex == FilterUnused)
                hint = apps.Count > 0 && !usageKnown
                    ? "This phone didn't share app usage data, so \"Not used in 30 days\" can't be worked out."
                    : "Apps with a home-screen icon that you haven't opened in 30 days (or ever).";
            if (hint != null)
            {
                string before = statusBeforeHint ?? statusLabel.Text;
                SetStatus(hint);
                statusBeforeHint = before;
            }
            else if (statusBeforeHint != null)
            {
                SetStatus(statusBeforeHint);
            }
        }

        void ApplyFilter()
        {
            string q = searchBox.Text.Trim();
            List<AppEntry> visible = apps.Where(a => Matches(a, q)).ToList();
            visible.Sort(CompareEntries);

            var items = new ListViewItem[visible.Count];
            for (int i = 0; i < visible.Count; i++)
            {
                visible[i].Item.Checked = visible[i].Checked;
                items[i] = visible[i].Item;
            }

            list.BeginUpdate();
            suppressCheck = true;
            list.Items.Clear();
            list.Items.AddRange(items);
            suppressCheck = false;
            list.EndUpdate();
            UpdateCounts();
            UpdateDetails();
        }

        void UpdateCounts()
        {
            int checkedCount = apps.Count(a => a.Checked);
            countLabel.Text = list.Items.Count + " shown   ·   " + checkedCount + " checked";

            string suffix = checkedCount > 0 ? "  (" + checkedCount + ")" : "";
            uninstallButton.Text = "Uninstall" + suffix;
            disableButton.Text = "Disable" + suffix;
            restrictButton.Text = "Restrict background" + suffix;
            restoreButton.Text = "Restore" + suffix;

            bool can = CanAct();
            uninstallButton.Enabled = can;
            disableButton.Enabled = can;
            restrictButton.Enabled = can;
            restoreButton.Enabled = can;
            installApksButton.Enabled = serial != null && !busy && !loading && !installing;
            undoButton.Enabled = can;
            reloadButton.Enabled = serial != null && !busy && !loading;
            tweaksButton.Enabled = serial != null && deviceInfo != null && !busy && !loading;
            advancedButton.Enabled = tweaksButton.Enabled;
            bool haveApps = apps.Count > 0 && !busy && !loading;
            checkShownButton.Enabled = haveApps;
            uncheckButton.Enabled = haveApps;
        }

        bool CanAct()
        {
            return serial != null && !busy && !loading && !installing && apps.Count > 0;
        }

        List<AppEntry> SelectedEntries()
        {
            var result = new List<AppEntry>();
            foreach (ListViewItem it in list.SelectedItems)
            {
                var e = it.Tag as AppEntry;
                if (e != null) result.Add(e);
            }
            return result;
        }

        AppEntry FirstSelected()
        {
            List<AppEntry> sel = SelectedEntries();
            return sel.Count > 0 ? sel[0] : null;
        }

        void UpdateDetails()
        {
            if (!details.Visible) return;
            List<AppEntry> sel = SelectedEntries();
            if (sel.Count == 1)
            {
                AppEntry e = sel[0];
                Image fallback = null;
                if (e.BigIcon == null && e.IconIndex >= 0 && e.IconIndex < images.Images.Count) fallback = images.Images[e.IconIndex];
                details.ShowEntry(e, fallback, usageKnown, CanAct());
            }
            else if (sel.Count > 1)
            {
                details.ShowMulti(sel.Count);
            }
            else
            {
                details.ShowNone(apps.Count > 0);
            }
        }

        void SetCheckedForShown(bool value)
        {
            list.BeginUpdate();
            suppressCheck = true;
            foreach (ListViewItem it in list.Items)
            {
                it.Checked = value;
                ((AppEntry)it.Tag).Checked = value;
            }
            suppressCheck = false;
            list.EndUpdate();
            UpdateCounts();
        }

        void SetCheckedForSelected(bool value)
        {
            suppressCheck = true;
            foreach (ListViewItem it in list.SelectedItems)
            {
                it.Checked = value;
                ((AppEntry)it.Tag).Checked = value;
            }
            suppressCheck = false;
            UpdateCounts();
        }

        void UncheckAll()
        {
            foreach (AppEntry a in apps) a.Checked = false;
            list.BeginUpdate();
            suppressCheck = true;
            foreach (ListViewItem it in list.Items) it.Checked = false;
            suppressCheck = false;
            list.EndUpdate();
            UpdateCounts();
        }

        void CopySelected(bool package)
        {
            List<AppEntry> sel = SelectedEntries();
            if (sel.Count == 0) return;
            string text = string.Join(Environment.NewLine, sel.Select(a => package ? a.Package : a.Label).ToArray());
            try
            {
                Clipboard.SetText(text);
                SetStatus("Copied " + sel.Count + " to the clipboard");
            }
            catch (Exception) { }
        }
    }
}
