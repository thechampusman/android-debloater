package com.debloater;

import android.app.Application;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.PermissionInfo;
import android.content.pm.ResolveInfo;
import android.content.pm.Signature;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.Drawable;
import android.os.Build;
import android.os.IBinder;
import android.os.Looper;
import android.util.Base64;

import java.io.BufferedReader;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileReader;
import java.io.PrintStream;
import java.lang.reflect.Constructor;
import java.lang.reflect.Field;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.security.MessageDigest;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Runs on the phone through app_process (nothing gets installed).
 *
 *   CLASSPATH=/data/local/tmp/debloater-helper.jar app_process / com.debloater.AppLister list [iconSize] [knownFile]
 *   CLASSPATH=/data/local/tmp/debloater-helper.jar app_process / com.debloater.AppLister sizes
 *
 * "list" prints, per package:
 *   APP pkg label flags enabled installed launchable version versionCode firstInstall lastUpdate lastUsed apkBytes icon
 * (tab separated; label/version/icon are base64). When knownFile lists the package with the same
 * lastUpdateTime, label and icon are sent as "=" because the PC already has them cached.
 *
 * "sizes" prints: SIZE pkg appBytes dataBytes cacheBytes
 *
 *   ... com.debloater.AppLister perms package
 *
 * "perms" prints an installed app's requested permissions: PERM name protectionLevel granted(1/0) definer
 *
 *   ... com.debloater.AppLister inspect iconSize /data/local/tmp/file.apk
 *
 * "inspect" reads an APK file with Android's own parser, before it is installed, and prints:
 *   PHONE sdk abis platformSigner
 *   APK pkg label version versionCode minSdk targetSdk sharedUserId flags signer signerSubject icon
 *   INSTALLED installedForUser flags version versionCode signer label   (only if the package is on the phone)
 *   SHARED sharedUserId sameSigner(1/0/-) memberPackage                  (only if the APK asks for a shared user)
 *   PERM name definer protectionLevel definerIsSystem sameSignerAsDefiner (one per requested permission)
 * Signers are comma-separated SHA-256 digests of the signing certificates.
 */
public final class AppLister {
    private static final int GET_SIGNATURES = 0x00000040;
    private static final int GET_PERMISSIONS = 0x00001000;
    private static final int MATCH_DISABLED_COMPONENTS = 0x00000200;
    private static final int MATCH_DISABLED_UNTIL_USED_COMPONENTS = 0x00008000;
    private static final int MATCH_UNINSTALLED_PACKAGES = 0x00002000;
    private static final int FLAG_INSTALLED = 0x00800000;
    private static final int INTERVAL_YEARLY = 3;
    private static final String SHELL_PACKAGE = "com.android.shell";

    private static Method longVersionCode;
    private static boolean longVersionCodeLooked;

    private AppLister() {
    }

    public static void main(String[] args) {
        String mode = args.length > 0 ? args[0] : "list";
        PrintStream out = System.out;
        int code = 0;
        try {
            if ("sizes".equals(mode)) {
                sizes(out);
            } else if ("inspect".equals(mode)) {
                inspect(out, args);
            } else if ("perms".equals(mode)) {
                perms(out, args);
            } else if ("firewall".equals(mode)) {
                firewall(out, args);
            } else if ("setup-state".equals(mode)) {
                setupState(out);
            } else if ("requesters".equals(mode)) {
                requesters(out, args);
            } else {
                list(out, args);
            }
        } catch (Throwable t) {
            out.print("ERR\t" + b64(describe(t)) + "\n");
            code = 1;
        }
        out.flush();
        System.exit(code);
    }

    // ------------------------------------------------------------------ list

