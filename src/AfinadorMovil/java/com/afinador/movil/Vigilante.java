package com.afinador.movil;

import android.app.ActivityManager;
import android.app.KeyguardManager;
import android.app.usage.UsageEvents;
import android.app.usage.UsageStatsManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;

import java.io.File;
import java.io.FileWriter;
import java.util.ArrayList;
import java.util.List;
import java.util.Set;

/**
 * Vigilante de apps apagadas. Vive dentro del servicio de accesibilidad (no es un proceso aparte).
 *
 * Una app apagada está detenida y con la batería en «Restringida». Si vuelve a estar en marcha
 * sin que el usuario la haya abierto en la sesión actual (desde el último bloqueo de pantalla),
 * el vigilante la cierra EN SEGUNDO PLANO (ActivityManager.killBackgroundProcesses): no abre
 * Ajustes, no muestra ninguna ventana ni capa y no interrumpe lo que el usuario esté haciendo.
 * Solo cierra procesos que no están en pantalla; la app que el usuario usa no se toca.
 *
 * Se comprueba al desbloquear, al apagar la pantalla, cada 30 s con la pantalla en uso
 * y cada 5 min con la pantalla apagada.
 */
final class Vigilante {
    private Vigilante() {}

    static final String APAGADAS = "apagadas";
    static final String ACTIVO = "vigilante";
    private static final long POLL_ON = 30_000, POLL_OFF = 5 * 60_000;

    private static Handler h;
    private static BroadcastReceiver rx;
    private static android.database.ContentObserver obs;
    private static Context ctx;

    static boolean enabled(Context c) { return Util.prefs(c).getBoolean(ACTIVO, true); }
    static Set<String> apagadas(Context c) { Set<String> s = Util.set(c, APAGADAS); s.remove(Factory.WELLBEING); return s; }

    /** Momento en que la app se detuvo por última vez con Afinador Móvil. */
    static void stopped(Context c, String pkg) {
        Util.prefs(c).edit().putLong("parada." + pkg, System.currentTimeMillis()).remove("despierta." + pkg).apply();
    }

    /** Apagar: batería «Restringida» + Detener, y quedan bajo el vigilante. Devuelve las tareas a lanzar. */
    static List<Automator.Task> offTasks(Context c, java.util.Map<String, String> pkgLabel) {
        Set<String> off = apagadas(c);
        List<Automator.Task> tasks = new ArrayList<>();
        for (java.util.Map.Entry<String, String> e : pkgLabel.entrySet()) {
            off.add(e.getKey());
            tasks.add(new Automator.Task(e.getKey(), e.getValue(), Automator.RESTRICT));
            tasks.add(new Automator.Task(e.getKey(), e.getValue(), Automator.STOP));
        }
        Util.putSet(c, APAGADAS, off);
        Util.log(c, "Apagadas: " + off);
        return tasks;
    }

    /** Encender: sale del vigilante y su batería vuelve a «Optimizado». No se abre la app. */
    static List<Automator.Task> onTasks(Context c, java.util.Map<String, String> pkgLabel) {
        Set<String> off = apagadas(c);
        List<Automator.Task> tasks = new ArrayList<>();
        for (java.util.Map.Entry<String, String> e : pkgLabel.entrySet()) {
            off.remove(e.getKey());
            tasks.add(new Automator.Task(e.getKey(), e.getValue(), Automator.OPTIMIZE));
        }
        Util.putSet(c, APAGADAS, off);
        return tasks;
    }

    static void attach(Context service) {
        ctx = service;
        h = new Handler(Looper.getMainLooper());
        rx = new BroadcastReceiver() {
            @Override public void onReceive(Context c, Intent i) {
                if (Intent.ACTION_SCREEN_OFF.equals(i.getAction())) {
                    Util.prefs(c).edit().putLong("pantalla.bloqueo", System.currentTimeMillis()).apply();
                    h.removeCallbacksAndMessages(null);
                    h.postDelayed(Vigilante::tick, 1500);
                } else if (Intent.ACTION_USER_PRESENT.equals(i.getAction())) {
                    h.removeCallbacksAndMessages(null);
                    h.postDelayed(Vigilante::tick, 1500);
                }
            }
        };
        IntentFilter f = new IntentFilter();
        f.addAction(Intent.ACTION_SCREEN_OFF);
        f.addAction(Intent.ACTION_USER_PRESENT);
        service.registerReceiver(rx, f);
        // Ajustes de Android: Android avisa en cuanto cambia uno; se vuelve a poner al momento (sin sondeo)
        obs = new android.database.ContentObserver(h) {
            @Override public void onChange(boolean self) { h.postDelayed(Vigilante::tweaks, 500); }
        };
        for (Tweaks.Def d : Tweaks.ALL)
            for (String k : d.keys) service.getContentResolver().registerContentObserver(android.provider.Settings.Global.getUriFor(k), false, obs);
        h.postDelayed(Vigilante::tick, 5000);
    }

