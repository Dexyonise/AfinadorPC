package com.afinador.movil;

import android.app.Notification;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * Limpieza automática. La programa JobScheduler (sin servicio residente): Android la lanza
 * cuando toca, con la batería no baja y, si el usuario lo pide, solo mientras carga.
 * Solo usa las categorías seguras que el usuario eligió y respeta la demora.
 */
public class AutoCleanJob extends JobService {

    public static final int JOB_ID = 177;
    private Thread worker;

    public static Set<String> defaultCats() {
        Set<String> s = new HashSet<>();
        for (Junk.Cat c : Junk.newCats()) if (c.autoDefault) s.add(c.id);
        return s;
    }

    /** Aplica la programación guardada en los ajustes (la crea, la cambia o la borra). */
    public static void schedule(Context ctx) {
        SharedPreferences p = Util.prefs(ctx);
        JobScheduler js = (JobScheduler) ctx.getSystemService(Context.JOB_SCHEDULER_SERVICE);
        if (!p.getBoolean("auto.activa", false)) { js.cancel(JOB_ID); return; }
        long days = p.getInt("auto.dias", 7);
        JobInfo job = new JobInfo.Builder(JOB_ID, new ComponentName(ctx, AutoCleanJob.class))
                .setPeriodic(days * 86400000L, 6 * 3600000L)
                .setRequiresBatteryNotLow(true)
                .setRequiresCharging(p.getBoolean("auto.cargando", false))
                .setPersisted(true)
                .build();
        js.schedule(job);
        Util.log(ctx, "Limpieza automática programada cada " + days + " días");
    }

    public static boolean scheduled(Context ctx) {
        JobScheduler js = (JobScheduler) ctx.getSystemService(Context.JOB_SCHEDULER_SERVICE);
        return js.getPendingJob(JOB_ID) != null;
    }

    @Override
    public boolean onStartJob(JobParameters params) {
        worker = new Thread(() -> {
            try { run(getApplicationContext(), true); }
            catch (Exception e) { Util.log(this, "Limpieza automática: error " + e); }
            jobFinished(params, false);
        });
        worker.start();
        return true;
    }

    @Override
    public boolean onStopJob(JobParameters params) { return false; }

    /** Ejecuta la limpieza con la selección automática. Devuelve los bytes liberados. */
    public static Junk.Result run(Context ctx, boolean notify) {
        SharedPreferences p = Util.prefs(ctx);
        if (!Util.hasAllFiles()) { Util.log(ctx, "Limpieza automática: falta el permiso de acceso a archivos"); return new Junk.Result(); }
        Set<String> chosen = new HashSet<>(p.getStringSet("auto.cats", defaultCats()));
        Junk j = new Junk(ctx, p.getInt("auto.demora", 0) > 0 ? 7 : 0);
        List<Junk.Cat> cats = j.scan(null);
        List<Junk.Cat> use = new ArrayList<>();
        StringBuilder det = new StringBuilder();
        for (Junk.Cat c : cats) {
            if (!c.autoAllowed || !chosen.contains(c.id)) { for (Junk.Item i : c.items) i.checked = false; continue; }
            // En automático solo se borra lo que la app marca por defecto (p. ej. APK ya instalados)
            use.add(c);
            if (c.selectedCount() > 0) det.append(c.title).append(": ").append(c.selectedCount()).append(". ");
        }
        Junk.Result r = Junk.delete(ctx, use, null);
        Util.log(ctx, "Limpieza automática: " + r.ok + " elementos, " + Util.size(r.bytes) + (r.failed > 0 ? ", " + r.failed + " fallidos" : ""));
        Util.history(ctx, "Automática", r.bytes, det.length() == 0 ? "Nada que limpiar" : det.toString().trim());
        long threshold = p.getLong("auto.aviso", 0);
        if (notify && threshold >= 0 && r.bytes >= threshold && Util.hasNotifications(ctx)) {
            Util.channel(ctx);
            PendingIntent pi = PendingIntent.getActivity(ctx, 0, new Intent(ctx, MainActivity.class), PendingIntent.FLAG_IMMUTABLE);
            Notification n = new Notification.Builder(ctx, "limpieza")
                    .setSmallIcon(R.drawable.ic_notif)
                    .setContentTitle("Limpieza automática terminada")
                    .setContentText(Util.size(r.bytes) + " liberados · " + Util.plural(r.ok, "elemento", "elementos"))
                    .setContentIntent(pi)
                    .setAutoCancel(true)
                    .build();
            ((NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE)).notify(1, n);
        }
        return r;
    }
}
