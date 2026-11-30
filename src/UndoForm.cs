using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Lists apps changed with Debloater on this phone that aren't back to normal, and lets you undo them.</summary>
    class UndoForm : Form
    {
        readonly ListView list;
        readonly Button undoButton;
        public List<UndoItem> Selected = new List<UndoItem>();

        static int S(int px)
        {
            return Theme.S(px);
        }

        public UndoForm(List<UndoItem> items, string phoneName)
        {
            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Undo changes";
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Theme.Surface;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(900), S(500));
            MinimumSize = new Size(S(600), S(360));
            ShowInTaskbar = false;
            MinimizeBox = false;

            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(58),
                Padding = new Padding(S(14), S(12), S(14), 0),
                Text = "Apps changed with Debloater on " + phoneName + " that aren't back to normal yet. " +
                       "Ticked apps will be restored, re-enabled, allowed in the background, or reinstalled from their APK backup.",
                ForeColor = Theme.Ink
            };

            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                BorderStyle = BorderStyle.FixedSingle
            };
            list.Columns.Add("App", S(190));
            list.Columns.Add("Package name", S(215));
            list.Columns.Add("What was changed", S(150));
            list.Columns.Add("Now", S(100));
            list.Columns.Add("Undo will", S(205));
            foreach (UndoItem item in items)
            {
                var it = new ListViewItem(item.Label);
                it.SubItems.Add(item.Package);
                it.SubItems.Add(item.Changes);
                it.SubItems.Add(item.Now);
                it.SubItems.Add(item.UndoText);
                it.Tag = item;
                it.Checked = item.Possible;
                if (!item.Possible) it.ForeColor = Theme.Muted;
                list.Items.Add(it);
            }
            list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
            {
                var item = (UndoItem)list.Items[e.Index].Tag;
                if (!item.Possible) e.NewValue = CheckState.Unchecked;
            };
            list.ItemChecked += delegate { UpdateButton(); };

            var listHolder = new Panel { Dock = DockStyle.Fill, Padding = new Padding(S(14), S(4), S(14), 0) };
            listHolder.Controls.Add(list);

            var bottom = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(S(10), S(8), S(10), S(10))
            };
            var cancel = Theme.MakeButton("Cancel", Color.White, Theme.Ink, true);
            cancel.DialogResult = DialogResult.Cancel;
            undoButton = Theme.MakeButton("Undo selected", Theme.Accent, Color.White, false);
            undoButton.Click += delegate
            {
                Selected = list.CheckedItems.Cast<ListViewItem>().Select(i => (UndoItem)i.Tag).Where(i => i.Possible).ToList();
                DialogResult = DialogResult.OK;
            };
            var all = Theme.MakeButton("Tick all", Color.White, Theme.Ink, true);
            all.Click += delegate { foreach (ListViewItem i in list.Items) i.Checked = ((UndoItem)i.Tag).Possible; };
            var none = Theme.MakeButton("Untick all", Color.White, Theme.Ink, true);
            none.Click += delegate { foreach (ListViewItem i in list.Items) i.Checked = false; };
            bottom.Controls.AddRange(new Control[] { cancel, undoButton, none, all });

            Controls.Add(listHolder);
            Controls.Add(intro);
            Controls.Add(bottom);
            AcceptButton = undoButton;
            CancelButton = cancel;
            UpdateButton();
        }

        void UpdateButton()
        {
            int n = list.CheckedItems.Count;
            undoButton.Enabled = n > 0;
            undoButton.Text = n > 0 ? "Undo selected (" + n + ")" : "Undo selected";
        }
    }
}
