package com.afinador.movil;

import android.app.ActivityManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.BatteryManager;
import android.os.StatFs;
import android.os.SystemClock;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.List;

/** Estado del teléfono: almacenamiento, memoria, batería, caché de apps y resumen de limpieza. */
public class HomeScreen implements MainActivity.Screen {
    private final MainActivity a;
    private long appsCache = -1, appsTotal = -1;
    private boolean loading;

    HomeScreen(MainActivity a) { this.a = a; }

    @Override public void onResume() { a.refresh(); }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);

        // Almacenamiento y memoria
        StatFs fs = new StatFs(Util.root().getAbsolutePath());
        long total = fs.getTotalBytes(), free = fs.getAvailableBytes(), used = total - free;
        ActivityManager am = (ActivityManager) a.getSystemService(Context.ACTIVITY_SERVICE);
        ActivityManager.MemoryInfo mi = new ActivityManager.MemoryInfo();
        am.getMemoryInfo(mi);
        Intent bat = a.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        int level = bat == null ? -1 : bat.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) * 100 / Math.max(1, bat.getIntExtra(BatteryManager.EXTRA_SCALE, 100));

        LinearLayout r1 = Ui.row(a);
        r1.setGravity(android.view.Gravity.TOP);
        r1.addView(kpiCard("Almacenamiento", Util.size(free) + " libres", "de " + Util.size(total) + " · usado " + Math.round(used * 100.0 / total) + " %",
                used / (double) total, used > total * 0.85 ? Ui.DANGER : Ui.ACCENT), Ui.cardWeight(a));
        r1.addView(Ui.hgap(a, 10));
        long ramUsed = mi.totalMem - mi.availMem;
        r1.addView(kpiCard("Memoria RAM", Util.size(mi.availMem) + " libres", "de " + Util.size(mi.totalMem) + (mi.lowMemory ? " · memoria baja" : ""),
                ramUsed / (double) mi.totalMem, Ui.ACCENT_TEXT), Ui.cardWeight(a));
        v.addView(r1);

        LinearLayout r2 = Ui.row(a);
        r2.setGravity(android.view.Gravity.TOP);
        int batColor = level < 0 ? Ui.SUB : level <= 20 ? Ui.DANGER : level <= 40 ? Ui.AMBER : Ui.GREEN;
        r2.addView(kpiCard("Batería", level < 0 ? "—" : level + " %", batteryState(bat), level / 100.0, batColor), Ui.cardWeight(a));
        r2.addView(Ui.hgap(a, 10));
        String cacheTxt = !Util.hasUsage(a) ? "Sin permiso" : appsCache < 0 ? (loading ? "Calculando…" : "—") : Util.size(appsCache);
        r2.addView(kpiCard("Caché de apps", cacheTxt, appsTotal > 0 ? "las apps ocupan " + Util.size(appsTotal) : "se puede borrar app por app",
                appsTotal > 0 ? appsCache / (double) Math.max(1, appsTotal) : 0, Ui.AMBER), Ui.cardWeight(a));
        v.addView(r2);
        if (appsCache < 0 && !loading && Util.hasUsage(a)) loadApps();

        // Acciones rápidas
        LinearLayout act = Ui.card(a, Ui.ACCENT);
        act.addView(Ui.label(a, "Limpieza", Ui.ACCENT_TEXT));
        act.addView(Ui.gap(a, 6));
        long last = Util.prefs(a).getLong("ultima.limpieza", 0);
        act.addView(Ui.body(a, last == 0 ? "Aún no has limpiado con Afinador Móvil."
                : "Última limpieza: " + Util.date(last) + " · " + Util.size(Util.prefs(a).getLong("ultima.bytes", 0)) + " liberados."));
        boolean autoOn = Util.prefs(a).getBoolean("auto.activa", false);
        act.addView(Ui.sub(a, autoOn ? "Limpieza automática activada: cada " + Util.prefs(a).getInt("auto.dias", 7) + " días"
                + (Util.prefs(a).getInt("auto.demora", 0) > 0 ? ", conservando la última semana." : ".") : "Limpieza automática desactivada."));
        act.addView(Ui.buttons(a,
                Ui.primary(a, "Analizar basura", x -> { a.show("basura"); a.junk.scan(); }),
                Ui.ghost(a, "Borrar caché", x -> { a.show("apps"); a.apps.sortByCache(); })));
        act.addView(Ui.buttons(a,
                Ui.ghost(a, "Analizar fotos", x -> { a.show("fotos"); a.photos.scan(); }),
                Ui.ghost(a, "Apps que no usas", x -> { a.show("apps"); a.apps.showUnused(); })));
        v.addView(act);

        // Telemetría
        int[] tn = Factory.teleCount(a);
        if (tn[1] > 0) {
            boolean allOff = tn[0] == tn[1];
            LinearLayout tc = Ui.card(a, allOff ? Ui.GREEN : Ui.DANGER);
            tc.addView(Ui.label(a, "Telemetría", allOff ? Ui.GREEN_TEXT : Ui.DANGER));
            tc.addView(Ui.gap(a, 6));
            tc.addView(Ui.body(a, tn[0] + " de " + tn[1] + " fuentes cortadas"));
            tc.addView(Ui.sub(a, allOff ? "Nada de Sony, Google o Meta envía datos de uso desde las apps del sistema." : "Apps y ajustes que envían a Sony, Google o Meta datos de uso y fallos."));
            tc.addView(Ui.buttons(a, Ui.primary(a, "Ver telemetría", x -> { a.sistema.openTelemetry(); a.show("sistema"); })));
            v.addView(tc);
        }

        // Batería en detalle
        if (bat != null) v.addView(batteryCard(bat));

        // Permisos que faltan
        if (!Util.hasAllFiles()) v.addView(a.permCard("Acceso a todos los archivos",
                "Para buscar y borrar lo que sobra, también entre tus fotos.", a::askAllFiles));
        if (!Util.hasUsage(a)) v.addView(a.permCard("Acceso a los datos de uso",
                "Para saber cuánto ocupa cada app, cuándo la abriste y cuántos datos gastó.", a::askUsage));
        if (!Util.hasAccessibility(a) && !Util.protegido(a)) v.addView(a.permCard("Servicio de accesibilidad",
                "Android no deja que una app borre la caché de otra ni la detenga. Con este servicio, Afinador Móvil pulsa por ti «Borrar caché», «Forzar la detención» o «Restringida» en Ajustes. Solo actúa cuando tú lo pides.", a::askAccessibility));

        LinearLayout up = Ui.card(a, 0);
        up.addView(Ui.sub(a, "Encendido desde hace " + Util.duration(SystemClock.elapsedRealtime()) + " · " + android.os.Build.MANUFACTURER + " " + android.os.Build.MODEL + " · Android " + android.os.Build.VERSION.RELEASE));
        v.addView(up);
        return v;
    }

    private void loadApps() {
        loading = true;
        a.bg(() -> {
            List<Apps.App> l = Apps.load(a, false, null);
            long c = 0, t = 0;
            for (Apps.App x : l) { c += x.cacheBytes; t += x.total(); }
            final long fc = c, ft = t;
            a.ui(() -> { appsCache = fc; appsTotal = ft; loading = false; if ("inicio".equals(a.current())) a.refresh(); });
        });
    }

    public void invalidate() { appsCache = -1; appsTotal = -1; }

    private LinearLayout kpiCard(String label, String value, String sub, double frac, int color) {
        LinearLayout c = Ui.card(a, color);
        c.addView(Ui.label(a, label, Ui.SUB));
        c.addView(Ui.gap(a, 4));
        TextView k = Ui.kpi(a, value, color == Ui.AMBER && !Ui.dark ? Ui.WARN : color);
        k.setTextSize(20);
        c.addView(k);
        c.addView(Ui.bar(a, frac, color));
        c.addView(Ui.sub(a, sub));
        return c;
    }

    private String batteryState(Intent b) {
        if (b == null) return "";
        int st = b.getIntExtra(BatteryManager.EXTRA_STATUS, 0);
        int plug = b.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0);
        String s = st == BatteryManager.BATTERY_STATUS_CHARGING ? "Cargando" : st == BatteryManager.BATTERY_STATUS_FULL ? "Completa" : "Descargando";
        if (plug == BatteryManager.BATTERY_PLUGGED_AC) s += " (cargador)";
        else if (plug == BatteryManager.BATTERY_PLUGGED_USB) s += " (USB)";
        else if (plug == BatteryManager.BATTERY_PLUGGED_WIRELESS) s += " (inalámbrica)";
        return s;
    }

    private View batteryCard(Intent b) {
        LinearLayout c = Ui.card(a, Ui.GREEN);
        c.addView(Ui.label(a, "Salud de la batería", Ui.SUB));
        c.addView(Ui.gap(a, 6));
        int health = b.getIntExtra(BatteryManager.EXTRA_HEALTH, 0);
        String hs; int hc;
        switch (health) {
            case BatteryManager.BATTERY_HEALTH_GOOD: hs = "Buena"; hc = Ui.GREEN_TEXT; break;
            case BatteryManager.BATTERY_HEALTH_OVERHEAT: hs = "Sobrecalentada"; hc = Ui.DANGER; break;
            case BatteryManager.BATTERY_HEALTH_DEAD: hs = "Agotada"; hc = Ui.DANGER; break;
            case BatteryManager.BATTERY_HEALTH_OVER_VOLTAGE: hs = "Sobretensión"; hc = Ui.DANGER; break;
            case BatteryManager.BATTERY_HEALTH_COLD: hs = "Fría"; hc = Ui.WARN; break;
            default: hs = "Desconocida"; hc = Ui.SUB;
        }
        double temp = b.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) / 10.0;
        double volt = b.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0) / 1000.0;
        BatteryManager bm = (BatteryManager) a.getSystemService(Context.BATTERY_SERVICE);
        long chargeUah = bm.getLongProperty(BatteryManager.BATTERY_PROPERTY_CHARGE_COUNTER);
        long nowUa = bm.getLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW);
        c.addView(pair("Estado", hs, hc));
        c.addView(pair("Temperatura", String.format(Util.ES, "%.1f °C", temp), temp >= 45 ? Ui.DANGER : temp >= 40 ? Ui.WARN : Ui.TEXT));
        c.addView(pair("Voltaje", String.format(Util.ES, "%.2f V", volt), Ui.TEXT));
        if (chargeUah > 0 && chargeUah != Long.MIN_VALUE) c.addView(pair("Carga actual", (chargeUah / 1000) + " mAh", Ui.TEXT));
        if (nowUa != 0 && nowUa != Long.MIN_VALUE) {
            long ma = Math.abs(nowUa) > 20000 ? nowUa / 1000 : nowUa;   // algunos fabricantes informan en mA
            c.addView(pair("Corriente", ma + " mA", Ui.TEXT));
        }
        String tech = b.getStringExtra(BatteryManager.EXTRA_TECHNOLOGY);
        if (tech != null) c.addView(pair("Tecnología", tech, Ui.TEXT));
        return c;
    }

    private View pair(String k, String val, int color) {
        LinearLayout r = Ui.row(a);
        r.setPadding(0, Ui.dp(a, 3), 0, Ui.dp(a, 3));
        r.addView(Ui.text(a, k, 13.5f, Ui.SUB, false), Ui.weight(1));
        r.addView(Ui.text(a, val, 13.5f, color, true));
        return r;
    }
}
