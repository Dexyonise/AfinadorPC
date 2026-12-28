package com.afinador.movil;

import android.accessibilityservice.AccessibilityServiceInfo;
import android.app.AppOpsManager;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Environment;
import android.os.Process;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.accessibility.AccessibilityManager;

import java.io.File;
import java.io.FileWriter;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/** Formato, ajustes, registro y comprobación de permisos. */
public final class Util {
    private Util() {}

    public static final Locale ES = new Locale("es", "ES");

    // ---------- Formato ----------

    public static String size(long b) {
        if (b < 1024) return b + " B";
        double v = b; String[] u = {"KB", "MB", "GB", "TB"}; int i = -1;
        do { v /= 1024; i++; } while (v >= 1024 && i < u.length - 1);
        return String.format(ES, v >= 100 ? "%.0f %s" : (v >= 10 ? "%.1f %s" : "%.2f %s"), v, u[i]);
    }

    public static String ago(long when) {
        if (when <= 0) return "sin uso registrado";
        long d = (System.currentTimeMillis() - when) / 86400000L;
        if (d <= 0) return "hoy";
        if (d == 1) return "ayer";
        if (d < 30) return "hace " + d + " días";
        if (d < 365) return "hace " + (d / 30) + (d / 30 == 1 ? " mes" : " meses");
        return "hace " + (d / 365) + (d / 365 == 1 ? " año" : " años");
    }

    public static String date(long when) {
        return new SimpleDateFormat("d MMM yyyy, HH:mm", ES).format(new Date(when));
    }

    public static String duration(long ms) {
        long m = ms / 60000;
        if (m < 1) return "menos de 1 min";
        if (m < 60) return m + " min";
        return (m / 60) + " h " + (m % 60) + " min";
    }

    public static String plural(int n, String one, String many) { return n + " " + (n == 1 ? one : many); }

    // ---------- Ajustes ----------

    public static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("ajustes", Context.MODE_PRIVATE);
    }

    public static Set<String> set(Context c, String key) {
        return new HashSet<>(prefs(c).getStringSet(key, new HashSet<>()));
    }

    public static void putSet(Context c, String key, Set<String> s) {
        prefs(c).edit().putStringSet(key, new HashSet<>(s)).apply();
    }

    // ---------- Registro ----------

    public static synchronized void log(Context c, String msg) {
        try {
            File f = new File(c.getFilesDir(), "afinador.log");
            if (f.length() > 512 * 1024) {
                File old = new File(c.getFilesDir(), "afinador.log.1");
                old.delete(); f.renameTo(old);
            }
            try (FileWriter w = new FileWriter(f, true)) {
                w.write(new SimpleDateFormat("yyyy-MM-dd HH:mm:ss", ES).format(new Date()) + "  " + msg + "\n");
            }
        } catch (Exception ignored) {}
    }

    /** Historial de limpiezas: una línea «fecha|origen|bytes|detalle». */
    public static synchronized void history(Context c, String origen, long bytes, String detalle) {
        try {
            File f = new File(c.getFilesDir(), "historial.txt");
            try (FileWriter w = new FileWriter(f, true)) {
                w.write(System.currentTimeMillis() + "|" + origen + "|" + bytes + "|" + detalle.replace('\n', ' ') + "\n");
            }
        } catch (Exception ignored) {}
        prefs(c).edit().putLong("ultima.limpieza", System.currentTimeMillis()).putLong("ultima.bytes", bytes).apply();
    }

    public static List<String> readHistory(Context c) {
        java.util.ArrayList<String> out = new java.util.ArrayList<>();
        File f = new File(c.getFilesDir(), "historial.txt");
        if (!f.exists()) return out;
        try (java.io.BufferedReader r = new java.io.BufferedReader(new java.io.FileReader(f))) {
            String l; while ((l = r.readLine()) != null) out.add(0, l);
        } catch (Exception ignored) {}
        return out;
    }

    // ---------- Permisos ----------

    public static boolean hasAllFiles() {
        return Environment.isExternalStorageManager();
    }

    public static boolean hasUsage(Context c) {
        AppOpsManager ops = (AppOpsManager) c.getSystemService(Context.APP_OPS_SERVICE);
        int mode = ops.unsafeCheckOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), c.getPackageName());
        if (mode == AppOpsManager.MODE_DEFAULT)
            return c.checkSelfPermission(android.Manifest.permission.PACKAGE_USAGE_STATS) == PackageManager.PERMISSION_GRANTED;
        return mode == AppOpsManager.MODE_ALLOWED;
    }

    public static boolean hasAccessibility(Context c) {
        String enabled = Settings.Secure.getString(c.getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        if (TextUtils.isEmpty(enabled)) return false;
        ComponentName me = new ComponentName(c, Automator.class);
        for (String s : enabled.split(":")) {
            ComponentName cn = ComponentName.unflattenFromString(s);
            if (me.equals(cn)) return true;
        }
        return false;
    }

    /** Android 17 o posterior con la Protección Avanzada encendida: no deja activar el servicio de accesibilidad. */
    public static boolean protegido(Context c) {
        if (Build.VERSION.SDK_INT < 37) return false;
        try {   // API más nueva que la de compilación (34)
            Class<?> k = Class.forName("android.security.advancedprotection.AdvancedProtectionManager");
            return (Boolean) k.getMethod("isAdvancedProtectionEnabled").invoke(c.getSystemService(k));
        } catch (Throwable e) { return false; }
    }

    /** Las acciones sobre otras apps se hacen desde el PC, sin tocar la protección del teléfono. */
    public static boolean modoPc(Context c) { return !hasAccessibility(c) && protegido(c); }

    public static boolean hasNotifications(Context c) {
        if (Build.VERSION.SDK_INT < 33) return ((NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE)).areNotificationsEnabled();
        return c.checkSelfPermission("android.permission.POST_NOTIFICATIONS") == PackageManager.PERMISSION_GRANTED;
    }

    public static void channel(Context c) {
        NotificationManager nm = (NotificationManager) c.getSystemService(Context.NOTIFICATION_SERVICE);
        nm.createNotificationChannel(new NotificationChannel("limpieza", "Limpieza automática", NotificationManager.IMPORTANCE_LOW));
        nm.createNotificationChannel(new NotificationChannel("vigilante", "Vigilante", NotificationManager.IMPORTANCE_DEFAULT));
    }

    /** Raíz del almacenamiento compartido (/storage/emulated/0). */
    public static File root() { return Environment.getExternalStorageDirectory(); }
}