    static void detach() {
        if (h != null) h.removeCallbacksAndMessages(null);
        try { if (rx != null && ctx != null) ctx.unregisterReceiver(rx); } catch (Exception ignored) {}
        try { if (obs != null && ctx != null) ctx.getContentResolver().unregisterContentObserver(obs); } catch (Exception ignored) {}
        obs = null;
        rx = null; ctx = null;
    }

    /** Pantalla encendida y desbloqueada. */
    private static boolean usable() {
        if (ctx == null) return false;
        PowerManager pm = (PowerManager) ctx.getSystemService(Context.POWER_SERVICE);
        KeyguardManager km = (KeyguardManager) ctx.getSystemService(Context.KEYGUARD_SERVICE);
        return pm.isInteractive() && !km.isKeyguardLocked();
    }

    private static void tick() {
        if (ctx == null) return;
        try { check(); } catch (Exception e) { Util.log(ctx, "Vigilante: error " + e); }
        try { guard(); } catch (Exception e) { Util.log(ctx, "Vigilante (ajustes): error " + e); }
        h.removeCallbacksAndMessages(null);
        h.postDelayed(Vigilante::tick, usable() ? POLL_ON : POLL_OFF);
    }

    private static void check() {
        if (!enabled(ctx) || !Util.hasUsage(ctx)) return;
        Set<String> off = apagadas(ctx);
        if (off.isEmpty()) return;
        SharedPreferences p = Util.prefs(ctx);
        long lock = p.getLong("pantalla.bloqueo", 0);
        boolean onScreen = usable();
        PackageManager pm = ctx.getPackageManager();
        ActivityManager am = (ActivityManager) ctx.getSystemService(Context.ACTIVITY_SERVICE);
        StringBuilder names = new StringBuilder();
        SharedPreferences.Editor ed = p.edit();
        for (String pkg : off) {
            String label;
            try { label = String.valueOf(pm.getApplicationLabel(pm.getApplicationInfo(pkg, 0))); } catch (Exception e) { continue; }
            if (Apps.isStopped(ctx, pkg)) continue;            // sigue detenida: nada que hacer
            // La abrió el usuario en esta sesión (con la pantalla en uso): se respeta hasta que bloquee
            if (onScreen && openedByUser(pkg, Math.max(lock, p.getLong("parada." + pkg, 0)))) continue;
            try { am.killBackgroundProcesses(pkg); } catch (Exception e) { Util.log(ctx, "Vigilante: no se pudo cerrar " + pkg + ": " + e); continue; }
            if (!p.getBoolean("despierta." + pkg, false)) {      // se anota una vez, no en cada pasada
                ed.putBoolean("despierta." + pkg, true);
                if (names.length() > 0) names.append(", ");
                names.append(label);
            }
        }
        ed.apply();
        if (names.length() > 0) record("Se encendieron solas: " + names + ". Se cierran en segundo plano cada vez que arrancan.");
    }

    private static long lastGuard;
    static final String TELE_BLOQ = "tele.bloqueadas", TELE_CERR = "tele.cerradas";

    /** El usuario volvió a habilitar (o pidió reinstalar) una app de telemetría: deja de vigilarse. */
    static void allowTele(Context c, String pkg) {
        Set<String> b = Util.set(c, TELE_BLOQ), ours = Util.set(c, TELE_CERR);
        if (!b.remove(pkg) && !ours.contains(pkg)) return;
        Util.putSet(c, TELE_BLOQ, b);
        if (ours.remove(pkg)) { Util.putSet(c, TELE_CERR, ours); Set<String> off = apagadas(c); off.remove(pkg); Util.putSet(c, APAGADAS, off); }
        Util.prefs(c).edit().remove("aviso.tele." + pkg).apply();
    }