    private static void list(PrintStream out, String[] args) throws Exception {
        int iconSize = args.length > 1 ? parseInt(args[1], 64) : 64;
        Map<String, Long> known = args.length > 2 ? readKnown(args[2]) : new HashMap<String, Long>();

        PackageManager pm = systemContext().getPackageManager();
        List<PackageInfo> packages =
                pm.getInstalledPackages(MATCH_UNINSTALLED_PACKAGES | MATCH_DISABLED_COMPONENTS);
        out.print("COUNT\t" + packages.size() + "\n");
        out.flush();

        Set<String> launchable = launchablePackages(pm);
        Map<String, Long> usage = lastUsedTimes();
        out.print("INFO\tusage=" + (usage != null ? 1 : 0) + "\tlaunch=" + (launchable != null ? 1 : 0) + "\n");
        out.flush();

        for (PackageInfo pi : packages) {
            ApplicationInfo ai = pi.applicationInfo;
            if (ai == null) {
                continue;
            }
            String pkg = pi.packageName;
            Long knownTime = known.get(pkg);
            boolean cached = knownTime != null && knownTime.longValue() == pi.lastUpdateTime;

            String label = "=";
            String icon = "=";
            if (!cached) {
                label = b64(loadLabel(pm, ai));
                icon = iconSize > 0 ? renderIconSafe(pm, ai, iconSize) : "";
            }

            String launch = launchable == null ? "-" : (launchable.contains(pkg) ? "1" : "0");
            long lastUsed = -1;
            if (usage != null) {
                Long t = usage.get(pkg);
                lastUsed = t == null ? 0 : t.longValue();
            }
            boolean installed = (ai.flags & FLAG_INSTALLED) != 0;

            StringBuilder sb = new StringBuilder(icon.length() + 256);
            sb.append("APP\t").append(pkg)
                    .append('\t').append(label)
                    .append('\t').append(ai.flags)
                    .append('\t').append(ai.enabled ? '1' : '0')
                    .append('\t').append(installed ? '1' : '0')
                    .append('\t').append(launch)
                    .append('\t').append(b64(pi.versionName == null ? "" : pi.versionName))
                    .append('\t').append(versionCode(pi))
                    .append('\t').append(pi.firstInstallTime)
                    .append('\t').append(pi.lastUpdateTime)
                    .append('\t').append(lastUsed)
                    .append('\t').append(apkSize(ai))
                    .append('\t').append(icon)
                    .append('\n');
            out.print(sb);
            out.flush();
        }
        out.print("DONE\n");
    }

    /**
     * The app's own label, or its package name. Not pm.getApplicationLabel(): when resources can't be
     * read that returns the Application class name (e.g. "com.android.browser.AppBrowser").
     */
    private static String loadLabel(PackageManager pm, ApplicationInfo ai) {
        try {
            if (ai.nonLocalizedLabel != null) {
                String s = ai.nonLocalizedLabel.toString().trim();
                if (s.length() > 0) {
                    return s;
                }
            }
            if (ai.labelRes != 0) {
                CharSequence cs = pm.getText(ai.packageName, ai.labelRes, ai);
                if (cs != null) {
                    String s = cs.toString().trim();
                    if (s.length() > 0) {
                        return s;
                    }
                }
            }
        } catch (Throwable ignored) {
            // fall through
        }
        return ai.packageName;
    }

    private static Set<String> launchablePackages(PackageManager pm) {
        Intent intent = new Intent(Intent.ACTION_MAIN);
        intent.addCategory(Intent.CATEGORY_LAUNCHER);
        int[] flagSets = {
                MATCH_DISABLED_COMPONENTS | MATCH_DISABLED_UNTIL_USED_COMPONENTS | MATCH_UNINSTALLED_PACKAGES,
                MATCH_DISABLED_COMPONENTS,
                0
        };
        for (int flags : flagSets) {
            try {
                List<ResolveInfo> list = pm.queryIntentActivities(intent, flags);
                Set<String> set = new HashSet<String>();
                for (ResolveInfo r : list) {
                    if (r.activityInfo != null) {
                        set.add(r.activityInfo.packageName);
                    }
                }
                if (!set.isEmpty()) {
                    return set;
                }
            } catch (Throwable ignored) {
                // try the next flag set
            }
        }
        return null;
    }

