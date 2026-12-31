package com.afinador.movil;

import android.app.usage.NetworkStats;
import android.app.usage.NetworkStatsManager;
import android.app.usage.StorageStats;
import android.app.usage.StorageStatsManager;
import android.app.usage.UsageStats;
import android.app.usage.UsageStatsManager;
import android.content.Context;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.graphics.drawable.Drawable;
import android.net.ConnectivityManager;
import android.os.PowerManager;
import android.os.UserHandle;
import android.os.storage.StorageManager;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/** Lista de apps instaladas con tamaño, caché, uso y datos. Muestra todo: el usuario decide. */
public final class Apps {

    public static final class App {
        public String pkg, label;
        public Drawable icon;
        public boolean system, stopped, enabled, unrestricted, launchable;
        public long appBytes, dataBytes, cacheBytes;
        public long lastUsed, fgTime7d, data7d;
        public int uid;
        public boolean checked;
        public long total() { return appBytes + dataBytes + cacheBytes; }
    }

    public interface Progress { void on(String msg); }

    public static List<App> load(Context ctx, boolean withIcons, Progress p) {
        PackageManager pm = ctx.getPackageManager();
        List<ApplicationInfo> infos = pm.getInstalledApplications(PackageManager.MATCH_DISABLED_COMPONENTS);
        boolean usage = Util.hasUsage(ctx);
        StorageStatsManager ssm = (StorageStatsManager) ctx.getSystemService(Context.STORAGE_STATS_SERVICE);
        PowerManager power = (PowerManager) ctx.getSystemService(Context.POWER_SERVICE);
        UserHandle me = android.os.Process.myUserHandle();

        Map<String, UsageStats> use = new HashMap<>();
        Map<String, Long> fg7 = new HashMap<>();
        Map<Integer, Long> net = new HashMap<>();
        if (usage) {
            UsageStatsManager usm = (UsageStatsManager) ctx.getSystemService(Context.USAGE_STATS_SERVICE);
            long now = System.currentTimeMillis();
            try { use = usm.queryAndAggregateUsageStats(now - 365L * 86400000L, now); } catch (Exception ignored) {}
            try {
                Map<String, UsageStats> w = usm.queryAndAggregateUsageStats(now - 7L * 86400000L, now);
                for (Map.Entry<String, UsageStats> e : w.entrySet()) fg7.put(e.getKey(), e.getValue().getTotalTimeInForeground());
            } catch (Exception ignored) {}
            net = network(ctx, now - 7L * 86400000L, now);
        }

        List<App> out = new ArrayList<>();
        int i = 0;
        for (ApplicationInfo ai : infos) {
            i++;
            if (p != null && (i % 10) == 0) p.on("Leyendo apps " + i + "/" + infos.size() + "…");
            if (ai.packageName.equals(ctx.getPackageName()) || ai.packageName.equals(Factory.WELLBEING)) continue;
            App a = new App();
            a.pkg = ai.packageName;
            a.uid = ai.uid;
            a.label = String.valueOf(ai.loadLabel(pm));
            a.system = (ai.flags & (ApplicationInfo.FLAG_SYSTEM | ApplicationInfo.FLAG_UPDATED_SYSTEM_APP)) != 0;
            a.stopped = (ai.flags & ApplicationInfo.FLAG_STOPPED) != 0;
            a.enabled = ai.enabled;
            a.launchable = pm.getLaunchIntentForPackage(ai.packageName) != null;
            a.unrestricted = power.isIgnoringBatteryOptimizations(ai.packageName);
            if (withIcons) { try { a.icon = ai.loadIcon(pm); } catch (Exception ignored) {} }
            if (usage) {
                try {
                    StorageStats s = ssm.queryStatsForPackage(StorageManager.UUID_DEFAULT, ai.packageName, me);
                    a.appBytes = s.getAppBytes(); a.dataBytes = s.getDataBytes() - s.getCacheBytes(); a.cacheBytes = s.getCacheBytes();
                    if (a.dataBytes < 0) a.dataBytes = 0;
                } catch (Exception ignored) {}
                UsageStats u = use.get(ai.packageName);
                if (u != null) a.lastUsed = u.getLastTimeUsed();
                Long f = fg7.get(ai.packageName);
                if (f != null) a.fgTime7d = f;
                Long d = net.get(ai.uid);
                if (d != null) a.data7d = d;
            }
            out.add(a);
        }
        return out;
    }

    /** Bytes por UID (wifi + móvil) en el intervalo. Necesita el acceso a uso. */
    private static Map<Integer, Long> network(Context ctx, long from, long to) {
        Map<Integer, Long> m = new HashMap<>();
        NetworkStatsManager nsm = (NetworkStatsManager) ctx.getSystemService(Context.NETWORK_STATS_SERVICE);
        int[] types = {ConnectivityManager.TYPE_WIFI, ConnectivityManager.TYPE_MOBILE};
        for (int t : types) {
            try (NetworkStats ns = nsm.querySummary(t, null, from, to)) {
                NetworkStats.Bucket b = new NetworkStats.Bucket();
                while (ns.hasNextBucket()) {
                    ns.getNextBucket(b);
                    long v = b.getRxBytes() + b.getTxBytes();
                    Long old = m.get(b.getUid());
                    m.put(b.getUid(), (old == null ? 0 : old) + v);
                }
            } catch (Exception ignored) {}
        }
        return m;
    }

    /** Caché actual de una app (para comprobar lo liberado). -1 si no se puede leer. */
    public static long cacheOf(Context ctx, String pkg) {
        try {
            StorageStatsManager ssm = (StorageStatsManager) ctx.getSystemService(Context.STORAGE_STATS_SERVICE);
            return ssm.queryStatsForPackage(StorageManager.UUID_DEFAULT, pkg, android.os.Process.myUserHandle()).getCacheBytes();
        } catch (Exception e) { return -1; }
    }

    public static boolean isStopped(Context ctx, String pkg) {
        try { return (ctx.getPackageManager().getApplicationInfo(pkg, 0).flags & ApplicationInfo.FLAG_STOPPED) != 0; }
        catch (Exception e) { return false; }
    }
}
