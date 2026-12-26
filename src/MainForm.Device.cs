using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Debloater
{
    /// <summary>Main window: ADB setup, device detection, reading the app list.</summary>
    public partial class MainForm
    {
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FitLastColumn();
            Task uad = LoadUadAsync();
            await InitAdbAsync();
            await uad;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            deviceTimer.Stop();
            base.OnFormClosing(e);
        }

        // =====================================================================================
        // ADB
        // =====================================================================================

        async Task InitAdbAsync()
        {
            Adb.AdbPath = Adb.FindAdb();
            if (Adb.AdbPath == null)
            {
                deviceLabel.Text = "ADB is not installed";
                installAdbButton.Visible = true;
                wifiButton.Enabled = false;
                SetStatus("ADB not found");
                Log("adb.exe was not found on this PC.");
                ShowEmpty("ADB is not installed yet",
                    "ADB (Android Debug Bridge) is Google's free, official tool that lets this app talk to your phone.\n\n" +
                    "Click the button to download it from Google and set it up automatically (about 8 MB). " +
                    "It's also added to your PATH so you can use adb in a terminal.",
                    "Install ADB  (one click)", InstallAdbClicked);
                return;
            }
            await StartAdbAsync();
        }

        async void InstallAdbClicked()
        {
            if (installing) return;
            installing = true;
            installAdbButton.Enabled = false;
            emptyButton.Enabled = false;
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Maximum = 100;
            progressBar.Value = 0;
            progressBar.Visible = true;

            string path = null;
            string error = null;
            try
            {
                path = await AdbInstaller.InstallAsync(
                    p => progressBar.Value = Math.Max(0, Math.Min(100, p)),
                    s => { SetStatus(s); Log(s); });
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            installing = false;
            installAdbButton.Enabled = true;
            emptyButton.Enabled = true;
            progressBar.Visible = false;

            if (path == null)
            {
                SetStatus("ADB install failed");
                Log("ADB install failed: " + error);
                MessageBox.Show(this, "Couldn't install ADB:\n\n" + error + "\n\nCheck your internet connection and try again.",
                    "Debloater", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Adb.AdbPath = path;
            SetStatus("ADB installed");
            Log("ADB installed to " + path);
            await StartAdbAsync();
        }

        async Task StartAdbAsync()
        {
            installAdbButton.Visible = false;
            wifiButton.Enabled = true;
            Log("Using ADB: " + Adb.AdbPath);
            deviceLabel.Text = "Starting ADB...";
            SetStatus("Starting ADB...");
            try { await Task.Run(() => Adb.StartServer()); }
            catch (Exception ex) { Log("Could not start ADB: " + ex.Message); }
            SetStatus("Waiting for phone");
            ShowNoDevice("none");
            lastNoDeviceState = "none";
            deviceTimer.Start();
            await PollDevicesAsync();
        }

        // =====================================================================================
        // Devices
        // =====================================================================================

        async Task PollDevicesAsync()
        {
            if (polling || installing || Adb.AdbPath == null) return;
            polling = true;
            List<AdbDevice> devices;
            try
            {
                devices = await Task.Run(() => Adb.Devices());
            }
            catch (Exception ex)
            {
                Log("ADB error: " + ex.Message);
                return;
            }
            finally
            {
                polling = false;
            }

            List<AdbDevice> ready = devices.Where(d => d.State == "device").ToList();
            UpdateDeviceBox(ready);
            if (ready.Count > 0)
            {
                bool stillThere = serial != null && ready.Any(d => d.Serial == serial);
                if (!stillThere && !busy) await ConnectAsync(ready[0]);
                return;
            }

            if (serial != null) OnDisconnected();

            string state;
            if (devices.Count == 0) state = "none";
            else if (devices.Any(d => d.State == "unauthorized")) state = "unauthorized";
            else if (devices.Any(d => d.State == "offline")) state = "offline";
            else state = "other:" + devices[0].State;

            if (state != lastNoDeviceState)
            {
                lastNoDeviceState = state;
                ShowNoDevice(state);
                if (state == "unauthorized") Log("Phone found. Waiting for USB debugging permission on the phone...");
                SetStatus(state == "none" ? "Waiting for phone" : deviceLabel.Text);
            }
        }

        void UpdateDeviceBox(List<AdbDevice> ready)
        {
            bool changed = ready.Count != readyDevices.Count ||
                           ready.Where((d, i) => d.Serial != readyDevices[i].Serial).Any();
            readyDevices = ready;
            deviceBox.Visible = ready.Count > 1;
            if (!changed && deviceBox.Items.Count == ready.Count) return;

            suppressDeviceBox = true;
            deviceBox.Items.Clear();
            foreach (AdbDevice d in ready) deviceBox.Items.Add(new DeviceItem { Device = d });
            for (int i = 0; i < ready.Count; i++)
            {
                if (ready[i].Serial == serial) deviceBox.SelectedIndex = i;
            }
            suppressDeviceBox = false;
        }

        async void DeviceBoxChanged()
        {
            if (suppressDeviceBox) return;
            var item = deviceBox.SelectedItem as DeviceItem;
            if (item == null || item.Device.Serial == serial) return;
            if (busy || loading)
            {
                suppressDeviceBox = true;
                for (int i = 0; i < deviceBox.Items.Count; i++)
                {
                    if (((DeviceItem)deviceBox.Items[i]).Device.Serial == serial) deviceBox.SelectedIndex = i;
                }
                suppressDeviceBox = false;
                return;
            }
            await ConnectAsync(item.Device);
        }

        async Task ConnectAsync(AdbDevice device)
        {
            serial = device.Serial;
            lastNoDeviceState = null;
            deviceInfo = null;
            usageKnown = false;
            deviceLabel.Text = "●  Connected: " + (device.Model ?? device.Serial);
            Log("Phone connected: " + (device.Model ?? "") + " [" + device.Serial + "]");

            DeviceInfo info = null;
            try { info = await Task.Run(() => Phone.GetInfo(device.Serial)); }
            catch (Exception) { }
            if (serial != device.Serial) return;
            deviceInfo = info ?? new DeviceInfo
            {
                Serial = device.Serial, DeviceId = device.Serial, Name = device.Model ?? device.Serial, Android = "", Locale = ""
            };
            deviceLabel.Text = "●  Connected: " + deviceInfo.Name +
                               (deviceInfo.Android.Length > 0 ? "   ·   Android " + deviceInfo.Android : "") +
                               (device.Serial.Contains(":") || device.Serial.Contains("._adb") ? "   ·   Wi-Fi" : "   ·   USB");
            UpdateDeviceBox(readyDevices);
            await LoadAppsAsync(false);
        }

        void OnDisconnected()
        {
            Log("Phone disconnected.");
            serial = null;
            deviceInfo = null;
            loadGen++;
            loading = false;
            progressBar.Visible = false;
            ResetApps();
            UpdateCounts();
        }

        void OpenWifiDialog()
        {
            if (Adb.AdbPath == null)
            {
                MessageBox.Show(this, "Install ADB first.", "Wi-Fi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string usb = serial != null && !serial.Contains(":") && !serial.Contains("._adb") ? serial : null;
            using (var f = new WifiForm(usb)) f.ShowDialog(this);
            Task ignored = PollDevicesAsync();
        }

        // =====================================================================================
        // Loading apps
        // =====================================================================================

        async void ReloadClicked(bool refreshCache)
        {
            if (serial == null || busy || loading) return;
            if (refreshCache) Log("Refreshing cached app names and icons...");
            await LoadAppsAsync(refreshCache);
        }

        async Task LoadAppsAsync(bool ignoreCache)
        {
            if (serial == null || deviceInfo == null) return;
            string s = serial;
            DeviceInfo info = deviceInfo;
            int gen = ++loadGen;
            loading = true;
            ResetApps();
            ShowList();
            details.ShowNone(false);
            UpdateCounts();
            SetStatus("Reading apps from your phone...");
            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.Visible = true;

            var cache = new IconCache(info.DeviceId, iconRequest, info.Locale);
            if (!ignoreCache) await Task.Run(() => cache.Load());
            Log(cache.Count > 0
                ? "Reading the app list (using cached names and icons for apps that haven't changed)..."
                : "Reading the app list from the phone...");

            int total = 0;
            int loaded = 0;
            int px = iconPx;
            int slot = iconSlot;
            int request = iconRequest;

            var progress = new Progress<LoadedItem>(item =>
            {
                if (gen != loadGen) return;
                if (item.Entry == null)
                {
                    total = item.Total;
                    progressBar.Style = ProgressBarStyle.Continuous;
                    progressBar.Maximum = Math.Max(1, total);
                    progressBar.Value = 0;
                    return;
                }
                AddLoadedApp(item.Entry, item.Icon, item.Big);
                loaded++;
                if (total > 0) progressBar.Value = Math.Min(loaded, total);
                if (loaded % 8 == 0 || loaded == total)
                {
                    SetStatus("Reading apps from your phone...  " + loaded + (total > 0 ? " / " + total : ""));
                    UpdateCounts();
                }
            });
            IProgress<LoadedItem> report = progress;

            ListResult result = null;
            try
            {
                result = await Task.Run(() => Phone.ListApps(s, request, cache,
                    (entry, big) =>
                    {
                        Bitmap prepared = big != null ? MakeSlotIcon(big, px, slot) : null;
                        report.Report(new LoadedItem { Entry = entry, Icon = prepared, Big = big });
                    },
                    n => report.Report(new LoadedItem { Total = n })));
            }
            catch (Exception ex)
            {
                result = new ListResult { Error = ex.Message };
            }

            if (gen != loadGen) return;
            bool helperOk = result != null && result.Ok && apps.Count > 0;
            usageKnown = helperOk && result.UsageKnown;

            if (!helperOk)
            {
                Log("Couldn't read app names/icons (" + (result != null && result.Error != null ? result.Error : "unknown error") +
                    "). Showing package names only.");
                List<AppEntry> basic = null;
                try { basic = await Task.Run(() => Phone.ListPackagesBasic(s)); }
                catch (Exception ex) { Log("Reading packages failed: " + ex.Message); }
                if (gen != loadGen) return;
                if (basic != null)
                {
                    foreach (AppEntry e in basic) AddLoadedApp(e, null, null);
                }
            }
            else if (result.Error != null)
            {
                Log(result.Error);
            }

            loading = false;
            progressBar.Visible = false;
            ApplyFilter();

            int user = apps.Count(a => !a.IsSystem && a.Installed);
            int system = apps.Count(a => a.IsSystem && a.Installed);
            int disabled = apps.Count(a => a.Installed && !a.Enabled);
            int removed = apps.Count(a => !a.Installed);
            int safe = apps.Count(a => a.Installed && a.Safety == Safety.Recommended);
            string summary = apps.Count + " apps: " + user + " user, " + system + " system, " + disabled + " disabled, " +
                             removed + " removed  ·  " + safe + " rated safe to remove";
            SetStatus(summary);
            Log("Loaded " + summary + ".");
            if (helperOk && !usageKnown) Log("This phone didn't share app usage data, so \"Last used\" is unknown.");

            if (helperOk) SaveCache(cache);
            await LoadExtrasAsync(s, gen, helperOk);
        }

        void SaveCache(IconCache cache)
        {
            List<KeyValuePair<string, CacheItem>> snapshot = apps
                .Where(a => a.IconB64 != null && !string.IsNullOrEmpty(a.Label))
                .Select(a => new KeyValuePair<string, CacheItem>(a.Package,
                    new CacheItem { LastUpdate = a.LastUpdate, Label = a.Label, IconB64 = a.IconB64 }))
                .ToList();
            Task.Run(() => cache.Save(snapshot));
        }

        /// <summary>Background restrictions and app sizes - slower, so they fill in after the list is shown.</summary>
        async Task LoadExtrasAsync(string s, int gen, bool helperAvailable)
        {
            HashSet<string> restricted = null;
            try { restricted = await Task.Run(() => Phone.BackgroundRestricted(s)); }
            catch (Exception) { }
            if (gen != loadGen) return;
            if (restricted != null)
            {
                foreach (AppEntry a in apps)
                {
                    bool r = restricted.Contains(a.Package);
                    if (r != a.BgRestricted)
                    {
                        a.BgRestricted = r;
                        StyleItem(a);
                    }
                }
            }

            await RefreshDefaultAppsAsync(s, gen);
            if (gen != loadGen) return;

            // Android forgets per-app internet blocks when it restarts: block those apps again.
            string devId = deviceInfo != null ? deviceInfo.DeviceId : null;
            if (devId != null && TweakStore.All(devId).Any(x => x.Id.StartsWith(AppControls.NetPrefix)))
            {
                string netError = null;
                int reblocked = 0;
                int devSdk = deviceInfo.Sdk;
                try { reblocked = await Task.Run(() => AppControls.ReapplyNetworkBlocks(s, devId, devSdk, out netError)); }
                catch (Exception ex) { netError = ex.Message; }
                if (gen != loadGen) return;
                if (reblocked > 0) Log("The phone forgot " + reblocked + " internet block(s) when it restarted. Blocked again.");
                if (netError != null) Log("Couldn't check internet blocks: " + netError);
            }

            // Shizuku stops whenever the phone restarts: start it again.
            if (AppSettings.GetBool("ShizukuAutoStart", true))
            {
                string shizukuNote = null;
                try
                {
                    shizukuNote = await Task.Run(() =>
                    {
                        if (PowerInstall.InstalledVersion(s, Shizuku.Package) == null || Shizuku.IsRunning(s)) return null;
                        ActionResult started = Shizuku.Start(s);
                        return started.Ok ? "Started Shizuku (it stops whenever the phone restarts)." : "Couldn't start Shizuku: " + started.Message;
                    });
                }
                catch (Exception ex) { shizukuNote = "Couldn't check Shizuku: " + ex.Message; }
                if (gen != loadGen) return;
                if (shizukuNote != null) Log(shizukuNote);
            }

            // Which store installed each user app: Play Store apps don't need an APK backup.
            Dictionary<string, string> installers = null;
            try { installers = await Task.Run(() => Phone.Installers(s)); }
            catch (Exception) { }
            if (gen != loadGen) return;
            if (installers != null)
            {
                foreach (AppEntry a in apps)
                {
                    string inst;
                    a.Installer = installers.TryGetValue(a.Package, out inst) ? inst : null;
                }
            }

            var sizes = new Dictionary<string, long[]>();
            string sizeError = null;
            if (helperAvailable)
            {
                try
                {
                    await Task.Run(() =>
                    {
                        string err;
                        Phone.ReadSizes(s, (pkg, app, data, cache) =>
                        {
                            lock (sizes) sizes[pkg] = new[] { app, data, cache };
                        }, out err);
                        sizeError = err;
                    });
                }
                catch (Exception ex)
                {
                    sizeError = ex.Message;
                }
            }
            if (sizes.Count == 0)
            {
                try
                {
                    Dictionary<string, long[]> ds = await Task.Run(() => Phone.DiskStats(s));
                    foreach (KeyValuePair<string, long[]> kv in ds) sizes[kv.Key] = kv.Value;
                }
                catch (Exception) { }
            }
            Task cleanup = Task.Run(() => Phone.Cleanup(s));

            if (gen != loadGen) return;
            foreach (AppEntry a in apps)
            {
                long[] v;
                if (!sizes.TryGetValue(a.Package, out v)) continue;
                a.AppBytes = v[0];
                a.DataBytes = v[1];
                a.CacheBytes = v[2];
            }
            if (sizes.Count == 0) Log("App sizes aren't available from this phone" + (sizeError != null ? " (" + sizeError + ")" : "") + ".");
            UpdateDetails();
            await cleanup;
        }

        // =====================================================================================
        // UAD-ng safety list
        // =====================================================================================

        async Task LoadUadAsync()
        {
            bool had = false;
            try { had = await Task.Run(() => UadList.LoadCache()); }
            catch (Exception) { }
            if (had) ReapplySafety();
            if (!had || !UadList.CacheIsFresh(TimeSpan.FromDays(3))) await UpdateUadAsync(false);
            else Log("Safety ratings: UAD-ng community list (" + UadList.Count + " packages) + built-in notes.");
        }

        async Task UpdateUadAsync(bool userAsked)
        {
            try
            {
                if (userAsked) SetStatus("Downloading the latest safety list...");
                bool ok = await UadList.UpdateAsync();
                if (ok)
                {
                    Log("Downloaded the latest UAD-ng safety list (" + UadList.Count + " packages).");
                    ReapplySafety();
                    if (userAsked) SetStatus("Safety list updated: " + UadList.Count + " packages");
                }
            }
            catch (Exception ex)
            {
                Log("Couldn't download the UAD-ng safety list (" + ex.Message + "). " +
                    (UadList.Count > 0 ? "Using the saved copy." : "Using built-in notes only."));
                if (userAsked)
                    MessageBox.Show(this, "Couldn't download the safety list:\n" + ex.Message, "Debloater",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ReapplySafety()
        {
            if (apps.Count == 0) return;
            foreach (AppEntry a in apps)
            {
                PackageHints.Apply(a);
                StyleItem(a);
            }
            if (!loading) ApplyFilter();
        }
    }
}
