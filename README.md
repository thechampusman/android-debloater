<div align="center">

<img src="docs/logo.png" width="104" alt="Debloater logo">

# Debloater

**Remove the bloatware your Android phone came with, from your Windows PC. No root needed.**

[![Latest release](https://img.shields.io/github/v/release/thechampusman/android-debloater?style=flat-square&color=2563eb&label=release)](https://github.com/thechampusman/android-debloater/releases/latest) [![Downloads](https://img.shields.io/github/downloads/thechampusman/android-debloater/total?style=flat-square&color=16a34a)](https://github.com/thechampusman/android-debloater/releases) [![License: MIT](https://img.shields.io/github/license/thechampusman/android-debloater?style=flat-square&color=6b7280)](LICENSE) ![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?style=flat-square&logo=windows&logoColor=white) ![Android 8 and newer](https://img.shields.io/badge/Android-8%2B-3DDC84?style=flat-square&logo=android&logoColor=white) ![No root needed](https://img.shields.io/badge/root-not%20needed-111827?style=flat-square)

<br>

[![Download Debloater.exe](https://img.shields.io/badge/%E2%AC%87%20Download%20Debloater.exe-2563eb?style=for-the-badge)](https://github.com/thechampusman/android-debloater/releases/latest)

One 330 KB file. Nothing to install. Works with any Android 8+ phone.

[Features](#features) · [Quick start](#quick-start) · [Screenshots](#screenshots) · [FAQ](#faq) · [Under the hood](#under-the-hood)

<br>

<img src="docs/demo.gif" alt="Demo: searching for HeyTap apps, ticking three of them, uninstalling them after a confirmation, then putting them back with Undo changes" width="920">

<sub>Search, tick, uninstall, and undo it all again.</sub>

</div>

<br>

## Highlights

<table>
<tr>
<td width="33%" valign="top">

### 🛡️ Know what's safe
Every app gets a safety rating from the [UAD-ng](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation) community list of about 5,400 packages. Apps that could break your phone need two confirmations.

</td>
<td width="33%" valign="top">

### ↩️ Undo anything
Removed system apps can be restored at any time. Apps you installed yourself are backed up to your PC first, so **Undo changes** can put them back.

</td>
<td width="33%" valign="top">

### 🩺 Health check
A minute after you remove apps, Debloater reads the phone's crash log. If a removed app is causing crashes, it offers to restore it.

</td>
</tr>
<tr>
<td valign="top">

### 📦 Smart install
Before an APK is installed, the phone checks it. You find out whether it will install, whether it will work, and who signed it.

</td>
<td valign="top">

### ⚙️ Tweaks
Change hidden settings: animation speed, screen size, refresh rate, ad-blocking DNS and default apps. Every change can be reset.

</td>
<td valign="top">

### 📶 USB or Wi-Fi
Connect with a cable or over Wi-Fi. Debloater sets up Google's ADB for you in one click.

</td>
</tr>
</table>

## Quick start

1. **[Download Debloater.exe](https://github.com/thechampusman/android-debloater/releases/latest)** and run it. If ADB isn't on your PC yet, click **Install ADB**.
2. **Turn on USB debugging** on the phone:
   - Open **Settings › About phone** and tap **Build number** 7 times. On realme it's under **About device › Version**.
   - Open **Developer options** and turn on **USB debugging**.
3. **Connect the phone** with a cable and tap **Allow** on the phone. Or click **Wi-Fi...** to connect without one.
4. **Tick apps and press Uninstall, Disable or Restrict background.** Check the **Safety** column first. Your ticks stay when you change the search.

> [!TIP]
> Windows may say **"Windows protected your PC"** the first time you run it, because the exe isn't code-signed. Click **More info › Run anyway**. The release page lists the file's SHA-256 checksum so you can check it, or you can [build it yourself](#build-from-source).

> [!WARNING]
> **Use at your own risk.** Removing the wrong system app can break calls, Wi-Fi or the home screen, or stop the phone from starting. Debloater rates every app and can undo its changes, but it comes with no warranty (see [LICENSE](LICENSE)). Back up anything important first.

## Screenshots

<table>
<tr>
<th colspan="2">The main window</th>
</tr>
<tr>
<td colspan="2"><img src="docs/screenshots/main.png" alt="Debloater's main window: the phone's apps with icons, status and safety ratings, two apps ticked for removal, and the details panel for Facebook"></td>
</tr>
<tr>
<th>Checking APKs before installing</th>
<th>Tweaks</th>
</tr>
<tr>
<td><img src="docs/screenshots/install-check.png" alt="The install check window: one app ready, two that install with notes, and one that won't install, with the reasons for the selected app"></td>
<td><img src="docs/screenshots/tweaks.png" alt="The Tweaks window: animation speed, screen size, refresh rate, Private DNS and default apps"></td>
</tr>
</table>

<sub>The demo and screenshots were made with a demo phone.</sub>

## Features

### Find what to remove
- **Every app with its real icon and name**, plus its package name, type (system or user), status and safety rating.
- **Details panel** for the selected app:
  - description, version, install and update dates, last used, and app, data and cache sizes;
  - **Open app**, **App info**, **Force stop**, **Clear data** and **Play Store** buttons.
- **Filters:** All, User apps, System apps, Safe to remove, **Not used in 30 days**, Background restricted, Disabled and Removed.
- **Safety ratings** from the UAD-ng community list, refreshed every 3 days, plus Debloater's own notes. When the two disagree, the more cautious rating is shown.

### Remove safely
- **Uninstall, Disable or Restrict background** for every ticked app at once. **Restore** puts an app back to normal, whatever was done to it.
- **Undo changes** lists every app changed with Debloater on this phone and puts back the ones you tick.
- **APK backup:** apps you installed yourself are saved to the PC before they're uninstalled. Play Store apps are skipped, which is much faster over Wi-Fi; for those, Undo opens their Play Store page instead.
- **Health check** a minute after changes. Run it again any time from **More › Check phone health**.
- **Protected apps:** apps the phone won't let you uninstall are marked, and **Uninstall** disables them instead.
- **Save list / Load list** to repeat the same cleanup after a factory reset.

### Install apps
- Pick or drag in `.apk`, `.apks`, `.xapk` or `.apkm` files, or whole folders. Split APKs are installed together.
- **Smart install** checks each app on the phone first:
  - **Will it install?** If not, it says why. For example, the app is built to be part of another phone's system, a newer version is already installed, or it needs a newer Android.
  - **Will it work?** It names permissions only built-in apps get, like call recording.
  - **Who signed it?** It warns about public test keys, which usually mean a modified copy.
- Apps made for very old Android versions are installed with Android 14's official override.
- After installing a dialer, SMS app, browser or launcher, Debloater offers to make it the default.

### Tweak the phone
- **Animation speed**, **screen size** and **refresh rate**.
- **Private DNS ad blocking** with AdGuard, Cloudflare, Quad9 or your own server. If the phone can't reach websites afterwards, Debloater offers to switch back.
- **Default apps:** phone, SMS, browser and home screen.
- **Battery exemptions** for apps whose notifications arrive late.
- **Child process limit** for Termux and similar apps.
- **Reset** for each tweak, and **Undo all tweaks** to put everything back.

### Connect
- **One-click ADB setup:** downloads Google's official platform-tools and adds them to your PATH. An ADB that's already running, such as the one that comes with scrcpy, is used automatically.
- **USB or Wi-Fi:** pair with a code (Android 11+), or switch a USB-connected phone to Wi-Fi in one click.
- **Icon cache:** after the first load, only new or updated apps are read again, so reloading is quick.
- Shortcuts: **Ctrl+F** search · **F5** reload · **Shift+F5** reload and refresh names and icons.

## realme, OPPO and OnePlus

> [!NOTE]
> On ColorOS-based phones, turn on **Developer options › Disable permission monitoring** to use **Restrict background** and these tweaks: animation speed, screen size, refresh rate, Private DNS and the child process limit. The Tweaks window tells you if it's off. You can turn it off again when you're done.

- Some apps are protected from uninstalling, such as App Market, Game Center and Secure Payment. Debloater knows these and remembers any other app your phone refuses. It disables them instead.
- realme lists about 40 of its own services (Phone, System UI...) as battery exemptions. Debloater shows them as built in and won't remove them.
- Some system apps refuse **Disable** ("Shell cannot change component state"). Use **Uninstall** for those.
- To install APKs, **Install via USB** must be on in Developer options.

## FAQ

<details>
<summary><b>Do I need to root my phone?</b></summary>
<br>
No. Debloater uses ADB, Android's official debugging connection. You only need to turn on USB debugging.
</details>

<details>
<summary><b>Can I get a removed app back?</b></summary>
<br>

Yes:
- **System apps** are only removed for your user account and stay on the phone. **Restore** or **Undo changes** brings them back instantly.
- **Apps you installed** are backed up to your PC before they're removed, except Play Store apps. Undo reinstalls the backup, or opens the Play Store page.
- A factory reset brings back every system app.
</details>

<details>
<summary><b>Will it break my phone?</b></summary>
<br>

Not if you follow the safety ratings. Apps rated **Safe to remove** are safe for almost everyone. **Advanced** and **Expert only** apps may remove features. **Keep (unsafe)** apps can break calls, Wi-Fi or the home screen, so Debloater asks twice. After every change, the health check watches for crashes.
</details>

<details>
<summary><b>Does it work with Samsung, Xiaomi, Pixel and other phones?</b></summary>
<br>

Yes, with any Android 8 or newer phone that has USB debugging. It was built and tested on a realme GT Neo 3T, so it has extra handling for realme, OPPO and OnePlus. Some brands add extra switches in Developer options. For example, Xiaomi has **USB debugging (Security settings)**.
</details>

<details>
<summary><b>Does it send my data anywhere?</b></summary>
<br>

No. Debloater only downloads two things: the UAD-ng safety list from GitHub, and Google's ADB if you click Install ADB. Everything else stays on your PC and your phone.
</details>

<details>
<summary><b>Why does Windows warn me about the exe?</b></summary>
<br>

It isn't code-signed. Signing certificates cost money every year. Click **More info › Run anyway**, check the SHA-256 on the release page, or [build it yourself](#build-from-source) from this code.
</details>

## Under the hood

<details>
<summary><b>What the buttons run on the phone</b></summary>
<br>

| Button | Command | Undo |
|---|---|---|
| Uninstall (system app) | `pm uninstall -k --user 0 <pkg>` | Restore: `cmd package install-existing` |
| Uninstall (user app) | APK backup (skipped for Play Store apps), then `pm uninstall --user 0 <pkg>` | Undo reinstalls the backup, or opens the Play Store page |
| Uninstall (protected app) | `pm disable-user --user 0 <pkg>` | Restore: `pm enable` |
| Disable | `pm disable-user --user 0 <pkg>` | Restore: `pm enable` |
| Restrict background | `cmd appops set <pkg> RUN_ANY_IN_BACKGROUND ignore` | Restore: `... allow` |
| Clear data | `pm clear --user 0 <pkg>` | none |
| Install APKs | `adb push` to `/data/local/tmp/debloater-install`, check with the helper, then `pm install -r [--bypass-low-target-sdk-block]` | Uninstall |
| Tweaks: animations, Private DNS, refresh rate, child processes | `settings put global/system <key> <value>` | Reset: the old value, or `settings delete` |
| Tweaks: screen size | `wm density <dpi>` | Reset: `wm density reset` |
| Tweaks: default apps | `cmd role add-role-holder <role> <pkg>` | Reset: the previous app |
| Tweaks: battery exemptions | `cmd deviceidle whitelist +<pkg>` | Reset: `-<pkg>` |
| Grant ADB-only permission | `pm grant <pkg> <permission>` | Undo all tweaks: `pm revoke` |

</details>

<details>
<summary><b>How names, icons, usage and sizes are read</b></summary>
<br>

ADB alone can't provide app names or icons. The exe contains a small helper (`helper/AppLister.java`, about 9 KB), which also checks APK files before they're installed. Debloater copies it to `/data/local/tmp` and runs it with `app_process`, the same method scrcpy uses. Nothing is installed on the phone, and the helper is deleted afterwards.

The helper reads app details from Android's package manager, last-used times from its usage-stats service, and sizes from its storage-stats service. If some of that isn't available on a phone, the app shows "Unknown" and carries on.
</details>

<details>
<summary><b>Where things are stored</b></summary>
<br>

Everything is in `%LOCALAPPDATA%\Debloater\`:

| Path | What it is |
|---|---|
| `platform-tools\` | ADB, if Debloater installed it |
| `history.log` | Every change, used by Undo and the health check |
| `tweaks.tsv` | What each tweaked setting was before Debloater changed it |
| `app.log` | The log box, plus the phone's raw replies, for troubleshooting |
| `apk-backups\<package>\<date>\` | Backed-up APKs |
| `cache\` | Icon cache per phone |
| `uad_lists.json` | Safety list |
| `settings.ini` | Your options |

</details>

<details>
<summary><b>Troubleshooting</b></summary>
<br>

- **Phone not detected:** try another cable, since some only charge. Use a USB port directly on the PC, and set the phone's USB mode to "File transfer".
- **Stuck on "Check your phone":** unlock the phone and look for the Allow popup. If it doesn't appear, open Developer options, tap **Revoke USB debugging authorisations**, then reconnect.
- **Names or icons missing:** the log at the bottom says why the helper failed. The app still works with package names only.
- **Something else:** [open an issue](https://github.com/thechampusman/android-debloater/issues). Include your phone model, its Android version, and the relevant lines from `%LOCALAPPDATA%\Debloater\app.log`.
</details>

## Build from source

No Visual Studio or .NET SDK is needed.

- `build.bat` compiles `dist\Debloater.exe` with the C# compiler that ships with Windows (.NET Framework 4.x).
- `build-helper.ps1` rebuilds `helper\applister.jar`. You only need it if you change the Java helper. It needs a JDK, and downloads `android.jar` and Google's D8 tool into `.buildtools\`.

## Credits

- Safety ratings: the [Universal Android Debloater Next Generation](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation) community list (GPL-3.0). It's downloaded when the app runs and isn't included in this repository.
- Reading app names and icons with `app_process`: the technique [scrcpy](https://github.com/Genymobile/scrcpy) uses.
- ADB: Google's [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools), downloaded from Google when you click Install ADB.

## License

[MIT](LICENSE) © 2026 thechampusman
