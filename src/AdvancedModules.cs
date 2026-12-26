using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>
    /// The ADB modules tab: load a module (a ZIP of shell scripts), read exactly what it will run, and run it
    /// over Debloater's ADB connection. These are third-party scripts with ADB-level power, so the window always
    /// shows the full script and asks before running.
    /// </summary>
    class ModulesTab : TabPage, IAdvancedTab
    {
        readonly AdvancedForm owner;
        readonly ListBox list;
        readonly Label title, meta;
        readonly TextBox script;
        readonly Label scriptLabel;
        readonly Button runAction, runService, remove, add;
        readonly TextBox output;
        readonly Label outputLabel;
        bool loaded;

        static int S(int px)
        {
            return Theme.S(px);
        }

        public ModulesTab(AdvancedForm owner)
        {
            this.owner = owner;
            Text = "ADB modules";
            BackColor = Theme.Surface;
            Padding = new Padding(S(12));

            var intro = new Label
            {
                Dock = DockStyle.Top,
                AutoSize = false,
                Height = S(66),
                UseMnemonic = false,
                ForeColor = Color.FromArgb(146, 64, 14),
                BackColor = Color.FromArgb(254, 243, 199),
                Padding = new Padding(S(10), S(8), S(10), S(8)),
                Text = "ADB modules are shell scripts other people write, to tweak the phone the way Shizuku managers do. " +
                       "Debloater runs them with the same ADB-level power it uses itself — enough to change settings and apps, " +
                       "but not root. Read the script below before you run it, and only run modules from someone you trust. " +
                       "Debloater can't undo what a module does."
            };

            // left: the list of modules + add button
            var left = new Panel { Dock = DockStyle.Left, Width = S(260), Padding = new Padding(0, S(8), S(10), 0) };
            add = Theme.MakeButton("+  Add a module (ZIP)...", Theme.Accent, Color.White, false);
            add.Dock = DockStyle.Bottom;
            add.Click += delegate { if (!owner.Working) AddClicked(); };
            list = new ListBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.75f), IntegralHeight = false };
            list.SelectedIndexChanged += delegate { ShowSelected(); };
            var listLabel = new Label { Dock = DockStyle.Top, AutoSize = false, Height = S(22), Text = "Modules you've added", ForeColor = Theme.Muted };
            left.Controls.Add(list);
            left.Controls.Add(listLabel);
            left.Controls.Add(add);

            // right: details, script, run buttons, output
            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(S(8), S(8), 0, 0) };
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));            // title
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));            // meta
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));            // script label + buttons
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 58));         // script
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));            // output label
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 42));         // output

            title = new Label { AutoSize = true, UseMnemonic = false, Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Ink, Margin = new Padding(0, 0, 0, S(2)) };
            meta = new Label { AutoSize = true, UseMnemonic = false, ForeColor = Theme.Muted, MaximumSize = new Size(S(760), 0), Margin = new Padding(0, 0, 0, S(6)) };

            var scriptRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            scriptRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scriptRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            scriptLabel = new Label { Text = "What it will run", AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), ForeColor = Theme.Ink, Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Margin = new Padding(0, S(6), 0, S(4)) };
            var runButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            runService = Theme.MakeButton("Run boot script", Color.White, Theme.Ink, true);
            runService.Click += async delegate { if (!owner.Working) await RunAsync(true); };
            runAction = Theme.MakeButton("▶  Run", Theme.Accent, Color.White, false);
            runAction.Click += async delegate { if (!owner.Working) await RunAsync(false); };
            remove = Theme.MakeButton("Remove", Color.White, Theme.Danger, true);
            remove.Click += delegate { if (!owner.Working) RemoveClicked(); };
            runButtons.Controls.AddRange(new Control[] { remove, runService, runAction });
            scriptRow.Controls.Add(scriptLabel, 0, 0);
            scriptRow.Controls.Add(runButtons, 1, 0);

            script = Mono(true);
            outputLabel = new Label { Text = "Output", AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), ForeColor = Theme.Ink, Margin = new Padding(0, S(6), 0, S(4)) };
            output = Mono(false);
            output.BackColor = Color.FromArgb(17, 22, 34);
            output.ForeColor = Color.FromArgb(203, 213, 225);

            right.Controls.Add(title, 0, 0);
            right.Controls.Add(meta, 0, 1);
            right.Controls.Add(scriptRow, 0, 2);
            right.Controls.Add(script, 0, 3);
            right.Controls.Add(outputLabel, 0, 4);
            right.Controls.Add(output, 0, 5);

            Controls.Add(right);
            Controls.Add(left);
            Controls.Add(intro);
            ShowSelected();
        }

        static TextBox Mono(bool fill)
        {
            return new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5f),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        public Task EnsureLoadedAsync()
        {
            if (!loaded)
            {
                loaded = true;
                Reload(null);
            }
            return Task.FromResult(0);
        }

        void Reload(string selectId)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (AdbModule m in AdbModules.Installed()) list.Items.Add(new Entry(m));
            list.EndUpdate();
            if (list.Items.Count > 0)
            {
                int idx = 0;
                if (selectId != null)
                    for (int i = 0; i < list.Items.Count; i++)
                        if (((Entry)list.Items[i]).Module.Id == selectId) idx = i;
                list.SelectedIndex = idx;
            }
            else ShowSelected();
        }

        AdbModule Selected()
        {
            return list.SelectedItem is Entry ? ((Entry)list.SelectedItem).Module : null;
        }

        void ShowSelected()
        {
            AdbModule m = Selected();
            bool have = m != null;
            title.Visible = meta.Visible = scriptLabel.Visible = outputLabel.Visible = have;
            script.Visible = output.Visible = runAction.Enabled = runService.Enabled = remove.Enabled = have;
            if (!have)
            {
                title.Visible = true;
                title.Text = "";
                script.Visible = true;
                script.Text = "";
                output.Visible = true;
                output.Text = "";
                meta.Visible = true;
                meta.Text = "No modules yet. Add a module ZIP to see what it does and run it.";
                return;
            }
            title.Text = m.Name;
            meta.Text = (m.Version.Length > 0 ? "v" + m.Version + "  ·  " : "") + (m.Author.Length > 0 ? "by " + m.Author + "  ·  " : "") +
                        "id " + m.Id + (m.Description.Length > 0 ? "\n" + m.Description : "");
            runAction.Enabled = m.HasAction;
            runService.Visible = m.HasService;
            script.Text = Combined(m);
            output.Text = "";
        }

        static string Combined(AdbModule m)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (m.HasAction) parts.Add("# ===== action.sh (what \"Run\" does) =====\r\n" + m.ActionScript.Replace("\n", "\r\n"));
            if (m.HasService) parts.Add("# ===== service.sh (what \"Run boot script\" does) =====\r\n" + m.ServiceScript.Replace("\n", "\r\n"));
            return parts.Count > 0 ? string.Join("\r\n\r\n", parts.ToArray()) : "(this module has no script to run)";
        }

        void AddClicked()
        {
            using (var dlg = new OpenFileDialog { Title = "Choose a module ZIP", Filter = "Module ZIP (*.zip)|*.zip|All files (*.*)|*.*" })
            {
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                AdbModule m;
                try { m = AdbModules.LoadZip(dlg.FileName); }
                catch (Exception ex)
                {
                    MessageBox.Show(owner, "Couldn't read that module:\n\n" + ex.Message, "Add a module", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                owner.Log("Added ADB module " + m.Name + " [" + m.Id + "] from " + dlg.FileName);
                Reload(m.Id);
            }
        }

        void RemoveClicked()
        {
            AdbModule m = Selected();
            if (m == null) return;
            if (MessageBox.Show(owner, "Remove " + m.Name + " from Debloater?\n\nThis only deletes Debloater's copy on the PC. Anything the module " +
                                       "already changed on the phone stays as it is.", "Remove module", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            AdbModules.Remove(m);
            owner.Log("Removed ADB module " + m.Name);
            Reload(null);
        }

        async Task RunAsync(bool service)
        {
            AdbModule m = Selected();
            if (m == null) return;
            string scriptText = service ? m.ServiceScript : m.ActionScript;
            string which = service ? "boot script (service.sh)" : "action (action.sh)";
            string preview = scriptText.Length > 1500 ? scriptText.Substring(0, 1500) + "\n..." : scriptText;
            if (MessageBox.Show(owner,
                    "Run " + m.Name + "'s " + which + " on the phone now?\n\n" +
                    "It runs these commands with ADB-level power. Read them first:\n\n" + preview +
                    "\n\nOnly run it if you trust where this module came from.",
                    "Run module", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            owner.Working = true;
            owner.UseWaitCursor = true;
            owner.SetStatus("Running " + m.Name + "...");
            output.Text = "Running...";
            string s = owner.Serial;
            ModuleRun r;
            try { r = await Task.Run(() => AdbModules.Run(s, m, service)); }
            catch (Exception ex) { r = new ModuleRun { Error = ex.Message }; }
            owner.Working = false;
            owner.UseWaitCursor = false;
            owner.SetStatus("");

            var sb = new System.Text.StringBuilder();
            if (r.Error != null) sb.AppendLine("Debloater couldn't run it: " + r.Error);
            else sb.AppendLine(r.Ok ? "Finished (exit code 0)." : "Finished with exit code " + r.ExitCode + ".");
            if (r.Output.Length > 0) { sb.AppendLine(); sb.Append(r.Output.Replace("\n", "\r\n")); }
            output.Text = sb.ToString();
            var result = r.Error != null ? ActionResult.Fail(r.Error) : new ActionResult { Ok = r.Ok, Message = "exit " + r.ExitCode };
            History.Write(owner.Device, AppAction.Tweak, "", "Ran module " + m.Name + " (" + (service ? "service" : "action") + ")", result);
            owner.Log((result.Ok ? "OK     " : "FAILED ") + "Ran module " + m.Name + " — exit " + (r.Error != null ? "error" : r.ExitCode.ToString()));
        }

        class Entry
        {
            public readonly AdbModule Module;
            public Entry(AdbModule m) { Module = m; }
            public override string ToString() { return Module.Name; }
        }
    }
}
