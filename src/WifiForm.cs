using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Wireless ADB: pair with a code (Android 11+), connect, or switch a USB phone to Wi-Fi.</summary>
    class WifiForm : Form
    {
        static readonly Regex AddressRx = new Regex(@"^[A-Za-z0-9\.\-\[\]:%]+:\d{1,5}$");
        static readonly Regex CodeRx = new Regex(@"^\d{6}$");

        readonly string usbSerial;
        readonly TextBox pairAddress, pairCode, connectAddress;
        readonly Button pairButton, connectButton, usbButton, disconnectButton;
        readonly Label status;
        bool working;

        static int S(int px)
        {
            return Theme.S(px);
        }

        public WifiForm(string usbSerial)
        {
            this.usbSerial = usbSerial;
            AutoScaleMode = AutoScaleMode.None;
            Theme.ApplyIcon(this);
            Text = "Connect over Wi-Fi";
            Font = new Font("Segoe UI", 9.75f);
            BackColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            int width = S(600);
            var root = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(S(18), S(14), S(18), S(12))
            };

            root.Controls.Add(Title("Wireless debugging (Android 11 and newer)"));
            root.Controls.Add(Para(
                "1.  Connect the phone and this PC to the same Wi-Fi network.\n" +
                "2.  On the phone open Developer options › Wireless debugging and turn it on.\n" +
                "3.  Tap \"Pair device with pairing code\" and type what it shows here:", width));

            pairAddress = Box(S(220), "IP address & port, e.g. 192.168.1.20:41235");
            pairCode = Box(S(110), "6-digit code");
            pairButton = Theme.MakeButton("Pair", Theme.Accent, Color.White, false);
            pairButton.Click += async delegate { await PairAsync(); };
            root.Controls.Add(Row(pairAddress, pairCode, pairButton));

            root.Controls.Add(Para("4.  Then type the IP address & port shown on the main Wireless debugging screen (it's a different port):", width));
            connectAddress = Box(S(220), "IP address & port, e.g. 192.168.1.20:37099");
            connectAddress.Text = AppSettings.Get("LastWifiAddress", "");
            connectButton = Theme.MakeButton("Connect", Theme.Accent, Color.White, false);
            connectButton.Click += async delegate { await ConnectAsync(connectAddress.Text.Trim(), true); };
            root.Controls.Add(Row(connectAddress, connectButton));
            root.Controls.Add(Para("Already paired before? Just fill in step 4 and press Connect.", width, true));

            root.Controls.Add(Separator(width));
            root.Controls.Add(Title("Phone plugged in with USB right now?"));
            root.Controls.Add(Para(
                "Switch it to Wi-Fi in one click (works on any Android version). After that you can unplug the cable. " +
                "It switches back when the phone restarts.", width));
            usbButton = Theme.MakeButton("Switch the USB phone to Wi-Fi", Theme.Good, Color.White, false);
            usbButton.Enabled = usbSerial != null;
            usbButton.Click += async delegate { await SwitchUsbAsync(); };
            root.Controls.Add(Row(usbButton));
            if (usbSerial == null) root.Controls.Add(Para("(No phone connected by USB.)", width, true));

            root.Controls.Add(Separator(width));
            status = new Label { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(width, 0), Margin = new Padding(0, S(2), 0, S(8)), ForeColor = Theme.Muted };
            root.Controls.Add(status);

            disconnectButton = Theme.MakeButton("Disconnect Wi-Fi phones", Color.White, Theme.Ink, true);
            disconnectButton.Click += async delegate { await DisconnectAsync(); };
            var close = Theme.MakeButton("Close", Color.White, Theme.Ink, true);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            root.Controls.Add(Row(disconnectButton, close));

            Controls.Add(root);
        }

        // ------------------------------------------------------------------ layout helpers

        static Label Title(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                UseMnemonic = false,
                Font = new Font("Segoe UI Semibold", 11.5f),
                ForeColor = Theme.Ink,
                Margin = new Padding(0, S(4), 0, S(6))
            };
        }

        static Label Para(string text, int width, bool muted = false)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(width, 0),
                ForeColor = muted ? Theme.Muted : Color.FromArgb(55, 65, 81),
                Margin = new Padding(0, 0, 0, S(6))
            };
        }

        static TextBox Box(int width, string cue)
        {
            var b = new TextBox { Width = width, Font = new Font("Segoe UI", 10.5f), Margin = new Padding(0, S(4), S(8), S(4)) };
            b.HandleCreated += delegate { NativeMethods.SendMessage(b.Handle, NativeMethods.EM_SETCUEBANNER, (IntPtr)1, cue); };
            return b;
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, S(6)) };
            row.Controls.AddRange(controls);
            return row;
        }

        static Control Separator(int width)
        {
            return new Panel { Height = 1, Width = width, BackColor = Theme.Border, Margin = new Padding(0, S(10), 0, S(8)) };
        }

        void SetStatus(string text, Color color)
        {
            status.Text = text;
            status.ForeColor = color;
        }

        void SetWorking(bool w)
        {
            working = w;
            pairButton.Enabled = !w;
            connectButton.Enabled = !w;
            usbButton.Enabled = !w && usbSerial != null;
            disconnectButton.Enabled = !w;
            UseWaitCursor = w;
        }

        // ------------------------------------------------------------------ actions

        async Task PairAsync()
        {
            if (working) return;
            string addr = pairAddress.Text.Trim().Replace(" ", "");
            string code = pairCode.Text.Trim().Replace(" ", "");
            if (!AddressRx.IsMatch(addr)) { SetStatus("Type the pairing IP address and port, like 192.168.1.20:41235.", Theme.Danger); return; }
            if (!CodeRx.IsMatch(code)) { SetStatus("The pairing code is 6 digits.", Theme.Danger); return; }

            SetWorking(true);
            SetStatus("Pairing...", Theme.Muted);
            AdbResult r = await Task.Run(() => Adb.Run("pair " + addr + " " + code, 30000));
            SetWorking(false);
            if (r.Combined.Contains("Successfully paired"))
            {
                SetStatus("Paired. Now type the address from the main Wireless debugging screen in step 4 and press Connect.", Theme.Good);
                int colon = addr.LastIndexOf(':');
                if (colon > 0 && connectAddress.Text.Trim().Length == 0) connectAddress.Text = addr.Substring(0, colon + 1);
                connectAddress.Focus();
                connectAddress.SelectionStart = connectAddress.Text.Length;
            }
            else
            {
                SetStatus("Pairing failed: " + FirstLine(r.Combined) + "\nCheck the code hasn't expired (it changes each time the popup opens).", Theme.Danger);
            }
        }

        async Task<bool> ConnectAsync(string addr, bool showErrors)
        {
            if (working) return false;
            addr = addr.Replace(" ", "");
            if (!AddressRx.IsMatch(addr))
            {
                if (showErrors) SetStatus("Type the IP address and port, like 192.168.1.20:37099.", Theme.Danger);
                return false;
            }
            SetWorking(true);
            SetStatus("Connecting to " + addr + "...", Theme.Muted);
            AdbResult r = await Task.Run(() => Adb.Run("connect " + addr, 30000));
            SetWorking(false);
            string text = r.Combined.ToLowerInvariant();
            bool ok = text.Contains("connected to") && !text.Contains("failed") && !text.Contains("cannot") && !text.Contains("unable");
            if (ok)
            {
                AppSettings.Set("LastWifiAddress", addr);
                SetStatus("Connected over Wi-Fi to " + addr + ". The phone will show up in the main window; you can close this.", Theme.Good);
            }
            else if (showErrors)
            {
                SetStatus("Couldn't connect: " + FirstLine(r.Combined) +
                          "\nMake sure Wireless debugging is still on and you used the port from its main screen.", Theme.Danger);
            }
            return ok;
        }

        async Task SwitchUsbAsync()
        {
            if (working || usbSerial == null) return;
            SetWorking(true);
            SetStatus("Finding the phone's Wi-Fi address...", Theme.Muted);
            string serial = usbSerial;
            AdbResult ipr = await Task.Run(() => Adb.Shell(serial, "ip -f inet addr show wlan0", 15000));
            Match m = Regex.Match(ipr.Output, @"inet (\d+\.\d+\.\d+\.\d+)");
            if (!m.Success)
            {
                SetWorking(false);
                SetStatus("The phone doesn't seem to be on Wi-Fi. Connect it to the same Wi-Fi as this PC and try again.", Theme.Danger);
                return;
            }
            string ip = m.Groups[1].Value;
            SetStatus("Switching the phone to Wi-Fi mode (" + ip + ")...", Theme.Muted);
            await Task.Run(() => Adb.Run("-s " + Adb.Q(serial) + " tcpip 5555", 20000));
            await Task.Delay(2500);
            SetWorking(false);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (await ConnectAsync(ip + ":5555", attempt == 2))
                {
                    SetStatus("Done. Connected over Wi-Fi to " + ip + ":5555. You can unplug the cable now.", Theme.Good);
                    connectAddress.Text = ip + ":5555";
                    return;
                }
                await Task.Delay(1500);
            }
        }

        async Task DisconnectAsync()
        {
            if (working) return;
            SetWorking(true);
            AdbResult r = await Task.Run(() => Adb.Run("disconnect", 15000));
            SetWorking(false);
            SetStatus("Disconnected Wi-Fi phones. " + FirstLine(r.Combined), Theme.Muted);
        }

        static string FirstLine(string s)
        {
            foreach (string l in (s ?? "").Split('\n'))
            {
                string t = l.Trim();
                if (t.Length > 0) return t;
            }
            return "(no output)";
        }
    }
}
