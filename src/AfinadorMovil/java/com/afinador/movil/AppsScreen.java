package com.afinador.movil;

import android.view.View;
import android.widget.CheckBox;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.text.Collator;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.Set;

/**
 * Todas las apps (de usuario, del sistema o ambas) con tamaño, caché, último uso, tiempo
 * de uso y datos de los últimos 7 días. Acciones en lote: borrar caché, detener,
 * restringir el segundo plano y desinstalar.
 */
public class AppsScreen implements MainActivity.Screen {
    private final MainActivity a;
    private List<Apps.App> apps;
    private boolean loading;
    private final TextView status;
    private String filter = "usuario";   // usuario | sistema | todas
    private boolean unused, onlyOff;
    private String sort = "tamano";      // tamano | cache | uso | tiempo | datos | nombre
    private String result;
    private int shown = 80;
    private boolean toTop;

    AppsScreen(MainActivity a) { this.a = a; status = Ui.sub(a, ""); }

    private long cacheBefore = -1;       // caché total antes del aviso de Android

    @Override public void onResume() {
        List<String[]> pc = Factory.consumeResults(a);
        if (!pc.isEmpty()) {
            StringBuilder sb = new StringBuilder("Desde el PC:");
            for (String[] s : pc) sb.append("\n").append("ok".equals(s[3]) ? "✓ " : "✗ ").append(Factory.doneName(s[1])).append(": ").append(s[2]);
            result = sb.toString();
            a.refresh();
        }
        reloadIfIdle();
    }

    private void reloadIfIdle() { if (apps != null && !loading && !Automator.busy()) reload(); }