    /** Last time each package was in the foreground, via the hidden usage stats binder (shell may read it). */
    private static Map<String, Long> lastUsedTimes() {
        try {
            Object svc = service("usagestats", "android.app.usage.IUsageStatsManager$Stub");
            if (svc == null) {
                return null;
            }
            long now = System.currentTimeMillis();
            long begin = now - 3L * 365 * 24 * 60 * 60 * 1000;
            Object slice = null;
            boolean called = false;
            for (Method m : svc.getClass().getMethods()) {
                if (!"queryUsageStats".equals(m.getName())) {
                    continue;
                }
                Class<?>[] p = m.getParameterTypes();
                if (p.length == 5 && p[3] == String.class) {
                    slice = m.invoke(svc, Integer.valueOf(INTERVAL_YEARLY), Long.valueOf(begin), Long.valueOf(now),
                            SHELL_PACKAGE, Integer.valueOf(0));
                    called = true;
                } else if (p.length == 4 && p[3] == String.class) {
                    slice = m.invoke(svc, Integer.valueOf(INTERVAL_YEARLY), Long.valueOf(begin), Long.valueOf(now),
                            SHELL_PACKAGE);
                    called = true;
                }
                if (called) {
                    break;
                }
            }
            if (slice == null) {
                return null;
            }
            List<?> stats = (List<?>) slice.getClass().getMethod("getList").invoke(slice);
            if (stats == null || stats.isEmpty()) {
                return null;
            }
            Map<String, Long> result = new HashMap<String, Long>();
            Method getPkg = null;
            Method getLast = null;
            for (Object s : stats) {
                if (getPkg == null) {
                    getPkg = s.getClass().getMethod("getPackageName");
                    getLast = s.getClass().getMethod("getLastTimeUsed");
                }
                String pkg = (String) getPkg.invoke(s);
                long t = ((Long) getLast.invoke(s)).longValue();
                Long prev = result.get(pkg);
                if (t > 0 && (prev == null || t > prev.longValue())) {
                    result.put(pkg, Long.valueOf(t));
                }
            }
            return result;
        } catch (Throwable t) {
            return null;
        }
    }

    private static long versionCode(PackageInfo pi) {
        if (!longVersionCodeLooked) {
            longVersionCodeLooked = true;
            try {
                longVersionCode = PackageInfo.class.getMethod("getLongVersionCode");
            } catch (Throwable ignored) {
                longVersionCode = null;
            }
        }
        if (longVersionCode != null) {
            try {
                return ((Long) longVersionCode.invoke(pi)).longValue();
            } catch (Throwable ignored) {
                // fall through
            }
        }
        return pi.versionCode;
    }

    private static long apkSize(ApplicationInfo ai) {
        long total = 0;
        try {
            if (ai.sourceDir != null) {
                total += new File(ai.sourceDir).length();
            }
        } catch (Throwable ignored) {
            // unknown
        }
        try {
            Field f = ApplicationInfo.class.getField("splitSourceDirs");
            String[] splits = (String[]) f.get(ai);
            if (splits != null) {
                for (String s : splits) {
                    total += new File(s).length();
                }
            }
        } catch (Throwable ignored) {
            // no splits
        }
        return total;
    }

    // ------------------------------------------------------------------ sizes

