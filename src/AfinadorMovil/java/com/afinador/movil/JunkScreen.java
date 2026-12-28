package com.afinador.movil;

import android.view.View;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;
import java.util.Set;

/** Archivos basura: analizar, revisar por categoría y elemento, y borrar lo marcado. */
public class JunkScreen implements MainActivity.Screen {
    private final MainActivity a;
    private List<Junk.Cat> cats;
    private Junk running;
    private final TextView status;
    private String lastResult;
    private final java.util.Map<String, Integer> shown = new java.util.HashMap<>();
    private static final int PAGE = 60;

    JunkScreen(MainActivity a) {
        this.a = a;
        status = Ui.sub(a, "");
    }

    @Override public void onResume() { if (running == null) a.refresh(); }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);
        if (!Util.hasAllFiles()) {
            v.addView(a.permCard("Acceso a todos los archivos",
                    "Sin este permiso Android no deja ver ni borrar archivos de otras apps. Afinador Móvil no tiene acceso a Internet: nada sale del teléfono.", a::askAllFiles));
            return v;
        }

        LinearLayout head = Ui.card(a, Ui.ACCENT);
        head.addView(Ui.label(a, "Qué sobra en el teléfono", Ui.SUB));
        head.addView(Ui.gap(a, 4));
        if (running != null) {
            status.setTextColor(Ui.SUB);
            v.addView(a.busyCard(status));
            head.addView(Ui.body(a, "Analizando el almacenamiento…"));
            head.addView(Ui.buttons(a, Ui.ghost(a, "Cancelar", x -> running.cancelled = true)));
            v.addView(head, 0);
            return v;
        }
        if (cats == null) {
            head.addView(Ui.body(a, "Revisa el almacenamiento y te enseña lo que probablemente no necesitas: restos de apps, instaladores, archivos repetidos, lo que más ocupa y más."));
            head.addView(Ui.sub(a, "Tú decides qué se borra. Abre cada grupo y desmarca lo que quieras guardar."));
            if (lastResult != null) { head.addView(Ui.gap(a, 6)); head.addView(Ui.text(a, lastResult, 14, Ui.GREEN_TEXT, true)); }
            head.addView(Ui.buttons(a, Ui.primary(a, "Analizar", x -> scan())));
            v.addView(head);
            return v;
        }
        long found = 0, sel = 0; int selN = 0;
        Set<String> seen = new java.util.HashSet<>();
        for (Junk.Cat c : cats) {
            found += c.total();
            for (Junk.Item i : c.items) if (i.checked && seen.add(i.file.getAbsolutePath())) { sel += i.size; selN++; }
        }
        head.addView(Ui.kpi(a, Util.size(sel), Ui.ACCENT));
        head.addView(Ui.sub(a, "seleccionado (" + Util.plural(selN, "elemento", "elementos") + ") de " + Util.size(found) + " encontrados"));
        if (lastResult != null) { head.addView(Ui.gap(a, 6)); head.addView(Ui.text(a, lastResult, 14, Ui.GREEN_TEXT, true)); }
        final long fsel = sel; final int fn = selN;
        TextView clean = Ui.danger(a, "Limpiar", x -> a.confirm("Borrar " + Util.size(fsel),
                "Se borrarán " + Util.plural(fn, "elemento", "elementos") + " de forma permanente (no van a ninguna papelera).", "Borrar", true, this::clean));
        clean.setEnabled(selN > 0);
        head.addView(Ui.buttons(a, Ui.ghost(a, "Volver a analizar", x -> scan()), clean));
        v.addView(head);

        for (Junk.Cat c : cats) v.addView(catCard(c));
        return v;
    }

    @Override
    public View dock() {
        if (cats == null || running != null) return null;
        long sel = 0; int n = 0;
        Set<String> seen = new java.util.HashSet<>();
        for (Junk.Cat c : cats) for (Junk.Item i : c.items) if (i.checked && seen.add(i.file.getAbsolutePath())) { sel += i.size; n++; }
        if (n == 0) return null;
        final long fs = sel; final int fn = n;
        return bar(Util.size(sel) + " · " + Util.plural(n, "elemento", "elementos"), Ui.danger(a, "Limpiar", x -> a.confirm("Borrar " + Util.size(fs),
                "Se borrarán " + Util.plural(fn, "elemento", "elementos") + " de forma permanente (no van a ninguna papelera).", "Borrar", true, this::clean)));
    }

    private View bar(String txt, TextView btn) {
        LinearLayout r = Ui.row(a);
        r.setPadding(0, Ui.dp(a, 8), 0, 0);
        r.addView(Ui.text(a, txt, 14, Ui.TEXT, true), Ui.weight(1));
        r.addView(btn);
        return r;
    }

    public void scan() {
        if (running != null || !Util.hasAllFiles()) { a.refresh(); return; }
        Junk j = new Junk(a, 0);
        running = j;
        lastResult = null;
        shown.clear();
        status.setText("Preparando…");
        a.refresh();
        a.bg(() -> {
            List<Junk.Cat> r = j.scan(msg -> a.ui(() -> status.setText(msg)));
            a.ui(() -> {
                running = null;
                cats = j.cancelled ? null : r;
                if (j.cancelled) lastResult = "Análisis cancelado.";
                if ("basura".equals(a.current())) a.refresh();
            });
        });
    }

    private void clean() {
        List<Junk.Cat> l = cats;
        status.setText("Borrando…");
        running = new Junk(a, 0);
        a.refresh();
        a.bg(() -> {
            StringBuilder det = new StringBuilder();
            for (Junk.Cat c : l) if (c.selectedCount() > 0) det.append(c.title).append(": ").append(c.selectedCount()).append(". ");
            Junk.Result r = Junk.delete(a, l, msg -> a.ui(() -> status.setText(msg)));
            Util.log(a, "Limpieza manual: " + r.ok + " elementos, " + Util.size(r.bytes) + (r.failed > 0 ? ", " + r.failed + " no se pudieron borrar" : ""));
            Util.history(a, "Basura", r.bytes, det.toString().trim());
            a.ui(() -> {
                running = null;
                lastResult = Util.size(r.bytes) + " liberados · " + Util.plural(r.ok, "elemento borrado", "elementos borrados")
                        + (r.failed > 0 ? " · " + r.failed + " no se pudieron borrar" : "");
                a.home.invalidate();
                scan();   // se vuelve a analizar para comprobar lo que queda
            });
        });
    }

    private View catCard(Junk.Cat c) {
        LinearLayout card = Ui.card(a, c.items.isEmpty() ? 0 : Ui.ACCENT_TEXT);
        LinearLayout top = Ui.row(a);
        CheckBox cb = Ui.check(a, c.selectedCount() > 0);
        cb.setEnabled(!c.items.isEmpty());
        cb.setOnClickListener(x -> {
            boolean on = cb.isChecked();
            if (c.id.equals("duplicados") && on) markCopies(c);
            else for (Junk.Item i : c.items) i.checked = on;
            a.refresh();
        });
        top.addView(cb);
        LinearLayout txt = Ui.col(a);
        txt.addView(Ui.text(a, c.title, 15, Ui.TEXT, true));
        String info = c.items.isEmpty() ? "Nada encontrado" :
                (c.id.equals("vacias") ? Util.plural(c.items.size(), "carpeta", "carpetas") : Util.plural(c.items.size(), "elemento", "elementos") + " · " + Util.size(c.total()))
                        + (c.selectedCount() > 0 && c.selectedCount() < c.items.size() ? " · " + c.selectedCount() + " marcados" : "");
        txt.addView(Ui.text(a, info, 13, c.items.isEmpty() ? Ui.FAINT : Ui.ACCENT_TEXT, true));
        top.addView(txt, Ui.weight(1));
        if (!c.items.isEmpty()) {
            TextView ver = Ui.ghost(a, c.expanded ? "Ocultar" : "Ver", x -> { c.expanded = !c.expanded; a.refresh(); });
            ver.setMinHeight(Ui.dp(a, 36));
            top.addView(ver);
        }
        card.addView(top);
        card.addView(Ui.gap(a, 4));
        card.addView(Ui.sub(a, c.desc));
        if (!c.expanded) return card;

        card.addView(Ui.divider(a));
        if (c.id.equals("duplicados")) {
            card.addView(Ui.buttons(a, Ui.ghost(a, "Marcar copias", x -> { markCopies(c); a.refresh(); }),
                    Ui.ghost(a, "Desmarcar todo", x -> { for (Junk.Item i : c.items) i.checked = false; a.refresh(); })));
            int limit = shown.getOrDefault(c.id, PAGE), n = 0, g = 0;
            for (List<Junk.Item> group : c.groups) {
                if (n >= limit) break;
                g++;
                TextView gh = Ui.label(a, "Grupo " + g + " · " + group.size() + " copias de " + Util.size(group.get(0).size), Ui.ACCENT_TEXT);
                gh.setPadding(0, Ui.dp(a, 10), 0, Ui.dp(a, 2));
                card.addView(gh);
                for (Junk.Item it : group) { card.addView(itemRow(it)); n++; }
            }
            if (n < c.items.size()) card.addView(more(c, c.items.size() - n));
        } else {
            int limit = shown.getOrDefault(c.id, PAGE), n = 0;
            for (Junk.Item it : c.items) {
                if (n++ >= limit) break;
                card.addView(itemRow(it));
            }
            if (c.items.size() > limit) card.addView(more(c, c.items.size() - limit));
        }
        return card;
    }

    private View more(Junk.Cat c, int left) {
        return Ui.buttons(a, Ui.ghost(a, "Mostrar más (" + left + " restantes)", x -> { shown.put(c.id, shown.getOrDefault(c.id, PAGE) + PAGE * 3); a.refresh(); }));
    }

    private static void markCopies(Junk.Cat c) {
        for (List<Junk.Item> g : c.groups) for (int i = 0; i < g.size(); i++) g.get(i).checked = i > 0;   // conserva la más antigua
    }

    private View itemRow(Junk.Item it) {
        LinearLayout r = Ui.row(a);
        r.setPadding(0, Ui.dp(a, 4), 0, Ui.dp(a, 4));
        CheckBox cb = Ui.check(a, it.checked);
        cb.setOnClickListener(x -> { it.checked = cb.isChecked(); a.refresh(); });
        r.addView(cb);
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, it.file.getName() + (it.dir ? "/" : ""), 13.5f, Ui.TEXT, false));
        t.addView(Ui.text(a, it.note, 12, Ui.SUB, false));
        r.addView(t, Ui.weight(1));
        if (it.size > 0) r.addView(Ui.text(a, Util.size(it.size), 12.5f, Ui.TEXT2, true));
        r.setOnClickListener(x -> { it.checked = !it.checked; a.refresh(); });
        r.setOnLongClickListener(x -> {
            a.confirm("Omitir siempre", "«" + it.file.getAbsolutePath() + "» no volverá a aparecer en los análisis ni se borrará en la limpieza automática. Puedes devolverlo desde Ajustes → Omitidos.",
                    "Omitir", false, () -> {
                        Set<String> s = Util.set(a, "omitidos");
                        s.add(it.file.getAbsolutePath());
                        Util.putSet(a, "omitidos", s);
                        for (Junk.Cat c : cats) c.items.removeIf(i -> i.file.equals(it.file));
                        for (Junk.Cat c : cats) for (List<Junk.Item> g : c.groups) g.removeIf(i -> i.file.equals(it.file));
                        a.refresh();
                    });
            return true;
        });
        return r;
    }

    List<Junk.Cat> cats() { return cats == null ? new ArrayList<>() : cats; }
}
