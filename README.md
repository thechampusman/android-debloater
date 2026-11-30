# Debloater

A Windows app for removing, disabling or restricting preinstalled Android apps over ADB. No root needed.
It was made for a realme GT Neo 3T (realme UI), but it works with any Android 8+ phone.

**[⬇ Download the latest Debloater.exe](https://github.com/thechampusman/android-debloater/releases/latest)**: a single 330 KB file with nothing to install. Windows 10 or 11.

![Debloater's main window: the phone's apps with icons, status and safety ratings, two apps ticked for removal, and the details panel for Facebook](docs/screenshots/main.png)

> **Use at your own risk.** Removing the wrong system app can break calls, Wi-Fi or the home screen, or stop the phone from starting. Debloater rates every app and can undo its changes, but it comes with no warranty (see [LICENSE](LICENSE)). Back up anything important first.

## Features

- **One-click ADB setup.** Downloads Google's official platform-tools and adds them to your PATH.
- **USB or Wi-Fi.** Connect with a cable, pair with a code (Android 11+), or switch a USB-connected phone to Wi-Fi in one click.
- **App list with real icons and names**, plus package name, type, status and a **safety rating**:
  - Ratings come from the [UAD-ng](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation) community list (about 5,400 packages, refreshed every 3 days) and Debloater's own notes.
  - When the two disagree, the more cautious rating is shown.
- **Details panel** for the selected app:
  - full description, version, install and update dates, last used, app/data/cache size;
  - **Open app**, **App info**, **Force stop**, **Clear data** and **Play Store** buttons.
- **Filters:** All, User apps, System apps, Safe to remove, **Not used in 30 days**, Background restricted, Disabled, Removed.
- **Batch actions on ticked apps:**
  - **Uninstall**
  - **Disable**
  - **Restrict background**
  - **Restore**, which puts an app back to normal whatever was done to it.
- **Undo changes.** Lists every app changed with Debloater on this phone, and puts back the ones you tick.
- **Phone health check.** A minute after you remove apps, Debloater reads the phone's crash log:
  - If something keeps crashing or freezing, it tells you.
  - If the crash names an app you removed, it offers to restore that app.
  - Run it again any time from **More › Check phone health**.
- **APK backup.** Apps you installed yourself are backed up to the PC before they're uninstalled, so Undo can reinstall them.
  - Play Store apps are skipped by default, which is much faster over Wi-Fi. For those, Undo opens the Play Store page on the phone instead.
- **Protected apps.** Apps the phone won't let you uninstall are marked "Can't be uninstalled on this phone — use Disable". Pressing **Uninstall** disables them instead.
- **Smart install.** Pick or drag-and-drop `.apk`, `.apks`, `.xapk` or `.apkm` files, or whole folders. Split APKs are installed together.
  - Each app is copied to the phone once and checked there with Android's own reader before anything is installed. The check shows:
    - whether it will install, and if not, why. Examples: it's built to be part of another phone's system, a newer version is already installed, or it needs a newer Android.
    - whether it will work. It names the permissions only built-in apps get, like call recording.
    - who signed it, and a warning when it's signed with a public test key (usually a modified copy).
  - Android 14 blocks apps made for very old Android versions. Debloater installs them with the official override.
  - After installing a phone, SMS, browser or home-screen app, Debloater offers to make it the default. If the app asks for permissions only ADB can give (like `WRITE_SECURE_SETTINGS`), it offers to grant them.
  - Without root, a downloaded app always installs as a normal app, not a system app. An exception is an update to a built-in app signed by the same company, which keeps its system permissions.
- **Tweaks.** Change settings on the phone that are hidden or hard to find. Every change can be reset, and **Undo all tweaks** puts everything back:
  - animation speed;
  - screen size (density);
  - always-highest refresh rate;
  - Private DNS ad blocking (AdGuard, Cloudflare, Quad9 or your own server). Debloater checks the phone can still reach websites, and offers to switch back if not;
  - default phone, SMS, browser and home-screen apps;
  - battery exemptions;
  - Android's child process limit (for Termux).
- **Icon cache.** After the first load, only new or updated apps are read again, so reloading is much faster.
- **Save list / Load list.** Repeat the same cleanup after your next factory reset.

| Checking APKs before installing | Tweaks |
|---|---|
| ![The install check window: one app ready, two that install with notes, and one that won't install, with the reasons for the selected app](docs/screenshots/install-check.png) | ![The Tweaks window: animation speed, screen size, refresh rate, Private DNS and default apps](docs/screenshots/tweaks.png) |

The screenshots were taken with a demo phone.

## Use it

1. Download `Debloater.exe` from the [Releases page](https://github.com/thechampusman/android-debloater/releases/latest) and run it. Nothing else needs to be installed, because it uses the .NET Framework that ships with Windows 10/11.
   - The exe isn't code-signed, so Windows SmartScreen may say "Windows protected your PC". Click **More info › Run anyway**. You can check the file against the SHA-256 listed on the release, or build it yourself (see below).
2. If ADB is missing, click **Install ADB**. An ADB that's already running (for example the one that comes with scrcpy) is used automatically.
3. On the phone:
   - Open **Settings › About device › Version** and tap **Build number** 7 times.
   - Open **Settings › Additional settings › Developer options** and turn on **USB debugging**.
   - Plug the phone in and tap **Allow** on the popup. Or use **Wi-Fi...** instead of a cable.
4. Tick apps (the ticks stay when you change the search) and press a button at the bottom right.

Shortcuts:
- **Ctrl+F** — search
- **F5** — reload
- **Shift+F5** — reload and refresh cached names and icons

## What the buttons run on the phone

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

**Be careful anyway.** Apps rated **Keep (unsafe)** need two confirmations. Removing them can break calls, Wi-Fi or the home screen, or stop the phone from booting.

On realme / OPPO / OnePlus (ColorOS):
- Some apps are protected from uninstalling. Examples are App Market, Game Center and Secure Payment, which fail with `DELETE_FAILED_INTERNAL_ERROR`. Disabling them still works.
  - Debloater knows these three already, and remembers any other app your phone refuses.
  - It marks them in the list and disables them when you press **Uninstall**.
- **Restrict background** and these **Tweaks** only work after you turn on **Disable permission monitoring** in Developer options: animation speed, screen size, refresh rate, Private DNS and the child process limit.
  - Without it the phone refuses with "does not have android.permission.MANAGE_APP_OPS_MODES" or "WRITE_SECURE_SETTINGS".
  - The Tweaks window detects this and shows how to fix it. Default apps and battery exemptions work either way.
  - You can turn it off again when you're done.
- realme lists about 40 of its own services (Phone, System UI...) as battery exemptions. Debloater shows them as built in and won't remove them.
- Some system apps refuse **Disable** ("Shell cannot change component state"). Use **Uninstall** for those.
- To install APKs, **Install via USB** must be turned on in Developer options.

## Where things are stored

Everything is in `%LOCALAPPDATA%\Debloater\`:

- `platform-tools\` — ADB
- `history.log` — every change, used by Undo and the health check
- `tweaks.tsv` — the value each tweaked setting had before Debloater changed it, used by Reset and Undo all tweaks
- `app.log` — the log box, plus the phone's raw replies and any crash details, for troubleshooting
- `apk-backups\<package>\<date>\` — backed-up APKs
- `cache\` — icon cache per phone
- `uad_lists.json` — safety list
- `settings.ini`

## How names, icons, usage and sizes are read

ADB alone can't provide app names or icons. The exe contains a small helper (`helper/AppLister.java`, about 9 KB). It also checks APK files before they're installed. The app copies it to `/data/local/tmp` and runs it with `app_process`, the same method scrcpy uses. Nothing is installed on the phone, and the helper is deleted afterwards.

The helper reads app details from Android's package manager, last-used times from its usage-stats service, and sizes from its storage-stats service. If some of that isn't available on a phone, the app shows "Unknown" and carries on.

## Build from source

No Visual Studio or .NET SDK is needed.

- `build.bat` compiles `dist\Debloater.exe` with the C# compiler that ships with Windows (.NET Framework 4.x).
- `build-helper.ps1` rebuilds `helper\applister.jar`. You only need it if you change the Java helper. It requires a JDK and downloads `android.jar` and Google's D8 tool into `.buildtools\`.

## Troubleshooting

- **Phone not detected:** try another cable, since some only charge. Use a USB port directly on the PC, and set the USB mode to "File transfer".
- **Stuck on "Check your phone":** unlock the phone and look for the Allow popup. If it doesn't appear, go to Developer options, tap **Revoke USB debugging authorisations**, then reconnect.
- **Names/icons missing:** the log at the bottom says why the helper failed. The app still works with package names only.
- **Something else:** open an [issue](https://github.com/thechampusman/android-debloater/issues). Include your phone model, its Android version, and the relevant lines from `%LOCALAPPDATA%\Debloater\app.log`.

## Credits

- Safety ratings: the [Universal Android Debloater Next Generation](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation) community list (GPL-3.0). It's downloaded when the app runs and isn't included in this repository.
- Reading app names and icons with `app_process`: the same technique [scrcpy](https://github.com/Genymobile/scrcpy) uses.
- ADB: Google's [Android SDK Platform-Tools](https://developer.android.com/tools/releases/platform-tools), downloaded from Google when you click Install ADB.

## License

[MIT](LICENSE) © 2026 thechampusman