    private static void sizes(PrintStream out) throws Exception {
        PackageManager pm = systemContext().getPackageManager();
        List<ApplicationInfo> apps = pm.getInstalledApplications(MATCH_DISABLED_COMPONENTS);
        Object svc = service("storagestats", "android.app.usage.IStorageStatsManager$Stub");
        Method query = svc == null ? null : findMethod(svc, "queryStatsForPackage", 4);
        if (query == null) {
            out.print("SIZEERR\t" + b64("storage stats service not available") + "\n");
            out.print("DONE\n");
            return;
        }

        Method getApp = null;
        Method getData = null;
        Method getCache = null;
        int ok = 0;
        int failed = 0;
        for (ApplicationInfo ai : apps) {
            try {
                Object st = query.invoke(svc, new Object[] {null, ai.packageName, Integer.valueOf(0), SHELL_PACKAGE});
                if (getApp == null) {
                    Class<?> c = st.getClass();
                    getApp = c.getMethod("getAppBytes");
                    getData = c.getMethod("getDataBytes");
                    getCache = c.getMethod("getCacheBytes");
                }
                out.print("SIZE\t" + ai.packageName + "\t" + getApp.invoke(st) + "\t" + getData.invoke(st)
                        + "\t" + getCache.invoke(st) + "\n");
                ok++;
                if (ok % 10 == 0) {
                    out.flush();
                }
            } catch (Throwable t) {
                failed++;
                if (failed == 1) {
                    out.print("SIZEERR\t" + b64(describe(t)) + "\n");
                }
                if (ok == 0 && failed >= 3) {
                    break;
                }
            }
        }
        out.print("DONE\n");
    }

    // ------------------------------------------------------------------ inspect

    private static void inspect(PrintStream out, String[] args) throws Exception {
        int iconSize = args.length > 1 ? parseInt(args[1], 64) : 64;
        if (args.length < 3) {
            throw new IllegalArgumentException("no APK path");
        }
        String path = args[2];
        PackageManager pm = systemContext().getPackageManager();

        out.print("PHONE\t" + Build.VERSION.SDK_INT + "\t" + join(supportedAbis()) + "\t"
                + digests(signaturesOf(pm, "android")) + "\n");
        out.flush();

        PackageInfo pi = pm.getPackageArchiveInfo(path, GET_PERMISSIONS | GET_SIGNATURES);
        if (pi == null || pi.applicationInfo == null) {
            out.print("ERR\t" + b64("Android couldn't read this APK. The file is damaged or isn't an app.") + "\n");
            out.print("DONE\n");
            return;
        }
        ApplicationInfo ai = pi.applicationInfo;
        ai.sourceDir = path;
        ai.publicSourceDir = path;
        String signer = digests(pi.signatures);
        String subject = pi.signatures != null && pi.signatures.length > 0 ? subjectOf(pi.signatures[0]) : "";
        String icon = iconSize > 0 ? renderIconSafe(pm, ai, iconSize) : "";

        out.print("APK\t" + pi.packageName
                + "\t" + b64(loadLabel(pm, ai))
                + "\t" + b64(pi.versionName == null ? "" : pi.versionName)
                + "\t" + versionCode(pi)
                + "\t" + intField(ai, "minSdkVersion")
                + "\t" + ai.targetSdkVersion
                + "\t" + (pi.sharedUserId == null ? "-" : pi.sharedUserId)
                + "\t" + ai.flags
                + "\t" + signer
                + "\t" + b64(subject)
                + "\t" + (icon.length() == 0 ? "=" : icon)
                + "\n");
        out.flush();

        // The same package already on the phone, including built-in apps removed for this user.
        try {
            PackageInfo cur = pm.getPackageInfo(pi.packageName,
                    GET_SIGNATURES | MATCH_UNINSTALLED_PACKAGES | MATCH_DISABLED_COMPONENTS);
            ApplicationInfo ca = cur.applicationInfo;
            boolean installed = ca != null && (ca.flags & FLAG_INSTALLED) != 0;
            out.print("INSTALLED\t" + (installed ? 1 : 0)
                    + "\t" + (ca == null ? 0 : ca.flags)
                    + "\t" + b64(cur.versionName == null ? "" : cur.versionName)
                    + "\t" + versionCode(cur)
                    + "\t" + digests(cur.signatures)
                    + "\t" + b64(ca == null ? "" : loadLabel(pm, ca))
                    + "\n");
        } catch (PackageManager.NameNotFoundException e) {
            // a new app
        }

        if (pi.sharedUserId != null) {
            String member = null;
            for (PackageInfo p : pm.getInstalledPackages(MATCH_UNINSTALLED_PACKAGES)) {
                if (pi.sharedUserId.equals(p.sharedUserId) && !pi.packageName.equals(p.packageName)) {
                    member = p.packageName;
                    break;
                }
            }
            String same = member == null ? "-" : (sameSigner(digests(signaturesOf(pm, member)), signer) ? "1" : "0");
            out.print("SHARED\t" + pi.sharedUserId + "\t" + same + "\t" + (member == null ? "-" : member) + "\n");
        }

        if (pi.requestedPermissions != null) {
            Map<String, String> signerOf = new HashMap<String, String>();
            for (String perm : pi.requestedPermissions) {
                if (perm == null) {
                    continue;
                }
                String definer = "-";
                int level = -1;
                String system = "-";
                String same = "-";
                try {
                    PermissionInfo info = pm.getPermissionInfo(perm, 0);
                    level = info.protectionLevel;
                    if (info.packageName != null) {
                        definer = info.packageName;
                        String ds = signerOf.get(definer);
                        if (ds == null) {
                            ds = digests(signaturesOf(pm, definer));
                            signerOf.put(definer, ds);
                        }
                        same = sameSigner(ds, signer) ? "1" : "0";
                        try {
                            ApplicationInfo da = pm.getApplicationInfo(definer, MATCH_UNINSTALLED_PACKAGES);
                            system = (da.flags & ApplicationInfo.FLAG_SYSTEM) != 0 ? "1" : "0";
                        } catch (Throwable ignored) {
                            // unknown
                        }
                    }
                } catch (PackageManager.NameNotFoundException e) {
                    // declared by the app itself, or not on this phone
                }
                out.print("PERM\t" + perm + "\t" + definer + "\t" + level + "\t" + system + "\t" + same + "\n");
            }
        }
        out.print("DONE\n");
    }