    public void sortByCache() { sort = "cache"; filter = "todas"; unused = false; a.refresh(); }
    public void showUnused() { sort = "uso"; filter = "usuario"; unused = true; a.refresh(); }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);
        if (!Util.hasUsage(a)) v.addView(a.permCard("Acceso a los datos de uso",
                "Sin él la lista sale sin tamaños, sin caché y sin fechas de uso.", a::askUsage));
        if (apps == null) {
            if (!loading) reload();
            status.setTextColor(Ui.SUB);
            status.setText("Leyendo apps instaladas…");
            v.addView(a.busyCard(status));
            return v;
        }

        List<Apps.App> list = visible();
        int selN = 0; long selCache = 0;
        for (Apps.App x : apps) if (x.checked) { selN++; selCache += x.cacheBytes; }

        // Resultado de la última tarea
        if (result != null) {
            LinearLayout rc = Ui.card(a, Ui.GREEN);
            rc.addView(Ui.label(a, "Resultado", Ui.GREEN_TEXT));
            rc.addView(Ui.gap(a, 4));
            rc.addView(Ui.text(a, result, 13, Ui.TEXT, false));
            rc.addView(Ui.buttons(a, Ui.ghost(a, "Cerrar", x -> { result = null; a.refresh(); })));
            v.addView(rc);
        }

        v.addView(vigilanteCard());

        // Filtros y orden
        LinearLayout fc = Ui.card(a, Ui.ACCENT);
        fc.addView(Ui.label(a, "Mostrar", Ui.SUB));
        fc.addView(Ui.gap(a, 6));
        Ui.FlowLayout f1 = Ui.flow(a);
        f1.addView(Ui.chip(a, "De usuario", filter.equals("usuario"), x -> { filter = "usuario"; a.refresh(); }));
        f1.addView(Ui.chip(a, "Del sistema", filter.equals("sistema"), x -> { filter = "sistema"; a.refresh(); }));
        f1.addView(Ui.chip(a, "Todas", filter.equals("todas"), x -> { filter = "todas"; a.refresh(); }));
        f1.addView(Ui.chip(a, "Sin abrir en 30 días", unused, x -> { unused = !unused; a.refresh(); }));
        f1.addView(Ui.chip(a, "Apagadas", onlyOff, x -> { onlyOff = !onlyOff; a.refresh(); }));
        fc.addView(f1);
        fc.addView(Ui.gap(a, 4));
        fc.addView(Ui.label(a, "Ordenar por", Ui.SUB));
        fc.addView(Ui.gap(a, 6));
        Ui.FlowLayout f2 = Ui.flow(a);
        String[][] sorts = {{"tamano", "Tamaño"}, {"cache", "Caché"}, {"uso", "Último uso"}, {"tiempo", "Uso 7 días"}, {"datos", "Datos 7 días"}, {"nombre", "Nombre"}};
        for (String[] s : sorts) f2.addView(Ui.chip(a, s[1], sort.equals(s[0]), x -> { sort = s[0]; a.refresh(); }));
        fc.addView(f2);
        v.addView(fc);

        // Acciones
        LinearLayout ac = Ui.card(a, Ui.ACCENT_TEXT);
        LinearLayout ar = Ui.row(a);
        CheckBox all = Ui.check(a, !list.isEmpty() && allChecked(list));
        all.setOnClickListener(x -> { for (Apps.App ap : list) ap.checked = all.isChecked(); a.refresh(); });
        ar.addView(all);
        ar.addView(Ui.text(a, list.size() + " apps visibles · " + selN + " seleccionadas" + (selCache > 0 ? " · caché " + Util.size(selCache) : ""), 13.5f, Ui.TEXT, true), Ui.weight(1));
        ac.addView(ar);
        if (Util.modoPc(a)) {
            ac.addView(Ui.sub(a, "Protección Avanzada encendida: las acciones con «(PC)» se apuntan en una lista y se aplican por cable, sin apagar la protección."));
            ac.addView(Ui.buttons(a, Ui.ghost(a, "Borrar caché de todas las apps", x -> clearAll())));
        } else if (!Util.hasAccessibility(a)) ac.addView(Ui.sub(a, "Borrar caché, Detener y Restringir necesitan el servicio de accesibilidad (Ajustes → Permisos)."));
        ac.addView(Ui.sub(a, selN == 0 ? "Toca las apps para seleccionarlas; las acciones aparecen abajo. Mantén pulsada una app para abrir su ficha en Ajustes."
                : "Las acciones están en la barra de abajo."));
        v.addView(ac);

        // Lista
        int n = 0;
        for (Apps.App ap : list) {
            if (n++ >= shown) break;
            v.addView(appRow(ap));
        }
        if (list.size() > shown) v.addView(Ui.buttons(a, Ui.ghost(a, "Mostrar más (" + (list.size() - shown) + " restantes)", x -> { shown += 150; a.refresh(); })));
        return v;
    }

    @Override
    public View dock() {
        if (apps == null) return null;
        int selN = 0; long selCache = 0;
        for (Apps.App x : visible()) if (x.checked) { selN++; selCache += x.cacheBytes; }
        if (selN == 0) return null;
        LinearLayout d = Ui.col(a);
        TextView t = Ui.text(a, Util.plural(selN, "app seleccionada", "apps seleccionadas") + (selCache > 0 ? " · caché " + Util.size(selCache) : ""), 13, Ui.TEXT, true);
        t.setPadding(0, Ui.dp(a, 8), 0, 0);
        d.addView(t);
        boolean acc = Util.hasAccessibility(a);
        final int fsel = selN;
        final boolean pc = Util.modoPc(a);
        final String sf = pc ? " (PC)" : "";
        TextView bCache = Ui.primary(a, pc ? "Caché (todas)" : "Borrar caché", x -> run(Automator.CACHE));
        TextView bStop = Ui.ghost(a, "Detener" + sf, x -> a.confirm("Detener " + Util.plural(fsel, "app", "apps"),
                "Se cierran del todo y no vuelven a funcionar hasta que las abras. Mientras tanto pueden no avisarte de nada.",
                "Detener", false, () -> run(Automator.STOP)));
        TextView bRes = Ui.ghost(a, "Restringir" + sf, x -> a.confirm("Restringir " + Util.plural(fsel, "app", "apps"),
                "Android no las dejará trabajar mientras no las uses (batería en «Restringida»). Sus avisos pueden llegar tarde. Para volver atrás, pulsa «Optimizar».",
                "Restringir", false, () -> run(Automator.RESTRICT)));
        TextView bOpt = Ui.ghost(a, "Optimizar" + sf, x -> run(Automator.OPTIMIZE));
        TextView bDel = Ui.danger(a, "Desinstalar", x -> uninstall());
        TextView bNone = Ui.ghost(a, "Quitar selección", x -> { for (Apps.App ap : apps) ap.checked = false; a.refresh(); });
        TextView bOff = Ui.primary(a, "Apagar" + sf, x -> a.confirm("Apagar " + Util.plural(fsel, "app", "apps"),
                (pc ? "Se detienen y Android no las deja trabajar en segundo plano hasta que pulses «Encender». Si las abres, funcionan mientras las usas."
                        : "Se detienen y su batería pasa a «Restringida». El vigilante las vuelve a apagar si se encienden solas. "
                        + "Si las abres tú, las respeta hasta que bloquees la pantalla.") + "\n\nMientras estén apagadas pueden no llegar sus notificaciones.",
                "Apagar", false, this::turnOff));
        TextView bOn = Ui.ghost(a, "Encender" + sf, x -> turnOn());
        for (TextView b : new TextView[]{bCache, bStop, bRes, bOpt, bOff, bOn}) { b.setEnabled(acc || pc); compact(b); }
        compact(bDel); compact(bNone);
        // Apps de fábrica: Android solo deja quitarlas desde el PC (adb); «Desinstalar» solo quitaría sus actualizaciones
        boolean anySys = false, allSys = true;
        for (Apps.App x : selected()) { if (x.system) anySys = true; else allSys = false; }
        TextView bPc = Ui.danger(a, "Desinstalar (PC)", x -> queuePc());
        compact(bPc);
        LinearLayout r0 = Ui.buttons(a, bOff, bOn, bCache);
        LinearLayout r1 = Ui.buttons(a, bStop, bRes, bOpt);
        LinearLayout r2 = !anySys ? Ui.buttons(a, bDel, bNone) : allSys ? Ui.buttons(a, bPc, bNone) : Ui.buttons(a, bDel, bPc, bNone);
        for (LinearLayout r : new LinearLayout[]{r0, r1, r2}) ((LinearLayout.LayoutParams) r.getLayoutParams()).topMargin = Ui.dp(a, 6);
        d.addView(r0); d.addView(r1); d.addView(r2);
        return d;
    }

    private void compact(TextView b) {
        b.setTextSize(11.5f);
        b.setMinHeight(Ui.dp(a, 40));
        b.setPadding(Ui.dp(a, 4), Ui.dp(a, 8), Ui.dp(a, 4), Ui.dp(a, 8));
    }

    private static boolean allChecked(List<Apps.App> l) { for (Apps.App x : l) if (!x.checked) return false; return true; }

    private List<Apps.App> visible() {
        List<Apps.App> l = new ArrayList<>();
        long limit = System.currentTimeMillis() - 30L * 86400000L;
        Set<String> off = Vigilante.apagadas(a);
        for (Apps.App x : apps) {
            if (filter.equals("usuario") && x.system) continue;
            if (filter.equals("sistema") && !x.system) continue;
            if (unused && x.lastUsed > limit) continue;
            if (onlyOff && !off.contains(x.pkg)) continue;
            l.add(x);
        }
        Collator col = Collator.getInstance(Util.ES);
        Comparator<Apps.App> cmp;
        switch (sort) {
            case "cache": cmp = (p, q) -> Long.compare(q.cacheBytes, p.cacheBytes); break;
            case "uso": cmp = (p, q) -> Long.compare(p.lastUsed, q.lastUsed); break;   // las menos usadas primero
            case "tiempo": cmp = (p, q) -> Long.compare(q.fgTime7d, p.fgTime7d); break;
            case "datos": cmp = (p, q) -> Long.compare(q.data7d, p.data7d); break;
            case "nombre": cmp = (p, q) -> col.compare(p.label, q.label); break;
            default: cmp = (p, q) -> Long.compare(q.total(), p.total());
        }
        Collections.sort(l, cmp);
        return l;
    }

    private View appRow(Apps.App ap) {
        LinearLayout card = Ui.card(a, 0);
        card.setPadding(Ui.dp(a, 10), Ui.dp(a, 10), Ui.dp(a, 12), Ui.dp(a, 10));
        ((LinearLayout.LayoutParams) card.getLayoutParams()).bottomMargin = Ui.dp(a, 6);
        LinearLayout r = Ui.row(a);
        CheckBox cb = Ui.check(a, ap.checked);
        cb.setOnClickListener(x -> { ap.checked = cb.isChecked(); a.refresh(); });
        r.addView(cb);
        if (ap.icon != null) {
            ImageView iv = new ImageView(a);
            iv.setImageDrawable(ap.icon);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(Ui.dp(a, 36), Ui.dp(a, 36));
            lp.rightMargin = Ui.dp(a, 10);
            r.addView(iv, lp);
        }
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, ap.label, 14.5f, Ui.ACCENT_TEXT, true));
        t.addView(Ui.text(a, ap.pkg, 11, Ui.FAINT, false));
        StringBuilder sb = new StringBuilder();
        if (ap.total() > 0) sb.append(Util.size(ap.total())).append(" (caché ").append(Util.size(ap.cacheBytes)).append(")");
        if (Util.hasUsage(a)) {
            if (sb.length() > 0) sb.append(" · ");
            sb.append(ap.lastUsed > 0 ? "usada " + Util.ago(ap.lastUsed) : "sin uso registrado");
            if (ap.fgTime7d > 0) sb.append(" · ").append(Util.duration(ap.fgTime7d)).append(" en 7 días");
            if (ap.data7d > 0) sb.append(" · ").append(Util.size(ap.data7d)).append(" de datos");
        }
        t.addView(Ui.text(a, sb.toString(), 12.5f, Ui.TEXT2, false));
        Ui.FlowLayout badges = Ui.flow(a);
        Set<String> restricted = Util.set(a, "restringidas");
        if (ap.system) badges.addView(badge("Sistema", Ui.SUB));
        if (!ap.enabled) badges.addView(badge("Desactivada", Ui.WARN));
        if (ap.stopped) badges.addView(badge("Detenida", Ui.GREEN_TEXT));
        else badges.addView(badge("Puede ejecutarse", Ui.ACCENT_TEXT));
        String[] pend = Factory.queue(a).get(ap.pkg);
        if (pend != null) badges.addView(badge(Factory.pending(pend[0]), Ui.WARN));
        if (Vigilante.apagadas(a).contains(ap.pkg)) badges.addView(badge(Util.modoPc(a) ? "Apagada" : "Apagada · vigilada", Ui.DANGER));
        else if (restricted.contains(ap.pkg)) badges.addView(badge("Restringida", Ui.ACCENT_TEXT));
        if (ap.unrestricted) badges.addView(badge("Batería sin restricciones", Ui.WARN));
        if (badges.getChildCount() > 0) { t.addView(Ui.gap(a, 4)); t.addView(badges); }
        r.addView(t, Ui.weight(1));
        card.addView(r);
        card.setOnClickListener(x -> { ap.checked = !ap.checked; a.refresh(); });
        card.setOnLongClickListener(x -> { a.openAppInfo(ap.pkg); return true; });
        return card;
    }

    private View badge(String s, int color) {
        TextView b = Ui.badge(a, s, color);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-2, -2);
        lp.rightMargin = Ui.dp(a, 4); lp.bottomMargin = Ui.dp(a, 4);
        b.setLayoutParams(lp);
        return b;
    }

    private void reload() {
        loading = true;
        a.bg(() -> {
            List<Apps.App> l = Apps.load(a, true, msg -> a.ui(() -> status.setText(msg)));
            a.ui(() -> {
                // conservar la selección
                if (apps != null) {
                    java.util.Set<String> sel = new java.util.HashSet<>();
                    for (Apps.App x : apps) if (x.checked) sel.add(x.pkg);
                    for (Apps.App x : l) x.checked = sel.contains(x.pkg);
                }
                apps = l; loading = false;
                if (cacheBefore >= 0) {
                    long now = 0;
                    for (Apps.App x : l) now += x.cacheBytes;
                    long freed = Math.max(0, cacheBefore - now);
                    cacheBefore = -1;
                    if (!a.cacheAccepted) freed = 0;   // la caché varía sola: sin aceptar el aviso no se cuenta nada
                    result = !a.cacheAccepted ? "Cancelado: no se borró la caché." : "Caché de todas las apps: liberados " + Util.size(freed) + ".";
                    Util.log(a, "Aviso de Android para la caché: " + result);
                    if (freed > 0) { Util.history(a, "Caché de apps", freed, "todas"); a.home.invalidate(); }
                    toTop = true;
                }
                if ("apps".equals(a.current())) { a.refresh(); if (toTop) { toTop = false; a.scrollTop(); } }
            });
        });
    }

    private List<Apps.App> selected() {
        List<Apps.App> l = new ArrayList<>();
        for (Apps.App x : visible()) if (x.checked) l.add(x);
        return l;
    }

    /** Aviso de Android que borra la caché de todas; al volver, reload() calcula lo liberado. */
    private void clearAll() {
        long sum = 0;
        for (Apps.App x : apps) sum += x.cacheBytes;
        if (a.clearAllCache()) cacheBefore = sum;
        else a.toast("Android no abrió el aviso (hace falta el acceso a todos los archivos)");
    }

    private void toPc(String action) {
        result = Factory.enqueue(a, action, selMap());
        for (Apps.App x : apps) x.checked = false;
        a.refresh();
        a.scrollTop();
    }

    private void run(int action) {
        if (Util.modoPc(a)) {
            if (action == Automator.CACHE) clearAll();
            else toPc(Automator.name(action));   // detener | restringir | optimizar
            return;
        }
        if (!Automator.ready()) { a.askAccessibility(); return; }
        List<Automator.Task> tasks = new ArrayList<>();
        for (Apps.App x : selected()) {
            if (action == Automator.CACHE && x.cacheBytes == 0 && Util.hasUsage(a)) continue;
            tasks.add(new Automator.Task(x.pkg, x.label, action));
        }
        if (tasks.isEmpty()) { a.toast(action == Automator.CACHE ? "Las apps seleccionadas no tienen caché" : "No hay apps seleccionadas"); return; }
        boolean ok = Automator.start(tasks, new Automator.Listener() {
            @Override public void onProgress(int i, int total, Automator.Task t) {}
            @Override public void onDone(List<Automator.Task> list, boolean cancelled) {
                a.ui(() -> {
                    int good = 0; long freed = 0;
                    StringBuilder fail = new StringBuilder();
                    for (Automator.Task t : list) {
                        if (t.result.isEmpty()) continue;   // no llegó a procesarse (cancelado)
                        if (t.ok) { good++; freed += t.freed; }
                        else fail.append("\n· ").append(t.label).append(": ").append(t.result);
                    }
                    String what = Automator.name(action);
                    result = (cancelled ? "Cancelado. " : "") + cap(what) + ": " + good + " de " + list.size() + " apps."
                            + (action == Automator.CACHE ? " Liberado: " + Util.size(freed) + "." : "")
                            + (fail.length() > 0 ? "\nNo se pudo:" + fail : "");
                    if (action == Automator.CACHE && freed > 0) Util.history(a, "Caché de apps", freed, good + " apps");
                    for (Apps.App x : apps) x.checked = false;
                    a.home.invalidate();
                    toTop = true;
                    reload();
                });
            }
        });
        if (!ok) a.toast(Automator.busy() ? "Ya hay una tarea en curso" : "El servicio de accesibilidad no está listo");
    }

    private View vigilanteCard() {
        Set<String> off = Vigilante.apagadas(a);
        boolean on = Vigilante.enabled(a);
        LinearLayout c = Ui.card(a, off.isEmpty() ? 0 : (on ? Ui.DANGER : Ui.AMBER));
        c.addView(Ui.label(a, "Vigilante", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.text(a, off.isEmpty() ? "Ninguna app apagada" : Util.plural(off.size(), "app apagada", "apps apagadas") + (Util.modoPc(a) ? "" : on ? " · vigilante activo" : " · vigilante en pausa"),
                15, off.isEmpty() ? Ui.TEXT : (on ? Ui.DANGER : Ui.WARN), true));
        c.addView(Ui.sub(a, Util.modoPc(a) ? "Con la Protección Avanzada el vigilante no actúa. «Apagar (PC)» detiene la app y Android no la deja trabajar en segundo plano hasta que pulses «Encender (PC)»."
                : "Selecciona apps y pulsa «Apagar». Si una se enciende sola, el vigilante la cierra en segundo plano, sin abrir ninguna ventana ni interrumpirte. Si la abres tú, la respeta hasta que bloquees la pantalla."));
        if (!off.isEmpty()) {
            List<String[]> rec = Vigilante.recent(a, 3);
            for (String[] r : rec) c.addView(Ui.text(a, Util.date(Long.parseLong(r[0])) + " · " + r[1], 12, Ui.TEXT2, false));
            if (Util.modoPc(a)) c.addView(Ui.buttons(a, Ui.ghost(a, "Ver apagadas", x -> { onlyOff = true; filter = "todas"; unused = false; a.refresh(); })));
            else c.addView(Ui.buttons(a,
                    Ui.ghost(a, "Ver apagadas", x -> { onlyOff = true; filter = "todas"; unused = false; a.refresh(); }),
                    Ui.ghost(a, on ? "Pausar vigilante" : "Reanudar vigilante", x -> {
                        Util.prefs(a).edit().putBoolean(Vigilante.ACTIVO, !on).apply(); a.refresh();
                    })));
        }
        return c;
    }

    /** Apagar: Restringida + Detener, y quedan bajo el vigilante. */
    private void turnOff() {
        if (Util.modoPc(a)) { toPc("apagar"); return; }
        if (!Automator.ready()) { a.askAccessibility(); return; }
        startTasks(Vigilante.offTasks(a, selMap()), "Apagar");
    }

    /** Encender: sale del vigilante y su batería vuelve a «Optimizado». No se abre la app. */
    private void turnOn() {
        if (Util.modoPc(a)) { toPc("encender"); return; }
        if (!Automator.ready()) { a.askAccessibility(); return; }
        startTasks(Vigilante.onTasks(a, selMap()), "Encender");
    }

    private java.util.Map<String, String> selMap() {
        java.util.LinkedHashMap<String, String> m = new java.util.LinkedHashMap<>();
        for (Apps.App x : selected()) m.put(x.pkg, x.label);
        return m;
    }

    private void startTasks(List<Automator.Task> tasks, String what) {
        boolean ok = Automator.start(tasks, new Automator.Listener() {
            @Override public void onProgress(int i, int total, Automator.Task t) {}
            @Override public void onDone(List<Automator.Task> list, boolean cancelled) {
                a.ui(() -> {
                    java.util.LinkedHashMap<String, String> fails = new java.util.LinkedHashMap<>();
                    java.util.LinkedHashSet<String> all = new java.util.LinkedHashSet<>();
                    for (Automator.Task t : list) {
                        all.add(t.label);
                        if (!t.result.isEmpty() && !t.ok) fails.put(t.label, t.result);
                    }
                    StringBuilder f = new StringBuilder();
                    for (java.util.Map.Entry<String, String> e : fails.entrySet()) f.append("\n· ").append(e.getKey()).append(": ").append(e.getValue());
                    result = (cancelled ? "Cancelado. " : "") + what + ": " + (all.size() - fails.size()) + " de " + all.size() + " apps."
                            + (fails.isEmpty() ? "" : "\nNo se pudo:" + f);
                    for (Apps.App x : apps) x.checked = false;
                    toTop = true;
                    reload();
                });
            }
        });
        if (!ok) a.toast(Automator.busy() ? "Ya hay una tarea en curso" : "El servicio de accesibilidad no está listo");
    }

    private static String cap(String s) { return Character.toUpperCase(s.charAt(0)) + s.substring(1); }

    private void uninstall() {
        List<Apps.App> sel = selected();
        if (sel.isEmpty()) return;
        StringBuilder names = new StringBuilder();
        for (Apps.App x : sel) names.append("\n· ").append(x.label);
        a.confirm("Desinstalar " + Util.plural(sel.size(), "app", "apps"),
                "Android te pedirá confirmar cada una." + names + (anySystem(sel) ? "\n\nDe las apps del sistema solo se quitan las actualizaciones: la app se queda." : ""),
                "Continuar", true, () -> {
                    List<String> pk = new ArrayList<>();
                    for (Apps.App x : sel) pk.add(x.pkg);
                    a.uninstall(pk, () -> {
                        result = "Desinstaladas: " + a.uninstalledCount() + " de " + pk.size() + ".";
                        Util.log(a, "Desinstalar: " + a.uninstalledCount() + " de " + pk.size());
                        for (Apps.App x : apps) x.checked = false;
                        a.home.invalidate();
                        toTop = true;
                        reload();
                    });
                });
    }

    /** Apps de fábrica seleccionadas → lista «Pendiente en el PC» (la aplica scripts\fabrica-movil.ps1). */
    private void queuePc() {
        java.util.Map<String, String[]> q = Factory.queue(a);
        StringBuilder names = new StringBuilder(), skipped = new StringBuilder();
        int n = 0;
        for (Apps.App x : selected()) {
            if (!x.system) continue;
            if (Factory.isProtected(x.pkg)) { skipped.append("\n· ").append(x.label); continue; }
            q.put(x.pkg, new String[]{"quitar", x.label});
            names.append("\n· ").append(x.label);
            n++;
        }
        if (n == 0) { a.toast("Las apps seleccionadas son imprescindibles para el teléfono: no se pueden quitar"); return; }
        final int fn = n;
        a.confirm("Desinstalar desde el PC",
                "Android no deja a ninguna app desinstalar apps de fábrica; se hace desde el PC con el teléfono conectado por cable." + names
                        + (skipped.length() > 0 ? "\n\nSe omiten por ser imprescindibles:" + skipped : "")
                        + "\n\nSe guardarán en la lista «Pendiente en el PC» (Sistema → De fábrica). Luego ejecuta scripts\\fabrica-movil.ps1 "
                        + "en el PC: te enseñará la lista y pedirá confirmación. Se pueden reinstalar.",
                "Añadir a la lista", true, () -> {
                    Factory.saveQueue(a, q);
                    Util.log(a, "Cola del PC (quitar): " + q.keySet());
                    for (Apps.App x : apps) x.checked = false;
                    result = Util.plural(fn, "app añadida", "apps añadidas") + " a la lista del PC. La ves en Sistema → De fábrica.";
                    a.refresh();
                    a.scrollTop();
                });
    }

    private static boolean anySystem(List<Apps.App> l) { for (Apps.App x : l) if (x.system) return true; return false; }
}
