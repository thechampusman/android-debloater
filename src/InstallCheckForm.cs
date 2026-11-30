using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Shows what the phone found about each APK before installing, and lets you pick which to install.</summary>
    class InstallCheckForm : Form
    {
        readonly ListView list;
        readonly TextBox details;
        readonly Button installButton;
        public List<InstallPlan> Selected = new List<InstallPlan>();

        static int S(int px)
        {
            return Theme.S(px);
        }

        public static string VerdictText(Verdict v, string summary)
        {
            switch (v)
            {
                case Verdict.Ready: return "✔  " + summary;
                case Verdict.Warning: return "⚠  " + summary;
                case Verdict.Blocked: return "✖  " + summary;
                default: return "?  " + summary;
            }
        }

        static Color VerdictColor(Verdict v)
        {
            switch (v)
            {
                case Verdict.Ready: return Theme.Good;
                case Verdict.Warning: return Theme.Amber;
                case Verdict.Blocked: return Theme.Danger;
                default: return Theme.Muted;
            }
        }

        public InstallCheckForm(List<InstallPlan> plans, string phoneName)
        {
            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Install apps — checked on " + phoneName;
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(920), S(600));
            MinimumSize = new Size(S(640), S(420));
            ShowInTaskbar = false;
            MinimizeBox = false;

            int blocked = plans.Count(p => p.Verdict.Level == Verdict.Blocked);
            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(58),
                Padding = new Padding(S(14), S(12), S(14), 0),
                ForeColor = Theme.Ink,
                Text = "Debloater asked the phone about each app before installing it. Select an app to see what was found." +
                       (blocked > 0 ? " Apps that won't install are unticked." : "")
            };

            var images = new ImageList { ImageSize = new Size(S(32), S(32)), ColorDepth = ColorDepth.Depth32Bit };
            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                BorderStyle = BorderStyle.FixedSingle,
                SmallImageList = images
            };
            list.Columns.Add("App", S(250));
            list.Columns.Add("Version", S(140));
            list.Columns.Add("Check", S(250));
            list.Columns.Add("File", S(230));
            foreach (InstallPlan p in plans)
            {
                var it = new ListViewItem(p.Name);
                if (p.Check != null && p.Check.Icon != null)
                {
                    images.Images.Add(p.Check.Icon);
                    it.ImageIndex = images.Images.Count - 1;
                }
                string version = p.Check != null && p.Check.Error == null ? p.Check.VersionName : "";
                it.SubItems.Add(version);
                it.SubItems.Add(VerdictText(p.Verdict.Level, p.Verdict.Summary));
                it.SubItems.Add(p.Set.Name + (p.Set.Files.Count > 1 ? "  (" + p.Set.Files.Count + " parts)" : ""));
                it.UseItemStyleForSubItems = false;
                it.SubItems[2].ForeColor = VerdictColor(p.Verdict.Level);
                it.Tag = p;
                it.Checked = p.Verdict.Level != Verdict.Blocked;
                list.Items.Add(it);
            }
            list.ItemChecked += delegate { UpdateButton(); };
            list.SelectedIndexChanged += delegate { ShowDetails(); };

            details = new TextBox
            {
                Dock = DockStyle.Bottom,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Height = S(190),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var holder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(14), S(2), S(14), 0) };
            holder.Controls.Add(list);
            holder.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = S(8) });
            holder.Controls.Add(details);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(S(10), S(8), S(10), S(10))
            };
            var cancel = Theme.MakeButton("Cancel", Color.White, Theme.Ink, true);
            cancel.DialogResult = DialogResult.Cancel;
            installButton = Theme.MakeButton("Install", Theme.Accent, Color.White, false);
            installButton.Click += delegate
            {
                Selected = list.CheckedItems.Cast<ListViewItem>().Select(i => (InstallPlan)i.Tag).ToList();
                List<InstallPlan> risky = Selected.Where(p => p.Verdict.Level == Verdict.Blocked).ToList();
                if (risky.Count > 0 && MessageBox.Show(this,
                        "The phone is expected to refuse " + string.Join(", ", risky.Select(p => p.Name).ToArray()) +
                        ". Try anyway?", "Install", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                DialogResult = DialogResult.OK;
            };
            bottom.Controls.AddRange(new Control[] { cancel, installButton });

            Controls.Add(holder);
            Controls.Add(intro);
            Controls.Add(bottom);
            AcceptButton = installButton;
            CancelButton = cancel;
            if (list.Items.Count > 0) list.Items[0].Selected = true;
            UpdateButton();
        }

        void UpdateButton()
        {
            int n = list.CheckedItems.Count;
            installButton.Enabled = n > 0;
            installButton.Text = n > 1 ? "Install " + n + " apps" : "Install";
        }

        void ShowDetails()
        {
            if (list.SelectedItems.Count == 0)
            {
                details.Text = "";
                return;
            }
            var p = (InstallPlan)list.SelectedItems[0].Tag;
            var sb = new StringBuilder();
            sb.AppendLine(p.Name + (p.Package != null && p.Package != p.Name ? "   ·   " + p.Package : "") +
                          (p.Check != null && p.Check.Error == null && p.Check.VersionName.Length > 0 ? "   ·   version " + p.Check.VersionName : ""));
            sb.AppendLine(VerdictText(p.Verdict.Level, p.Verdict.Summary));
            sb.AppendLine();
            foreach (string l in p.Verdict.Lines) sb.AppendLine(l);
            details.Text = sb.ToString().Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
        }
    }
}