    // ------------------------------------------------------------------ perms

    /**
     * The permissions an installed app asks for, with their protection level and whether user 0 has them:
     *   APP pkg targetSdk appFlags
     *   PERM name protectionLevel granted(1/0) definer
     */
    private static void perms(PrintStream out, String[] args) throws Exception {
        if (args.length < 2) {
            throw new IllegalArgumentException("no package");
        }
        PackageManager pm = systemContext().getPackageManager();
        PackageInfo pi = pm.getPackageInfo(args[1], GET_PERMISSIONS | MATCH_DISABLED_COMPONENTS);
        ApplicationInfo ai = pi.applicationInfo;
        out.print("APP\t" + pi.packageName + "\t" + (ai == null ? 0 : ai.targetSdkVersion) + "\t" + (ai == null ? 0 : ai.flags) + "\n");
        String[] names = pi.requestedPermissions;
        int[] flags = pi.requestedPermissionsFlags;
        if (names != null) {
            for (int i = 0; i < names.length; i++) {
                if (names[i] == null) {
                    continue;
                }
                int level = -1;
                String definer = "-";
                try {
                    PermissionInfo info = pm.getPermissionInfo(names[i], 0);
                    level = info.protectionLevel;
                    if (info.packageName != null) {
                        definer = info.packageName;
                    }
                } catch (PackageManager.NameNotFoundException e) {
                    // declared by the app itself, or unknown on this phone
                }
                boolean granted = flags != null && i < flags.length && (flags[i] & PackageInfo.REQUESTED_PERMISSION_GRANTED) != 0;
                out.print("PERM\t" + names[i] + "\t" + level + "\t" + (granted ? 1 : 0) + "\t" + definer + "\n");
            }
        }
        out.print("DONE\n");
    }

    // ------------------------------------------------------------------ firewall

    /** ConnectivityManager.FIREWALL_CHAIN_OEM_DENY_3: a deny list the platform keeps free for this use. */
    private static final int CHAIN_OEM_DENY_3 = 9;
    private static final int RULE_DEFAULT = 0;
    private static final int RULE_DENY = 2;

