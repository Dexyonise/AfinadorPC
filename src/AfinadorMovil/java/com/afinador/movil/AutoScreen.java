package com.afinador.movil;

import android.content.SharedPreferences;
import android.view.View;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Limpieza automática (frecuencia, demora, categorías, aviso) e historial de limpiezas. */
public class AutoScreen implements MainActivity.Screen {
    private final MainActivity a;
    private boolean working;
    private String result;
    private final TextView status;

    AutoScreen(MainActivity a) { this.a = a; status = Ui.sub(a, ""); }

    /** La limpieza automática puede ejecutarse con la app abierta: al volver, mostrar el historial al día. */
    @Override public void onResume() { if (!working && "auto".equals(a.current())) a.refresh(); }

    @Override
    public View build() {
        SharedPreferences p = Util.prefs(a);
        LinearLayout v = Ui.col(a);
        boolean on = p.getBoolean("auto.activa", false);

        LinearLayout c = Ui.card(a, on ? Ui.GREEN : Ui.ACCENT);
        c.addView(Ui.label(a, "Limpieza automática", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        boolean sched = AutoCleanJob.scheduled(a);
        c.addView(Ui.text(a, on ? (sched ? "Activada" : "Activada, pero sin programar: pulsa «Guardar»") : "Desactivada", 18, on ? Ui.GREEN_TEXT : Ui.TEXT, true));
        c.addView(Ui.sub(a, "Android la lanza cuando toca, sin dejar nada abierto en segundo plano. Si el teléfono está apagado o con la batería baja, espera al siguiente momento posible."));
        if (!Util.hasAllFiles()) c.addView(Ui.text(a, "Necesita el acceso a todos los archivos.", 13, Ui.DANGER, true));
        c.addView(Ui.buttons(a,
                on ? Ui.ghost(a, "Desactivar", x -> { p.edit().putBoolean("auto.activa", false).apply(); AutoCleanJob.schedule(a); a.refresh(); })
                   : Ui.primary(a, "Activar", x -> { p.edit().putBoolean("auto.activa", true).apply(); AutoCleanJob.schedule(a); a.refresh(); }),
                Ui.ghost(a, "Limpiar ahora", x -> runNow())));
        v.addView(c);

        if (working) { status.setTextColor(Ui.SUB); v.addView(a.busyCard(status)); }
        if (result != null) {
            LinearLayout rc = Ui.card(a, Ui.GREEN);
            rc.addView(Ui.text(a, result, 14, Ui.GREEN_TEXT, true));
            v.addView(rc);
        }

        // Frecuencia
        LinearLayout fq = Ui.card(a, 0);
        fq.addView(Ui.label(a, "Frecuencia", Ui.SUB));
        fq.addView(Ui.gap(a, 6));
        Ui.FlowLayout f1 = Ui.flow(a);
        int days = p.getInt("auto.dias", 7);
        int[][] fr = {{1}, {7}, {14}, {30}};
        String[] fn = {"Diaria", "Semanal", "Quincenal", "Mensual"};
        for (int i = 0; i < fr.length; i++) { int d = fr[i][0]; f1.addView(Ui.chip(a, fn[i], days == d, x -> save(p.edit().putInt("auto.dias", d)))); }
        fq.addView(f1);
        CheckBox charging = Ui.check(a, p.getBoolean("auto.cargando", false));
        LinearLayout cr = Ui.row(a);
        cr.addView(charging);
        cr.addView(Ui.text(a, "Solo mientras se carga", 14, Ui.TEXT, false), Ui.weight(1));
        charging.setOnClickListener(x -> save(p.edit().putBoolean("auto.cargando", charging.isChecked())));
        fq.addView(cr);

        fq.addView(Ui.gap(a, 8));
        fq.addView(Ui.label(a, "Qué se borra", Ui.SUB));
        fq.addView(Ui.gap(a, 6));
        Ui.FlowLayout f2 = Ui.flow(a);
        int keep = p.getInt("auto.demora", 0) > 0 ? 7 : 0;   // los antiguos 14 y 30 días cuentan como 7
        int[] kd = {0, 7};
        String[] kn = {"Limpiar todo", "Limpiar todo, pero conservar lo de la última semana"};
        for (int i = 0; i < kd.length; i++) { int d = kd[i]; f2.addView(Ui.chip(a, kn[i], keep == d, x -> save(p.edit().putInt("auto.demora", d)))); }
        fq.addView(f2);
        fq.addView(Ui.sub(a, "Con «conservar lo de la última semana» no se borra nada modificado en los últimos 7 días; queda para la próxima vez."));

        fq.addView(Ui.gap(a, 8));
        fq.addView(Ui.label(a, "Avisar al terminar", Ui.SUB));
        fq.addView(Ui.gap(a, 6));
        Ui.FlowLayout f3 = Ui.flow(a);
        long th = p.getLong("auto.aviso", 0);
        long[] tv = {0, 10L << 20, 100L << 20, -1};
        String[] tn = {"Siempre", "Desde 10 MB", "Desde 100 MB", "Nunca"};
        for (int i = 0; i < tv.length; i++) {
            long t = tv[i];
            f3.addView(Ui.chip(a, tn[i], th == t, x -> {
                save(p.edit().putLong("auto.aviso", t));
                if (t >= 0 && !Util.hasNotifications(a)) a.askNotifications();
            }));
        }
        fq.addView(f3);
        v.addView(fq);

        // Categorías
        LinearLayout cc = Ui.card(a, 0);
        cc.addView(Ui.label(a, "Qué limpiar", Ui.SUB));
        cc.addView(Ui.gap(a, 4));
        Set<String> chosen = new HashSet<>(p.getStringSet("auto.cats", AutoCleanJob.defaultCats()));
        for (Junk.Cat k : Junk.newCats()) {
            if (!k.autoAllowed) continue;
            LinearLayout r = Ui.row(a);
            r.setPadding(0, Ui.dp(a, 4), 0, Ui.dp(a, 4));
            CheckBox cb = Ui.check(a, chosen.contains(k.id));
            cb.setOnClickListener(x -> {
                if (cb.isChecked()) chosen.add(k.id); else chosen.remove(k.id);
                save(p.edit().putStringSet("auto.cats", new HashSet<>(chosen)));
            });
            r.addView(cb);
            LinearLayout t = Ui.col(a);
            t.addView(Ui.text(a, k.title, 14, Ui.TEXT, true));
            t.addView(Ui.text(a, k.id.equals("apk") ? "Solo los APK de apps que ya están instaladas, y los dañados." : k.desc, 12, Ui.SUB, false));
            r.addView(t, Ui.weight(1));
            cc.addView(r);
        }
        cc.addView(Ui.sub(a, "Descargas, archivos grandes, duplicados y fotos nunca se borran solos: revísalos en sus secciones. La caché de las apps tampoco: Android solo deja borrarla con la pantalla encendida."));
        v.addView(cc);

        // Historial
        LinearLayout hc = Ui.card(a, Ui.ACCENT_TEXT);
        hc.addView(Ui.label(a, "Historial de limpiezas", Ui.SUB));
        hc.addView(Ui.gap(a, 4));
        List<String> h = Util.readHistory(a);
        if (h.isEmpty()) hc.addView(Ui.sub(a, "Todavía no hay limpiezas."));
        long sum = 0;
        for (String line : h) { String[] f = line.split("\\|", 4); if (f.length == 4) try { sum += Long.parseLong(f[2]); } catch (Exception ignored) {} }
        if (!h.isEmpty()) hc.addView(Ui.text(a, "Total liberado: " + Util.size(sum), 14, Ui.ACCENT_TEXT, true));
        int n = 0;
        for (String line : h) {
            if (n++ >= 30) break;
            String[] f = line.split("\\|", 4);
            if (f.length < 4) continue;
            LinearLayout r = Ui.col(a);
            r.setPadding(0, Ui.dp(a, 6), 0, Ui.dp(a, 2));
            LinearLayout top = Ui.row(a);
            top.addView(Ui.text(a, f[1] + " · " + Util.date(Long.parseLong(f[0])), 13, Ui.TEXT, true), Ui.weight(1));
            top.addView(Ui.text(a, Util.size(Long.parseLong(f[2])), 13, Ui.GREEN_TEXT, true));
            r.addView(top);
            r.addView(Ui.text(a, f[3], 12, Ui.SUB, false));
            hc.addView(r);
        }
        v.addView(hc);
        return v;
    }

    private void save(SharedPreferences.Editor e) {
        e.apply();
        if (Util.prefs(a).getBoolean("auto.activa", false)) AutoCleanJob.schedule(a);
        a.refresh();
    }

    private void runNow() {
        if (working) return;
        if (!Util.hasAllFiles()) { a.askAllFiles(); return; }
        working = true; result = null;
        status.setText("Limpiando con la selección automática…");
        a.refresh();
        a.bg(() -> {
            Junk.Result r = AutoCleanJob.run(a, false);
            a.ui(() -> {
                working = false;
                result = Util.size(r.bytes) + " liberados · " + Util.plural(r.ok, "elemento", "elementos") + (r.failed > 0 ? " · " + r.failed + " fallidos" : "");
                a.home.invalidate();
                if ("auto".equals(a.current())) a.refresh();
            });
        });
    }
}
