package com.afinador.movil;

import android.content.ComponentName;
import android.content.Intent;
import android.provider.Settings;
import android.view.View;
import android.widget.CheckBox;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Sistema: apps que arrancan con el teléfono, apps de fábrica (inhabilitar en el teléfono o
 * desinstalar desde el PC) y ajustes de privacidad y telemetría. Nada se aplica sin que el
 * usuario lo elija.
 */
public class SistemaScreen implements MainActivity.Screen {
    private final MainActivity a;
    private String tab = "arranque";       // arranque | fabrica | privacidad
    private String bootFilter = "usuario"; // usuario | fabrica | todas
    private boolean allFactory;
    private List<Factory.Item> boot, factory;
    private boolean loading;
    private final TextView status;
    private String result;
    private List<String[]> pcResults;
    private boolean toTop;

    SistemaScreen(MainActivity a) { this.a = a; status = Ui.sub(a, ""); }

    @Override public void onResume() {
        List<String[]> r = Factory.consumeResults(a);
        if (!r.isEmpty()) pcResults = r;
        if (!loading && !Automator.busy() && (boot != null || factory != null)) reload();
        else if (!r.isEmpty() && "sistema".equals(a.current())) a.refresh();
    }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);
        LinearLayout tc = Ui.card(a, Ui.ACCENT);
        Ui.FlowLayout f = Ui.flow(a);
        f.addView(Ui.chip(a, "Arranque", tab.equals("arranque"), x -> setTab("arranque")));
        f.addView(Ui.chip(a, "De fábrica", tab.equals("fabrica"), x -> setTab("fabrica")));
        f.addView(Ui.chip(a, "Telemetría", tab.equals("privacidad"), x -> setTab("privacidad")));
        f.addView(Ui.chip(a, "Ajustes", tab.equals("ajustes"), x -> setTab("ajustes")));
        tc.addView(f);
        v.addView(tc);

        if (result != null) {
            LinearLayout rc = Ui.card(a, Ui.GREEN);
            rc.addView(Ui.label(a, "Resultado", Ui.GREEN_TEXT));
            rc.addView(Ui.gap(a, 4));
            rc.addView(Ui.text(a, result, 13, Ui.TEXT, false));
            rc.addView(Ui.buttons(a, Ui.ghost(a, "Cerrar", x -> { result = null; a.refresh(); })));
            v.addView(rc);
        }

        if (tab.equals("privacidad")) { privacy(v); return v; }
        if (tab.equals("ajustes")) { tweaksView(v); return v; }
        if ((tab.equals("arranque") ? boot : factory) == null) {
            if (!loading) reload();
            status.setTextColor(Ui.SUB);
            status.setText("Leyendo apps…");
            v.addView(a.busyCard(status));
            return v;
        }
        if (tab.equals("arranque")) startup(v); else factoryView(v);
        return v;
    }

    private void setTab(String t) { tab = t; a.refresh(); a.scrollTop(); }

    /** Desde Estado: abre directamente la pestaña «Telemetría». */
    void openTelemetry() { tab = "privacidad"; }

    // ---------- Arranque ----------

    private List<Factory.Item> bootVisible() {
        List<Factory.Item> l = new ArrayList<>();
        for (Factory.Item x : boot) {
            if (bootFilter.equals("usuario") && x.system) continue;
            if (bootFilter.equals("fabrica") && !x.system) continue;
            l.add(x);
        }
        return l;
    }

    private void startup(LinearLayout v) {
        int user = 0, off = 0;
        Set<String> apag = Vigilante.apagadas(a);
        for (Factory.Item x : boot) { if (!x.system) user++; if (apag.contains(x.pkg)) off++; }
        LinearLayout c = Ui.card(a, Ui.ACCENT_TEXT);
        c.addView(Ui.label(a, "Arrancan con el teléfono", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.text(a, Util.plural(boot.size(), "app", "apps") + " · " + user + " instaladas por ti · " + off + " apagadas", 15, Ui.TEXT, true));
        c.addView(Ui.sub(a, "Estas apps piden a Android que las avise al encender el teléfono. Una app «Apagada» no recibe ese aviso, "
                + "y el vigilante la vuelve a apagar si se enciende sola. Las de fábrica que no necesites, mejor inhabilítalas o quítalas en «De fábrica»."));
        c.addView(Ui.gap(a, 6));
        Ui.FlowLayout f = Ui.flow(a);
        f.addView(Ui.chip(a, "Instaladas por ti", bootFilter.equals("usuario"), x -> { bootFilter = "usuario"; a.refresh(); }));
        f.addView(Ui.chip(a, "De fábrica", bootFilter.equals("fabrica"), x -> { bootFilter = "fabrica"; a.refresh(); }));
        f.addView(Ui.chip(a, "Todas", bootFilter.equals("todas"), x -> { bootFilter = "todas"; a.refresh(); }));
        c.addView(f);
        if (Util.modoPc(a)) c.addView(Ui.sub(a, "Protección Avanzada encendida: «Apagar» se apunta en la lista del PC y se aplica por cable."));
        else if (!Util.hasAccessibility(a)) c.addView(Ui.sub(a, "Apagar necesita el servicio de accesibilidad (Ajustes → Permisos)."));
        v.addView(c);
        List<Factory.Item> l = bootVisible();
        v.addView(selectAll(l));
        for (Factory.Item x : l) v.addView(row(x, false));
    }

    // ---------- De fábrica ----------

    private void factoryView(LinearLayout v) {
        // El script del PC puede terminar con la app ya abierta: leer su resultado también aquí
        List<String[]> fresh = Factory.consumeResults(a);
        if (!fresh.isEmpty()) pcResults = fresh;
        Map<String, String[]> q = Factory.queue(a);
        int dis = 0, gone = 0;
        for (Factory.Item x : factory) { if (!x.installed) gone++; else if (!x.enabled) dis++; }
        LinearLayout c = Ui.card(a, Ui.DANGER);
        c.addView(Ui.label(a, "Apps de fábrica", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.text(a, Util.plural(factory.size(), "app", "apps") + " · " + dis + " inhabilitadas · " + gone + " quitadas", 15, Ui.TEXT, true));
        c.addView(Ui.sub(a, "Dos formas, las dos reversibles:\n"
                + "· Inhabilitar (" + (Util.modoPc(a) ? "desde el PC" : "aquí mismo") + "): la app deja de funcionar y desaparece del menú, pero sigue ocupando espacio. Sony no deja inhabilitar algunas (el botón sale en gris).\n"
                + "· Desinstalar (desde el PC, por cable): se quita para tu usuario, también las que Sony no deja inhabilitar. "
                + "Se puede reinstalar cuando quieras sin descargar nada, y vuelve sola si restableces el teléfono de fábrica."));
        c.addView(Ui.gap(a, 6));
        Ui.FlowLayout f = Ui.flow(a);
        f.addView(Ui.chip(a, "Recomendadas", !allFactory, x -> { allFactory = false; factory = null; a.refresh(); }));
        f.addView(Ui.chip(a, "Todas las de fábrica", allFactory, x -> { allFactory = true; factory = null; a.refresh(); }));
        c.addView(f);
        v.addView(c);

        if (pcResults != null) {
            LinearLayout rc = Ui.card(a, Ui.GREEN);
            rc.addView(Ui.label(a, "Resultado del PC", Ui.GREEN_TEXT));
            for (String[] s : pcResults)
                rc.addView(Ui.text(a, ("ok".equals(s[3]) ? "✓ " : "✗ ") + actDone(s[1]) + ": " + s[2] + " · " + s[4], 12.5f, Ui.TEXT2, false));
            rc.addView(Ui.buttons(a, Ui.ghost(a, "Cerrar", x -> { pcResults = null; a.refresh(); })));
            v.addView(rc);
        }

        if (!q.isEmpty()) {
            LinearLayout pc = Ui.card(a, Ui.AMBER);
            pc.addView(Ui.label(a, "Pendiente en el PC", Ui.WARN));
            pc.addView(Ui.gap(a, 4));
            for (Map.Entry<String, String[]> e : q.entrySet())
                pc.addView(Ui.text(a, actTodo(e.getValue()[0]) + ": " + e.getValue()[1], 13, Ui.TEXT, false));
            pc.addView(Ui.gap(a, 4));
            pc.addView(Ui.sub(a, "Conecta el teléfono al PC por cable y ejecuta scripts\\fabrica-movil.ps1 en la carpeta de Afinador PC"
                    + ". El script te enseña la lista y pide confirmación antes de tocar nada."));
            pc.addView(Ui.buttons(a, Ui.ghost(a, "Vaciar la lista", x -> { Factory.saveQueue(a, new LinkedHashMap<>()); a.refresh(); })));
            v.addView(pc);
        }

        List<String[]> hist = Factory.history(a, 3);
        if (!hist.isEmpty() && pcResults == null) {
            LinearLayout hc = Ui.card(a, 0);
            hc.addView(Ui.label(a, "Últimos cambios desde el PC", Ui.SUB));
            for (String[] s : hist) {
                String when;
                try { when = Util.date(Long.parseLong(s[0])); } catch (Exception e) { when = s[0]; }
                hc.addView(Ui.text(a, when + " · " + actDone(s[1]).toLowerCase(Util.ES) + " " + s[2] + ("ok".equals(s[3]) ? "" : " (falló)"), 12, Ui.TEXT2, false));
            }
            v.addView(hc);
        }

        v.addView(selectAll(factory));
        int lastRisk = -1;
        for (Factory.Item x : factory) {
            if (x.risk != lastRisk) {
                lastRisk = x.risk;
                TextView h = Ui.label(a, x.risk == Factory.SAFE ? "Se pueden quitar" : x.risk == Factory.CAREFUL ? "Con cuidado" : "Otras de fábrica (sin información: decide tú)",
                        x.risk == Factory.SAFE ? Ui.GREEN_TEXT : Ui.WARN);
                h.setPadding(Ui.dp(a, 4), Ui.dp(a, 8), 0, Ui.dp(a, 6));
                v.addView(h);
            }
            v.addView(row(x, true));
        }
    }

    // ---------- Filas ----------

    private View selectAll(List<Factory.Item> l) {
        LinearLayout ac = Ui.card(a, 0);
        LinearLayout ar = Ui.row(a);
        boolean all = !l.isEmpty();
        int sel = 0;
        for (Factory.Item x : l) { if (!x.checked) all = false; else sel++; }
        CheckBox cb = Ui.check(a, all);
        cb.setOnClickListener(x -> { for (Factory.Item it : l) it.checked = cb.isChecked(); a.refresh(); });
        ar.addView(cb);
        ar.addView(Ui.text(a, l.size() + " visibles · " + sel + " seleccionadas", 13.5f, Ui.TEXT, true), Ui.weight(1));
        ac.addView(ar);
        ac.addView(Ui.sub(a, sel == 0 ? "Toca para seleccionar; las acciones aparecen abajo. Mantén pulsada una app para abrir su ficha en Ajustes." : "Las acciones están en la barra de abajo."));
        return ac;
    }

    private View row(Factory.Item x, boolean showWhat) {
        LinearLayout card = Ui.card(a, 0);
        card.setPadding(Ui.dp(a, 10), Ui.dp(a, 10), Ui.dp(a, 12), Ui.dp(a, 10));
        ((LinearLayout.LayoutParams) card.getLayoutParams()).bottomMargin = Ui.dp(a, 6);
        LinearLayout r = Ui.row(a);
        CheckBox cb = Ui.check(a, x.checked);
        cb.setOnClickListener(v -> { x.checked = cb.isChecked(); a.refresh(); });
        r.addView(cb);
        if (x.icon != null) {
            ImageView iv = new ImageView(a);
            iv.setImageDrawable(x.icon);
            if (!x.enabled) iv.setAlpha(0.4f);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(Ui.dp(a, 36), Ui.dp(a, 36));
            lp.rightMargin = Ui.dp(a, 10);
            r.addView(iv, lp);
        }
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, x.title, 14.5f, Ui.ACCENT_TEXT, true));
        t.addView(Ui.text(a, x.title.equals(x.label) ? x.pkg : x.label + " · " + x.pkg, 11, Ui.FAINT, false));
        if (showWhat && x.what != null) t.addView(Ui.text(a, x.what, 12.5f, Ui.TEXT2, false));
        Ui.FlowLayout b = Ui.flow(a);
        Map<String, String[]> q = Factory.queue(a);
        if (showWhat) b.addView(badge(Factory.riskName(x.risk), x.risk == Factory.SAFE ? Ui.GREEN_TEXT : Ui.WARN));
        if (!x.installed) b.addView(badge("Quitada · se puede reinstalar", Ui.DANGER));
        else if (!x.enabled) b.addView(badge("Inhabilitada", Ui.ACCENT_TEXT));
        else if (Vigilante.apagadas(a).contains(x.pkg)) b.addView(badge(Util.modoPc(a) ? "Apagada" : "Apagada · vigilada", Ui.DANGER));
        else if (x.stopped) b.addView(badge("Detenida", Ui.GREEN_TEXT));
        else b.addView(badge(x.boot ? "Activa · arranca con el teléfono" : "Activa", Ui.ACCENT_TEXT));
        if (!showWhat && x.system) b.addView(badge("De fábrica", Ui.SUB));
        if (x.updated && x.installed) b.addView(badge("Actualizada", Ui.SUB));
        String[] pend = q.get(x.pkg);
        if (pend != null) b.addView(badge(Factory.pending(pend[0]), Ui.WARN));
        t.addView(Ui.gap(a, 4));
        t.addView(b);
        r.addView(t, Ui.weight(1));
        card.addView(r);
        card.setOnClickListener(v -> { x.checked = !x.checked; a.refresh(); });
        if (x.installed) card.setOnLongClickListener(v -> { a.openAppInfo(x.pkg); return true; });
        return card;
    }

    private View badge(String s, int color) {
        TextView b = Ui.badge(a, s, color);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-2, -2);
        lp.rightMargin = Ui.dp(a, 4); lp.bottomMargin = Ui.dp(a, 4);
        b.setLayoutParams(lp);
        return b;
    }

    // ---------- Barra de acciones ----------

    private List<Factory.Item> selected() {
        List<Factory.Item> l = new ArrayList<>();
        if (tab.equals("arranque") && boot != null) { for (Factory.Item x : bootVisible()) if (x.checked) l.add(x); }
        else if (tab.equals("fabrica") && factory != null) { for (Factory.Item x : factory) if (x.checked) l.add(x); }
        return l;
    }

    @Override
    public View dock() {
        if (tab.equals("privacidad") || tab.equals("ajustes")) return null;
        List<Factory.Item> sel = selected();
        if (sel.isEmpty()) return null;
        LinearLayout d = Ui.col(a);
        TextView t = Ui.text(a, Util.plural(sel.size(), "app seleccionada", "apps seleccionadas"), 13, Ui.TEXT, true);
        t.setPadding(0, Ui.dp(a, 8), 0, 0);
        d.addView(t);
        boolean acc = Util.hasAccessibility(a);
        final boolean pc = Util.modoPc(a);
        final String sf = pc ? " (PC)" : "";
        TextView none = Ui.ghost(a, "Quitar selección", x -> { for (Factory.Item it : sel) it.checked = false; a.refresh(); });
        List<LinearLayout> rows = new ArrayList<>();
        if (tab.equals("arranque")) {
            TextView off = Ui.primary(a, "Apagar" + sf, x -> a.confirm("Apagar " + Util.plural(sel.size(), "app", "apps"),
                    "Se detienen y su batería pasa a «Restringida»: no arrancan al encender el teléfono. " + (pc ? "Si las abres, funcionan mientras las usas." : "El vigilante las vuelve a apagar si se encienden solas; "
                            + "si las abres tú, las respeta hasta que bloquees la pantalla.") + "\n\nMientras estén apagadas pueden no llegar sus notificaciones.",
                    "Apagar", false, () -> { if (pc) listPc("apagar", sel); else runTasks(Vigilante.offTasks(a, map(sel)), "Apagar"); }));
            TextView on = Ui.ghost(a, "Encender" + sf, x -> { if (pc) listPc("encender", sel); else runTasks(Vigilante.onTasks(a, map(sel)), "Encender"); });
            off.setEnabled(acc || pc); on.setEnabled(acc || pc);
            rows.add(Ui.buttons(a, off, on, none));
        } else {
            TextView dis = pc ? Ui.primary(a, "Inhabilitar (PC)", x -> queuePc(sel, "inhabilitar")) : Ui.primary(a, "Inhabilitar", x -> a.confirm("Inhabilitar " + Util.plural(sel.size(), "app", "apps"),
                    "Dejan de funcionar y desaparecen del menú hasta que las habilites. Si alguna tiene actualizaciones, Android quitará primero las actualizaciones "
                            + "(volverá a la versión de fábrica).\n\nLas que Sony no deja inhabilitar se pueden desinstalar desde el PC.",
                    "Inhabilitar", false, () -> runTasks(tasks(sel, Automator.DISABLE), "Inhabilitar")));
            TextView en = Ui.ghost(a, "Habilitar" + sf, x -> { if (pc) queuePc(sel, "habilitar"); else runTasks(tasks(sel, Automator.ENABLE), "Habilitar"); });
            dis.setEnabled(acc || pc); en.setEnabled(acc || pc);
            TextView rm = Ui.danger(a, "Desinstalar (PC)", x -> queuePc(sel, "quitar"));
            TextView re = Ui.ghost(a, "Reinstalar (PC)", x -> queuePc(sel, "reinstalar"));
            rows.add(Ui.buttons(a, dis, en));
            rows.add(Ui.buttons(a, rm, re, none));
        }
        for (LinearLayout r : rows) {
            ((LinearLayout.LayoutParams) r.getLayoutParams()).topMargin = Ui.dp(a, 6);
            for (int i = 0; i < r.getChildCount(); i++) if (r.getChildAt(i) instanceof TextView) compact((TextView) r.getChildAt(i));
            d.addView(r);
        }
        return d;
    }

    private void compact(TextView b) {
        b.setTextSize(11.5f);
        b.setMinHeight(Ui.dp(a, 40));
        b.setPadding(Ui.dp(a, 4), Ui.dp(a, 8), Ui.dp(a, 4), Ui.dp(a, 8));
    }

    private static Map<String, String> map(List<Factory.Item> l) {
        Map<String, String> m = new LinkedHashMap<>();
        for (Factory.Item x : l) if (x.installed) m.put(x.pkg, x.label);
        return m;
    }

    private static List<Automator.Task> tasks(List<Factory.Item> l, int action) {
        List<Automator.Task> t = new ArrayList<>();
        for (Factory.Item x : l) if (x.installed) t.add(new Automator.Task(x.pkg, x.label, action));
        return t;
    }

    private void listPc(String action, List<Factory.Item> sel) {
        result = Factory.enqueue(a, action, map(sel));
        for (Factory.Item x : sel) x.checked = false;
        a.refresh();
        a.scrollTop();
    }

    private void queuePc(List<Factory.Item> sel, String action) {
        Map<String, String[]> q = Factory.queue(a);
        int n = 0;
        StringBuilder names = new StringBuilder();
        for (Factory.Item x : sel) {
            boolean ok = action.equals("quitar") ? x.installed : action.equals("reinstalar") ? !x.installed
                    : action.equals("inhabilitar") ? x.installed && x.enabled : x.installed && !x.enabled;
            if (!ok) continue;
            q.put(x.pkg, new String[]{action, x.title});
            names.append("\n· ").append(x.title);
            n++;
        }
        if (n == 0) { a.toast("No hay nada que " + actTodo(action).toLowerCase(Util.ES) + " en lo seleccionado"); return; }
        boolean careful = false;
        for (Factory.Item x : sel) if (x.risk != Factory.SAFE) careful = true;
        String msg = (action.equals("quitar")
                ? "Android no deja a ninguna app desinstalar apps de fábrica; se hace desde el PC con el teléfono conectado por cable."
                : action.equals("inhabilitar")
                ? Util.modoPc(a) ? "La Protección Avanzada no deja hacerlo desde el teléfono; desde el PC (por cable) sí se puede. Es reversible con «Habilitar (PC)»."
                : "Sony deja en gris el botón «Inhabilitar» de algunas apps; desde el PC (por cable) sí se puede. Es reversible con «Habilitar (PC)»."
                : action.equals("habilitar") ? "Se vuelven a habilitar desde el PC con el teléfono conectado por cable."
                : "Se reinstalan desde el PC con el teléfono conectado por cable, sin descargar nada.")
                + names + "\n\nSe guardarán en la lista «Pendiente en el PC». Luego ejecuta scripts\\fabrica-movil.ps1 en el PC: "
                + "te enseñará la lista y pedirá confirmación."
                + (careful && action.equals("quitar") ? "\n\nHay apps marcadas «Con cuidado» o sin información: quitarlas puede desactivar funciones del teléfono. Se pueden reinstalar." : "");
        final int fn = n;
        a.confirm(actTodo(action) + " desde el PC", msg, "Añadir a la lista", action.equals("quitar"), () -> {
            Factory.saveQueue(a, q);
            if (action.equals("reinstalar") || action.equals("habilitar")) for (Factory.Item x : sel) Vigilante.allowTele(a, x.pkg);
            Util.log(a, "Cola del PC (" + action + "): " + q.keySet());
            if (factory != null) for (Factory.Item x : factory) x.checked = false;
            result = Util.plural(fn, "app añadida", "apps añadidas") + " a la lista del PC.";
            a.refresh();
            a.scrollTop();
        });
    }

    private void runTasks(List<Automator.Task> tasks, String what) { runTasks(tasks, what, null); }

    private void runTasks(List<Automator.Task> tasks, String what, java.util.function.Consumer<List<Automator.Task>> after) {
        if (!Automator.ready()) { a.askAccessibility(); return; }
        if (tasks.isEmpty()) { a.toast("No hay apps que procesar"); return; }
        boolean ok = Automator.start(tasks, new Automator.Listener() {
            @Override public void onProgress(int i, int total, Automator.Task t) {}
            @Override public void onDone(List<Automator.Task> list, boolean cancelled) {
                a.ui(() -> {
                    LinkedHashMap<String, String> fails = new LinkedHashMap<>();
                    java.util.LinkedHashSet<String> all = new java.util.LinkedHashSet<>();
                    for (Automator.Task t : list) {
                        all.add(t.label);
                        if (!t.result.isEmpty() && !t.ok) fails.put(t.label, t.result);
                    }
                    StringBuilder f = new StringBuilder();
                    for (Map.Entry<String, String> e : fails.entrySet()) f.append("\n· ").append(e.getKey()).append(": ").append(e.getValue());
                    result = (cancelled ? "Cancelado. " : "") + what + ": " + (all.size() - fails.size()) + " de " + all.size() + " apps."
                            + (fails.isEmpty() ? "" : "\nNo se pudo:" + f);
                    toTop = true;
                    if (after != null) after.accept(list);
                    reload();
                });
            }
        });
        if (!ok) a.toast(Automator.busy() ? "Ya hay una tarea en curso" : "El servicio de accesibilidad no está listo");
    }

    private void reload() {
        loading = true;
        final boolean all = allFactory;
        a.bg(() -> {
            List<Factory.Item> b = Factory.startup(a, true);
            List<Factory.Item> f = Factory.factory(a, all, true);
            a.ui(() -> {
                keepSel(boot, b); keepSel(factory, f);
                boot = b; factory = f; loading = false;
                if ("sistema".equals(a.current())) { a.refresh(); if (toTop) { toTop = false; a.scrollTop(); } }
            });
        });
    }

    private static void keepSel(List<Factory.Item> old, List<Factory.Item> now) {
        if (old == null) return;
        java.util.Set<String> s = new java.util.HashSet<>();
        for (Factory.Item x : old) if (x.checked) s.add(x.pkg);
        for (Factory.Item x : now) x.checked = s.contains(x.pkg);
    }

    // ---------- Privacidad ----------

    // ---------- DNS privado ----------

    /** {nombre, servidor, qué hace}. El servidor «» vuelve a «Automático» (como viene el teléfono). */
    private static final String[][] DNS = {
            {"AdGuard", "dns.adguard-dns.com", "Bloquea anuncios, rastreadores y telemetría (también la de Sony, Meta y Google). El más completo."},
            {"Mullvad", "adblock.dns.mullvad.net", "Bloquea anuncios y rastreadores. No guarda registros de lo que consultas."},
            {"Quad9", "dns.quad9.net", "No bloquea anuncios: solo webs de virus y estafas. Para quien prefiere no bloquear nada más."},
            {"Cloudflare", "one.one.one.one", "No bloquea nada: solo cifra tus consultas para que la operadora no las vea."}};
    private int dnsChoice = 0;

    /** Servidor configurado en modo estricto, «auto» si está en Automático (con o sin cifrado), o null si no se sabe. */
    private String[] dnsState() {
        try {
            android.net.ConnectivityManager cm = (android.net.ConnectivityManager) a.getSystemService(android.content.Context.CONNECTIVITY_SERVICE);
            android.net.Network n = cm.getActiveNetwork();
            android.net.LinkProperties lp = n == null ? null : cm.getLinkProperties(n);
            if (lp == null) return new String[]{null, "Sin conexión: no se puede comprobar"};
            String server = lp.getPrivateDnsServerName();
            if (server != null) return new String[]{server, lp.isPrivateDnsActive() ? "Activo: " + server : "Configurado: " + server + " (sin conexión con él)"};
            return new String[]{"", lp.isPrivateDnsActive() ? "Automático (cifrado si la red lo permite), sin bloqueo" : "Automático, sin bloqueo"};
        } catch (Exception e) { return new String[]{null, "No se pudo leer"}; }
    }

    private View dnsCard() {
        String[] st = dnsState();
        String cur = st[0];
        boolean blocking = cur != null && (cur.equals(DNS[0][1]) || cur.equals(DNS[1][1]));
        LinearLayout c = Ui.card(a, blocking ? Ui.GREEN : Ui.AMBER);
        LinearLayout head = Ui.row(a);
        head.addView(Ui.text(a, "DNS privado · bloqueo de rastreadores", 15, Ui.TEXT, true), Ui.weight(1));
        c.addView(head);
        c.addView(Ui.gap(a, 4));
        c.addView(badge(st[1], blocking ? Ui.GREEN_TEXT : Ui.WARN));
        c.addView(Ui.gap(a, 2));
        c.addView(Ui.sub(a, "Cuando una app intenta conectarse a un servidor de anuncios, telemetría o rastreo, el DNS no le da la dirección y los datos no salen del teléfono. "
                + "Funciona con todas las apps, en Wi‑Fi y en datos móviles, y no gasta batería."));
        c.addView(Ui.gap(a, 6));
        Ui.FlowLayout f = Ui.flow(a);
        for (int i = 0; i < DNS.length; i++) {
            final int k = i;
            boolean now = DNS[i][1].equals(cur);
            f.addView(Ui.chip(a, DNS[i][0] + (now ? " ✓" : ""), dnsChoice == i, x -> { dnsChoice = k; a.refresh(); }));
        }
        c.addView(f);
        c.addView(Ui.text(a, DNS[dnsChoice][2], 12.5f, Ui.TEXT2, false));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.sub(a, "Con bloqueo, algunos enlaces de anuncios (como los «Patrocinado» de Google) no abren y algunas apps muestran huecos donde iban anuncios. "
                + "Si algo deja de funcionar, vuelve a «Automático»."));
        boolean acc = Util.hasAccessibility(a);
        boolean direct = Tweaks.canWrite(a);   // con el permiso del PC se escribe sin pasar por Ajustes
        TextView apply = Ui.primary(a, "Usar " + DNS[dnsChoice][0], x -> a.confirm("DNS privado: " + DNS[dnsChoice][0],
                (acc ? "La app abrirá Ajustes → Red e Internet → DNS privado, escribirá «" + DNS[dnsChoice][1] + "» y pulsará Guardar."
                        : "La app pondrá «" + DNS[dnsChoice][1] + "» como DNS privado de Android.") + "\n\n" + DNS[dnsChoice][2],
                "Aplicar", false, () -> setDns(DNS[dnsChoice][1], DNS[dnsChoice][0])));
        TextView auto = Ui.ghost(a, "Volver a Automático", x -> setDns("", "Automático"));
        apply.setEnabled((acc || direct) && !DNS[dnsChoice][1].equals(cur));
        auto.setEnabled(acc || direct);
        // «Volver a Automático» solo si hay un servidor puesto
        c.addView(cur != null && !cur.isEmpty() ? Ui.buttons(a, apply, auto) : Ui.buttons(a, apply));
        if (!acc && !direct) {
            boolean pc = Util.modoPc(a);
            c.addView(Ui.sub(a, pc ? "Con la Protección Avanzada hace falta el permiso del PC (pestaña «Ajustes»). También puedes copiar el servidor y pegarlo en Red e Internet → DNS privado → Nombre de host."
                    : "Necesita el servicio de accesibilidad (Ajustes → Permisos)."));
            if (pc) c.addView(Ui.buttons(a, Ui.ghost(a, "Copiar y abrir Ajustes", x -> {
                ((android.content.ClipboardManager) a.getSystemService(android.content.Context.CLIPBOARD_SERVICE))
                        .setPrimaryClip(android.content.ClipData.newPlainText("DNS privado", DNS[dnsChoice][1]));
                open(new Intent(Settings.ACTION_WIRELESS_SETTINGS), new Intent(Settings.ACTION_SETTINGS));
            })));
        }
        return c;
    }

    private void setDns(String host, String name) {
        if (!Automator.ready() && Tweaks.canWrite(a)) {
            boolean ok = Tweaks.dns(a, host);
            result = ok ? (host.isEmpty() ? "DNS privado en «Automático»." : "DNS privado: " + host + ".") : "Android no dejó cambiar el DNS privado.";
            a.refresh(); a.scrollTop();
            new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(() -> { if ("sistema".equals(a.current())) a.refresh(); }, 2500);
            return;
        }
        if (!Automator.ready()) { a.askAccessibility(); return; }
        List<Automator.Task> t = new ArrayList<>();
        t.add(new Automator.Task(host, name, Automator.DNS));
        boolean ok = Automator.start(t, new Automator.Listener() {
            @Override public void onProgress(int i, int total, Automator.Task x) {}
            @Override public void onDone(List<Automator.Task> list, boolean cancelled) {
                a.ui(() -> {
                    Automator.Task x = list.get(0);
                    result = cancelled ? "Cancelado: el DNS privado no se cambió." : x.ok ? x.result + "." : "No se pudo cambiar el DNS privado: " + x.result;
                    Util.log(a, "DNS privado → " + (host.isEmpty() ? "Automático" : host) + ": " + x.result);
                    // La red tarda un momento en aplicar el cambio: volver a leer el estado
                    a.refresh(); a.scrollTop();
                    new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(() -> { if ("sistema".equals(a.current())) a.refresh(); }, 2500);
                });
            }
        });
        if (!ok) a.toast(Automator.busy() ? "Ya hay una tarea en curso" : "El servicio de accesibilidad no está listo");
    }

    private void privacy(LinearLayout v) {
        List<Factory.Item> tele = Factory.telemetry(a, true);
        int[] n = Factory.teleCount(a);
        List<Factory.Item> active = new ArrayList<>();
        for (Factory.Item x : tele) if (x.installed && x.enabled) active.add(x);
        LinearLayout c = Ui.card(a, n[0] == n[1] ? Ui.GREEN : Ui.ACCENT_TEXT);
        c.addView(Ui.label(a, "Telemetría", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.text(a, n[0] + " de " + n[1] + " fuentes cortadas", 15, Ui.TEXT, true));
        c.addView(Ui.sub(a, "Lo que envía a Sony, Google o Meta datos de uso y de fallos de tu teléfono. Cortarlo no afecta a llamadas, mensajes, "
                + "actualizaciones ni a la Play Store. Todo es reversible.\n"
                + (Util.modoPc(a) ? "· Apps: se inhabilitan desde el PC, por cable.\n"
                : "· Apps: «Inhabilitar» lo hace la app aquí mismo; las que Sony deja en gris se inhabilitan desde el PC (pasan solas a su lista).\n")
                + "· Ajustes de Android: la app los apaga si tiene el permiso del PC (pestaña «Ajustes»); los de tu cuenta de Google se cambian a mano.\n"
                + "· DNS privado: corta además la telemetría de cualquier app.\n"
                + (Util.modoPc(a) ? "Con la Protección Avanzada el vigilante no actúa: si una actualización vuelve a habilitar algo, repite la acción."
                : "Si una actualización vuelve a habilitar algo, el vigilante lo cierra cada vez que arranca y te avisa.")));
        boolean acc = Util.hasAccessibility(a);
        TextView all = Ui.primary(a, "Bloquear toda", x -> a.confirm("Bloquear toda la telemetría",
                (active.isEmpty() ? "Todas las apps que envían datos ya están cortadas. Se apagarán los ajustes de telemetría de Android.\n\n"
                        : "Se inhabilitarán " + Util.plural(active.size(), "app", "apps") + " que envían datos"
                        + (Tweaks.canWrite(a) ? " y se apagarán los ajustes de telemetría de Android" : "") + ". Si alguna app tiene actualizaciones, Android vuelve primero a su versión de fábrica.\n\n")
                        + "Las que Sony no deja inhabilitar pasan solas a la lista del PC. Los ajustes de Google (cuenta, publicidad) hay que cambiarlos a mano (más abajo). "
                        + "El vigilante cierra lo que vuelva a encenderse y te avisa.",
                "Bloquear", false, () -> {
                    if (Tweaks.canWrite(a)) for (Tweaks.Def d : Tweaks.list(true)) if (!Tweaks.isOn(a, d)) Tweaks.set(a, d, true);
                    Vigilante.guardSoon();
                    if (active.isEmpty()) { a.refresh(); return; }
                    if (Util.modoPc(a)) { listPc("inhabilitar", active); return; }
                    runTasks(tasks(active, Automator.DISABLE), "Inhabilitar telemetría", this::toPc);
                }));
        boolean tweaksLeft = false;
        for (Tweaks.Def d : Tweaks.list(true)) if (!Tweaks.isOn(a, d)) tweaksLeft = true;
        all.setEnabled(((acc || Util.modoPc(a)) && !active.isEmpty()) || (Tweaks.canWrite(a) && tweaksLeft));
        c.addView(Ui.buttons(a, all));
        if (!acc) c.addView(Ui.sub(a, Util.modoPc(a) ? "Protección Avanzada encendida: las apps se inhabilitan desde el PC, por cable." : "Inhabilitar necesita el servicio de accesibilidad (Ajustes → Permisos)."));
        v.addView(c);

        if (!tele.isEmpty()) {
            TextView h = Ui.label(a, "Apps que envían datos", Ui.SUB);
            h.setPadding(Ui.dp(a, 4), Ui.dp(a, 8), 0, Ui.dp(a, 6));
            v.addView(h);
            for (Factory.Item x : tele) v.addView(teleRow(x, acc));
        }

        TextView h2 = Ui.label(a, "Ajustes de Google y Android", Ui.SUB);
        h2.setPadding(Ui.dp(a, 4), Ui.dp(a, 8), 0, Ui.dp(a, 6));
        v.addView(h2);

        for (Tweaks.Def d : Tweaks.list(true)) v.addView(tweakRow(d));
        setting(v, "Uso y diagnóstico de Google", "Envía a Google cómo usas el teléfono, el estado de la batería y la frecuencia de uso de las apps.",
                null, "Baja hasta el final de Privacidad → «Uso y diagnóstico» → desactívalo.",
                () -> open(new Intent(Settings.ACTION_PRIVACY_SETTINGS), null));
        setting(v, "ID de publicidad", "Identificador que las apps usan para seguirte con anuncios.",
                null, "Pulsa «Borrar el ID de publicidad» (Android 12+) o «Desactivar personalización de anuncios».",
                () -> open(new Intent("com.google.android.gms.settings.ADS_PRIVACY"), new Intent(Settings.ACTION_PRIVACY_SETTINGS)));
        setting(v, "Precisión de la ubicación de Google", "Envía a Google datos de redes Wi‑Fi y antenas cercanas para ubicarte mejor.",
                null, "Entra en «Servicios de ubicación» → «Precisión de la ubicación de Google» y desactívala.",
                () -> open(new Intent(Settings.ACTION_LOCATION_SOURCE_SETTINGS), null));
        setting(v, "Controles de actividad de Google", "Lo que Google guarda de tu cuenta: actividad web y de apps, historial de ubicaciones y de YouTube.",
                null, "En Privacidad → «Controles de actividad», pausa lo que no quieras que se guarde.",
                () -> open(new Intent(Settings.ACTION_PRIVACY_SETTINGS), null));
        setting(v, "Panel de privacidad", "Qué apps usaron hace poco la ubicación, la cámara o el micrófono, y sus permisos.",
                null, "Revisa los permisos de las apps que no deberían tenerlos.",
                () -> open(new Intent(Settings.ACTION_PRIVACY_SETTINGS), null));
        v.addView(dnsCard());
    }

    /** Tras inhabilitar con accesibilidad: lo que Sony no deja pasa a la lista del PC. */
    private void toPc(List<Automator.Task> list) {
        Map<String, String[]> q = Factory.queue(a);
        StringBuilder names = new StringBuilder();
        for (Automator.Task t : list) {
            if (t.ok || t.action != Automator.DISABLE) continue;
            q.put(t.pkg, new String[]{"inhabilitar", t.label});
            names.append(names.length() > 0 ? ", " : "").append(t.label);
        }
        if (names.length() == 0) return;
        Factory.saveQueue(a, q);
        result = (result == null ? "" : result + "\n\n") + "Sony no deja inhabilitarlas desde aquí: " + names
                + ". Quedan en la lista «Pendiente en el PC»: conecta el cable y ejecuta scripts\\fabrica-movil.ps1 en el PC.";
    }

    private static String actTodo(String act) { return Factory.todo(act); }
    private static String actDone(String act) { return Factory.doneName(act); }

    // ---------- Ajustes de Android ----------

    private void tweaksView(LinearLayout v) {
        boolean w = Tweaks.canWrite(a);
        int on = 0;
        for (Tweaks.Def d : Tweaks.ALL) if (Tweaks.isOn(a, d)) on++;
        LinearLayout c = Ui.card(a, Ui.ACCENT);
        c.addView(Ui.label(a, "Ajustes de Android", Ui.SUB));
        c.addView(Ui.gap(a, 4));
        c.addView(Ui.text(a, on + " de " + Tweaks.ALL.length + " aplicados", 15, Ui.TEXT, true));
        c.addView(Ui.sub(a, "Como «Ajustes de Windows» en el PC: cambios seguros y reversibles. «Revertir» deja el valor exacto que había. "
                + "Lo que apliques queda vigilado: si una actualización lo deshace, el vigilante lo vuelve a poner. Los de telemetría están en la pestaña «Telemetría»."));
        v.addView(c);
        if (!w) v.addView(permWriteCard());
        for (Tweaks.Def d : Tweaks.list(false)) v.addView(tweakRow(d));
    }

    private View permWriteCard() {
        LinearLayout p = Ui.card(a, Ui.AMBER);
        p.addView(Ui.label(a, "Falta un permiso", Ui.WARN));
        p.addView(Ui.gap(a, 4));
        p.addView(Ui.sub(a, "Para cambiar estos ajustes sin abrir Ajustes, Android exige un permiso que solo se concede desde el PC, una vez y por cable: "
                + "ejecuta «adb shell pm grant com.afinador.movil android.permission.WRITE_SECURE_SETTINGS». "
                + "Se retira con «pm revoke» o al desinstalar la app. Mientras tanto, cada botón abre la pantalla de Ajustes."));
        return p;
    }

    private View tweakRow(Tweaks.Def d) {
        boolean on = Tweaks.isOn(a, d), w = Tweaks.canWrite(a);
        boolean kept = Util.set(a, Tweaks.KEEP).contains(d.id);
        LinearLayout c = Ui.card(a, on ? Ui.GREEN : d.tele ? Ui.AMBER : 0);
        LinearLayout head = Ui.row(a);
        head.addView(Ui.text(a, d.title, 15, Ui.TEXT, true), Ui.weight(1));
        c.addView(head);
        Ui.FlowLayout b = Ui.flow(a);
        b.addView(badge(on ? (kept ? "Aplicado · vigilado" : "Aplicado") : d.tele ? "Sin aplicar · envía datos" : "Sin aplicar", on ? Ui.GREEN_TEXT : Ui.WARN));
        c.addView(b);
        c.addView(Ui.sub(a, d.why));
        c.addView(Ui.text(a, "Al aplicarlo: " + d.effect, 12.5f, Ui.TEXT2, false));
        TextView bt;
        if (!w) bt = Ui.ghost(a, "Abrir en Ajustes", x -> open(Tweaks.screen(d), new Intent(Settings.ACTION_SETTINGS)));
        else if (on) bt = Ui.ghost(a, "Revertir", x -> { if (!Tweaks.set(a, d, false)) a.toast("Android no dejó cambiarlo"); a.refresh(); });
        else bt = Ui.primary(a, d.tele ? "Apagar" : "Aplicar", x -> { if (!Tweaks.set(a, d, true)) a.toast("Android no dejó cambiarlo"); a.refresh(); });
        compact(bt);
        c.addView(Ui.buttons(a, bt));
        return c;
    }

    private View teleRow(Factory.Item x, boolean acc) {
        LinearLayout card = Ui.card(a, x.installed && x.enabled ? Ui.AMBER : Ui.GREEN);
        LinearLayout r = Ui.row(a);
        if (x.icon != null) {
            ImageView iv = new ImageView(a);
            iv.setImageDrawable(x.icon);
            if (!x.enabled || !x.installed) iv.setAlpha(0.4f);
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(Ui.dp(a, 32), Ui.dp(a, 32));
            lp.rightMargin = Ui.dp(a, 10);
            r.addView(iv, lp);
        }
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, x.title, 14.5f, Ui.TEXT, true));
        if (x.what != null) t.addView(Ui.text(a, x.what, 12.5f, Ui.TEXT2, false));
        t.addView(Ui.text(a, x.pkg, 11, Ui.FAINT, false));
        Ui.FlowLayout b = Ui.flow(a);
        String[] pend = Factory.queue(a).get(x.pkg);
        if (!x.installed) b.addView(badge("Quitada · cortada", Ui.GREEN_TEXT));
        else if (!x.enabled) b.addView(badge("Inhabilitada · cortada", Ui.GREEN_TEXT));
        else b.addView(badge(x.boot ? "Activa · arranca con el teléfono" : "Activa · envía datos", Ui.WARN));
        if (x.risk == Factory.CAREFUL) b.addView(badge("Con cuidado", Ui.WARN));
        if (pend != null) b.addView(badge(Factory.pending(pend[0]), Ui.WARN));
        t.addView(Ui.gap(a, 4));
        t.addView(b);
        r.addView(t, Ui.weight(1));
        card.addView(r);
        List<Factory.Item> one = new ArrayList<>();
        one.add(x);
        List<TextView> btn = new ArrayList<>();
        if (x.installed && x.enabled) {
            TextView d = Ui.primary(a, "Inhabilitar", v -> runTasks(tasks(one, Automator.DISABLE), "Inhabilitar", this::toPc));
            d.setEnabled(acc);
            if (!Util.modoPc(a)) btn.add(d);
            btn.add(Ui.ghost(a, "Inhabilitar (PC)", v -> queuePc(one, "inhabilitar")));
        } else if (x.installed) {
            TextView e = Ui.ghost(a, "Habilitar", v -> runTasks(tasks(one, Automator.ENABLE), "Habilitar"));
            e.setEnabled(acc);
            if (!Util.modoPc(a)) btn.add(e);
            btn.add(Ui.ghost(a, "Habilitar (PC)", v -> queuePc(one, "habilitar")));
        } else btn.add(Ui.ghost(a, "Reinstalar (PC)", v -> queuePc(one, "reinstalar")));
        for (TextView bt : btn) compact(bt);
        card.addView(Ui.buttons(a, btn.toArray(new TextView[0])));
        if (x.installed) card.setOnLongClickListener(v -> { a.openAppInfo(x.pkg); return true; });
        return card;
    }

    /** Ajuste global legible: 1 activo, 0 desactivado, null si Android no deja leerlo. */
    private Integer global(String key) {
        try {
            int x = Settings.Global.getInt(a.getContentResolver(), key, -1);
            return x < 0 ? null : x;
        } catch (Exception e) { return null; }
    }

    private void setting(LinearLayout v, String title, String why, Integer state, String how, Runnable open) {
        boolean bad = state != null && state == 1;
        boolean good = state != null && state == 0;
        LinearLayout c = Ui.card(a, bad ? Ui.AMBER : good ? Ui.GREEN : 0);
        LinearLayout head = Ui.row(a);
        head.addView(Ui.text(a, title, 15, Ui.TEXT, true), Ui.weight(1));
        if (state != null) head.addView(badge(bad ? "Activada" : "Desactivada", bad ? Ui.WARN : Ui.GREEN_TEXT));
        c.addView(head);
        c.addView(Ui.gap(a, 2));
        c.addView(Ui.sub(a, why));
        c.addView(Ui.text(a, how, 12.5f, Ui.TEXT2, false));
        c.addView(Ui.buttons(a, Ui.ghost(a, "Abrir en Ajustes", x -> open.run())));
        v.addView(c);
    }

    private void open(Intent first, Intent fallback) {
        try { a.startActivity(first); return; } catch (Exception ignored) {}
        if (fallback != null) try { a.startActivity(fallback); return; } catch (Exception ignored) {}
        a.toast("Esta pantalla no existe en este teléfono");
    }
}