    /**
     * Per-app internet blocking through the system firewall (Android 13+; the shell user may do this):
     *   firewall state uid      prints FW chainEnabled(1/0/?) rule(0 default, 1 allow, 2 deny, ?)
     *   firewall block uid      turns the chain on and denies the app
     *   firewall allow uid      removes the app's deny rule
     * Android forgets these rules when it restarts.
     */
    private static void firewall(PrintStream out, String[] args) throws Exception {
        if (args.length < 3) {
            throw new IllegalArgumentException("usage: firewall state|block|allow uid");
        }
        int uid = Integer.parseInt(args[2]);
        Object cm = systemContext().getSystemService(Context.CONNECTIVITY_SERVICE);
        Class<?> c = cm.getClass();
        String what = args[1];
        if ("block".equals(what)) {
            c.getMethod("setFirewallChainEnabled", int.class, boolean.class).invoke(cm, CHAIN_OEM_DENY_3, true);
            c.getMethod("setUidFirewallRule", int.class, int.class, int.class).invoke(cm, CHAIN_OEM_DENY_3, uid, RULE_DENY);
        } else if ("allow".equals(what)) {
            c.getMethod("setUidFirewallRule", int.class, int.class, int.class).invoke(cm, CHAIN_OEM_DENY_3, uid, RULE_DEFAULT);
        } else if (!"state".equals(what)) {
            throw new IllegalArgumentException("unknown firewall command " + what);
        }
        String chain = "?";
        String rule = "?";
        try {
            chain = ((Boolean) c.getMethod("getFirewallChainEnabled", int.class).invoke(cm, CHAIN_OEM_DENY_3)) ? "1" : "0";
        } catch (NoSuchMethodException e) {
            // Android 13 has no way to read it back
        }
        try {
            rule = String.valueOf(c.getMethod("getUidFirewallRule", int.class, int.class).invoke(cm, CHAIN_OEM_DENY_3, uid));
        } catch (NoSuchMethodException e) {
            // Android 13 has no way to read it back
        }
        out.print("FW\t" + chain + "\t" + rule + "\n");
        out.print("DONE\n");
    }

    /** Installed apps (user 0) that ask for a permission:  REQ pkg granted(1/0) */
    private static void requesters(PrintStream out, String[] args) throws Exception {
        if (args.length < 2) {
            throw new IllegalArgumentException("no permission");
        }
        String perm = args[1];
        PackageManager pm = systemContext().getPackageManager();
        for (PackageInfo pi : pm.getInstalledPackages(GET_PERMISSIONS)) {
            if (pi.requestedPermissions == null) {
                continue;
            }
            for (int i = 0; i < pi.requestedPermissions.length; i++) {
                if (perm.equals(pi.requestedPermissions[i])) {
                    boolean granted = pi.requestedPermissionsFlags != null && i < pi.requestedPermissionsFlags.length
                            && (pi.requestedPermissionsFlags[i] & PackageInfo.REQUESTED_PERMISSION_GRANTED) != 0;
                    out.print("REQ\t" + pi.packageName + "\t" + (granted ? 1 : 0) + "\n");
                    break;
                }
            }
        }
        out.print("DONE\n");
    }

    // ------------------------------------------------------------------ device owner

    /**
     * Makes the device policy service re-read "user_setup_complete" (IDevicePolicyManager.forceUpdateUserSetupComplete).
     * Setting a device owner over ADB is refused while accounts exist, but only once setup is complete, so the
     * PC turns that setting off, calls this, sets the owner, turns it back on and calls this again.
     *   setup-state      prints SETUP ok
     */
    private static void setupState(PrintStream out) throws Exception {
        IBinder binder = (IBinder) Class.forName("android.os.ServiceManager").getMethod("getService", String.class)
                .invoke(null, "device_policy");
        Object dpm = Class.forName("android.app.admin.IDevicePolicyManager$Stub").getMethod("asInterface", IBinder.class)
                .invoke(null, binder);
        try {
            dpm.getClass().getMethod("forceUpdateUserSetupComplete", int.class).invoke(dpm, 0);
        } catch (NoSuchMethodException e) {
            dpm.getClass().getMethod("forceUpdateUserSetupComplete").invoke(dpm);
        }
        out.print("SETUP\tok\n");
        out.print("DONE\n");
    }