    /** Fuerza la próxima comprobación (p. ej. justo después de «Bloquear toda»). */
    static void guardSoon() { lastGuard = 0; }

    /**
     * Como el vigilante del PC con los ajustes: comprueba (cada 30 min como mucho) que lo que se apagó
     * desde la app sigue así. Android no deja a una app volver a cambiarlo sola sin abrir Ajustes, así que
     * no se toca nada: se anota y se avisa con una notificación (una vez por cambio).
     *   - Apps inhabilitadas en «De fábrica» que vuelven a estar habilitadas (p. ej. tras una actualización del sistema).
     *   - Apps quitadas desde el PC que han vuelto (actualización del sistema).
     *   - DNS privado elegido en la app que ya no está puesto.
     */
    private static void guard() {
        long now = System.currentTimeMillis();
        if (now - lastGuard < 30 * 60_000 || !enabled(ctx)) return;
        lastGuard = now;
        SharedPreferences p = Util.prefs(ctx);
        PackageManager pm = ctx.getPackageManager();
        SharedPreferences.Editor ed = p.edit();

        // Telemetría: lo que está cortado (inhabilitado o quitado) queda vigilado. Si vuelve, el vigilante
        // la cierra en cada pasada (como las apps «Apagadas») hasta que se vuelva a inhabilitar, y avisa una vez.
        Set<String> blocked = Util.set(ctx, TELE_BLOQ), off = apagadas(ctx), ours = Util.set(ctx, TELE_CERR);
        java.util.Set<String> teleSet = new java.util.HashSet<>(java.util.Arrays.asList(Factory.TELE));
        StringBuilder tele = new StringBuilder();
        for (String pkg : Factory.TELE) {
            android.content.pm.ApplicationInfo ai;
            try { ai = pm.getApplicationInfo(pkg, PackageManager.MATCH_UNINSTALLED_PACKAGES | PackageManager.MATCH_DISABLED_COMPONENTS); } catch (Exception e) { continue; }
            boolean cut = !ai.enabled || (ai.flags & android.content.pm.ApplicationInfo.FLAG_INSTALLED) == 0;
            if (cut) {
                blocked.add(pkg);
                if (ours.remove(pkg)) off.remove(pkg);
                ed.remove("aviso.tele." + pkg);
            } else if (blocked.contains(pkg)) {
                if (!off.contains(pkg)) { off.add(pkg); ours.add(pkg); }
                if (!p.getBoolean("aviso.tele." + pkg, false)) { ed.putBoolean("aviso.tele." + pkg, true); append(tele, label(pm, pkg)); }
            }
        }
        Util.putSet(ctx, TELE_BLOQ, blocked);
        Util.putSet(ctx, TELE_CERR, ours);
        Util.putSet(ctx, APAGADAS, off);

        tweaks();

        StringBuilder back = new StringBuilder();
        for (String pkg : Util.set(ctx, "inhabilitadas")) {
            if (teleSet.contains(pkg)) continue;   // ya avisada arriba
            boolean on;
            try { on = pm.getApplicationInfo(pkg, PackageManager.MATCH_DISABLED_COMPONENTS).enabled; } catch (Exception e) { continue; }
            if (on && !p.getBoolean("aviso.hab." + pkg, false)) { ed.putBoolean("aviso.hab." + pkg, true); append(back, label(pm, pkg)); }
            if (!on) ed.remove("aviso.hab." + pkg);
        }
        StringBuilder again = new StringBuilder();
        for (String pkg : Util.set(ctx, "fabrica.quitadas")) {
            boolean present;
            try { present = (pm.getApplicationInfo(pkg, 0).flags & android.content.pm.ApplicationInfo.FLAG_INSTALLED) != 0; } catch (Exception e) { present = false; }
            if (present && !p.getBoolean("aviso.inst." + pkg, false)) { ed.putBoolean("aviso.inst." + pkg, true); append(again, label(pm, pkg)); }
            if (!present) ed.remove("aviso.inst." + pkg);
        }
        String dnsMsg = null;
        String want = p.getString("dns.elegido", null);
        if (want != null && !want.isEmpty()) {
            String mode = android.provider.Settings.Global.getString(ctx.getContentResolver(), "private_dns_mode");
            String host = android.provider.Settings.Global.getString(ctx.getContentResolver(), "private_dns_specifier");
            boolean ok = "hostname".equals(mode) && want.equalsIgnoreCase(host);
            if (!ok && !p.getBoolean("aviso.dns", false)) { ed.putBoolean("aviso.dns", true); dnsMsg = "El DNS privado ya no es " + want + "."; }
            if (ok) ed.remove("aviso.dns");
        }
        ed.apply();
        StringBuilder msg = new StringBuilder();
        if (tele.length() > 0) msg.append("Volvió la telemetría: ").append(tele).append(". El vigilante la cierra cada vez que arranca; para inhabilitarla otra vez: Sistema → Telemetría → «Bloquear toda». ");
        if (back.length() > 0) msg.append("Se volvieron a habilitar: ").append(back).append(". Inhabilítalas de nuevo en Sistema → De fábrica. ");
        if (again.length() > 0) msg.append("Volvieron tras una actualización: ").append(again).append(". Quítalas de nuevo desde el PC. ");
        if (dnsMsg != null) msg.append(dnsMsg).append(" Vuelve a elegirlo en Sistema → Telemetría.");
        if (msg.length() == 0) return;
        record(msg.toString().trim());
        notifyUser(msg.toString().trim());
    }