    private static Signature[] signaturesOf(PackageManager pm, String pkg) {
        try {
            return pm.getPackageInfo(pkg, GET_SIGNATURES | MATCH_UNINSTALLED_PACKAGES).signatures;
        } catch (Throwable t) {
            return null;
        }
    }

    private static String digests(Signature[] sigs) {
        if (sigs == null || sigs.length == 0) {
            return "-";
        }
        String[] list = new String[sigs.length];
        for (int i = 0; i < sigs.length; i++) {
            try {
                byte[] d = MessageDigest.getInstance("SHA-256").digest(sigs[i].toByteArray());
                StringBuilder sb = new StringBuilder(64);
                for (byte b : d) {
                    sb.append(String.format("%02x", b & 0xff));
                }
                list[i] = sb.toString();
            } catch (Throwable t) {
                list[i] = "?";
            }
        }
        Arrays.sort(list);
        return join(list);
    }

    private static boolean sameSigner(String a, String b) {
        return a != null && !"-".equals(a) && a.indexOf('?') < 0 && a.equals(b);
    }

    private static String subjectOf(Signature sig) {
        try {
            X509Certificate cert = (X509Certificate) CertificateFactory.getInstance("X.509")
                    .generateCertificate(new ByteArrayInputStream(sig.toByteArray()));
            return cert.getSubjectX500Principal().getName();
        } catch (Throwable t) {
            return "";
        }
    }

    private static String[] supportedAbis() {
        try {
            String[] abis = (String[]) Build.class.getField("SUPPORTED_ABIS").get(null);
            if (abis != null && abis.length > 0) {
                return abis;
            }
        } catch (Throwable ignored) {
            // Android 4
        }
        return new String[] {Build.CPU_ABI};
    }

    private static int intField(Object o, String name) {
        try {
            return o.getClass().getField(name).getInt(o);
        } catch (Throwable t) {
            return 0;
        }
    }

    private static String join(String[] items) {
        StringBuilder sb = new StringBuilder();
        for (String s : items) {
            if (s == null || s.length() == 0) {
                continue;
            }
            if (sb.length() > 0) {
                sb.append(',');
            }
            sb.append(s);
        }
        return sb.length() == 0 ? "-" : sb.toString();
    }

    // ------------------------------------------------------------------ plumbing

    private static Context systemContext() throws Exception {
        try {
            Looper.prepareMainLooper();
        } catch (Throwable ignored) {
            // already prepared
        }

        Class<?> atClass = Class.forName("android.app.ActivityThread");
        try {
            // Same trick scrcpy uses: a fake ActivityThread marked as the system thread.
            Constructor<?> ctor = atClass.getDeclaredConstructor();
            ctor.setAccessible(true);
            Object thread = ctor.newInstance();

            Field current = atClass.getDeclaredField("sCurrentActivityThread");
            current.setAccessible(true);
            current.set(null, thread);

            Field system = atClass.getDeclaredField("mSystemThread");
            system.setAccessible(true);
            system.setBoolean(thread, true);

            fillConfigurationController(atClass, thread);

            Method getSystemContext = atClass.getDeclaredMethod("getSystemContext");
            Context ctx = (Context) getSystemContext.invoke(thread);
            if (ctx != null) {
                fillInitialApplication(atClass, thread, ctx);
                return ctx;
            }
        } catch (Throwable ignored) {
            // try the other path below
        }

        Object thread = atClass.getMethod("systemMain").invoke(null);
        return (Context) atClass.getMethod("getSystemContext").invoke(thread);
    }

    /**
     * Android 12+ loads app resources through ActivityThread.mConfigurationController; the fake
     * thread doesn't have one, so every label/icon lookup fails with a NullPointerException.
     */
    private static void fillConfigurationController(Class<?> atClass, Object thread) {
        try {
            Class<?> ccClass = Class.forName("android.app.ConfigurationController");
            Class<?> internal = Class.forName("android.app.ActivityThreadInternal");
            Constructor<?> ctor = ccClass.getDeclaredConstructor(internal);
            ctor.setAccessible(true);
            Field field = atClass.getDeclaredField("mConfigurationController");
            field.setAccessible(true);
            field.set(thread, ctor.newInstance(thread));
        } catch (Throwable ignored) {
            // Android 11 and older don't have it
        }
    }

    /** Some OEM builds (realme/ColorOS) read resources through the current Application, so give it one. */
    private static void fillInitialApplication(Class<?> atClass, Object thread, Context ctx) {
        try {
            Application app = new Application();
            Field base = ContextWrapper.class.getDeclaredField("mBase");
            base.setAccessible(true);
            base.set(app, ctx);
            Field field = atClass.getDeclaredField("mInitialApplication");
            field.setAccessible(true);
            field.set(thread, app);
        } catch (Throwable ignored) {
            // not needed on most phones
        }
    }

    private static Object service(String name, String stubClass) throws Exception {
        Class<?> sm = Class.forName("android.os.ServiceManager");
        IBinder binder = (IBinder) sm.getMethod("getService", String.class).invoke(null, name);
        if (binder == null) {
            return null;
        }
        return Class.forName(stubClass).getMethod("asInterface", IBinder.class).invoke(null, binder);
    }

    private static Method findMethod(Object target, String name, int params) {
        for (Method m : target.getClass().getMethods()) {
            if (m.getName().equals(name) && m.getParameterTypes().length == params) {
                return m;
            }
        }
        return null;
    }

    private static String renderIconSafe(PackageManager pm, ApplicationInfo ai, int size) {
        try {
            return renderIcon(pm, ai, size);
        } catch (Throwable t) {
            return "";
        }
    }

    private static String renderIcon(PackageManager pm, ApplicationInfo ai, int size) {
        Drawable d = null;
        try {
            d = pm.getApplicationIcon(ai);
        } catch (Throwable ignored) {
            // fall through
        }
        if (d == null && ai.icon != 0) {
            try {
                d = pm.getDrawable(ai.packageName, ai.icon, ai);
            } catch (Throwable ignored) {
                // fall through
            }
        }
        if (d == null) {
            return "";
        }

        Bitmap bmp = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bmp);
        d.setBounds(0, 0, size, size);
        d.draw(canvas);

        ByteArrayOutputStream bos = new ByteArrayOutputStream(8192);
        bmp.compress(Bitmap.CompressFormat.PNG, 100, bos);
        bmp.recycle();
        return Base64.encodeToString(bos.toByteArray(), Base64.NO_WRAP);
    }

    private static Map<String, Long> readKnown(String path) {
        Map<String, Long> map = new HashMap<String, Long>();
        BufferedReader reader = null;
        try {
            reader = new BufferedReader(new FileReader(path));
            String line;
            while ((line = reader.readLine()) != null) {
                int tab = line.indexOf('\t');
                if (tab <= 0) {
                    continue;
                }
                try {
                    map.put(line.substring(0, tab), Long.valueOf(Long.parseLong(line.substring(tab + 1).trim())));
                } catch (NumberFormatException ignored) {
                    // skip line
                }
            }
        } catch (Throwable ignored) {
            // no cache
        } finally {
            if (reader != null) {
                try {
                    reader.close();
                } catch (Throwable ignored) {
                    // ignore
                }
            }
        }
        return map;
    }

    private static int parseInt(String s, int def) {
        try {
            return Integer.parseInt(s);
        } catch (NumberFormatException e) {
            return def;
        }
    }

    private static String describe(Throwable t) {
        Throwable c = t;
        while (c instanceof InvocationTargetException && c.getCause() != null) {
            c = c.getCause();
        }
        return c.getClass().getName() + ": " + c.getMessage();
    }

    private static String b64(String s) {
        try {
            return Base64.encodeToString(s.getBytes("UTF-8"), Base64.NO_WRAP);
        } catch (Exception e) {
            return "";
        }
    }
}