    /** Ajustes de Android aplicados desde la app: se vuelven a poner si algo los deshizo (como en el PC). */
    private static void tweaks() {
        if (ctx == null || !enabled(ctx)) return;
        try {
            List<String> fixed = Tweaks.guard(ctx);
            if (!fixed.isEmpty()) record("Se había deshecho y se volvió a poner: " + android.text.TextUtils.join(", ", fixed) + ".");
        } catch (Exception e) { Util.log(ctx, "Vigilante (ajustes): error " + e); }
    }

    private static void append(StringBuilder b, String s) { if (b.length() > 0) b.append(", "); b.append(s); }

    private static String label(PackageManager pm, String pkg) {
        try { return String.valueOf(pm.getApplicationLabel(pm.getApplicationInfo(pkg, PackageManager.MATCH_DISABLED_COMPONENTS))); } catch (Exception e) { return pkg; }
    }

    private static void notifyUser(String text) {
        if (!Util.hasNotifications(ctx)) return;
        Util.channel(ctx);
        android.app.PendingIntent pi = android.app.PendingIntent.getActivity(ctx, 2, new Intent(ctx, MainActivity.class), android.app.PendingIntent.FLAG_IMMUTABLE);
        android.app.Notification n = new android.app.Notification.Builder(ctx, "vigilante")
                .setSmallIcon(R.drawable.ic_notif).setContentTitle("Afinador Móvil · algo se ha deshecho")
                .setContentText(text).setStyle(new android.app.Notification.BigTextStyle().bigText(text))
                .setContentIntent(pi).setAutoCancel(true).build();
        ((android.app.NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE)).notify(3, n);
    }

    /** ¿El usuario abrió la app (pasó a primer plano) desde «since»? */
    private static boolean openedByUser(String pkg, long since) {
        UsageStatsManager usm = (UsageStatsManager) ctx.getSystemService(Context.USAGE_STATS_SERVICE);
        UsageEvents ev = usm.queryEvents(since, System.currentTimeMillis());
        UsageEvents.Event e = new UsageEvents.Event();
        while (ev.hasNextEvent()) {
            ev.getNextEvent(e);
            if (pkg.equals(e.getPackageName()) && e.getEventType() == UsageEvents.Event.ACTIVITY_RESUMED) return true;
        }
        return false;
    }

    /** Historial propio del vigilante (se muestra en Apps). */
    static synchronized void record(String msg) { if (ctx != null) record(ctx, msg); }

    static synchronized void record(Context c, String msg) {
        Util.log(c, "Vigilante: " + msg);
        try (FileWriter w = new FileWriter(new File(c.getFilesDir(), "vigilante.txt"), true)) {
            w.write(System.currentTimeMillis() + "|" + msg + "\n");
        } catch (Exception ignored) {}
    }

    static List<String[]> recent(Context c, int max) {
        List<String[]> out = new ArrayList<>();
        File f = new File(c.getFilesDir(), "vigilante.txt");
        if (!f.exists()) return out;
        try (java.io.BufferedReader r = new java.io.BufferedReader(new java.io.FileReader(f))) {
            String l;
            while ((l = r.readLine()) != null) { String[] s = l.split("\\|", 2); if (s.length == 2) out.add(0, s); }
        } catch (Exception ignored) {}
        return out.size() > max ? out.subList(0, max) : out;
    }
}
