package com.afinador.movil;

import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.util.LruCache;
import android.util.Size;
import android.view.Gravity;
import android.view.View;
import android.widget.CheckBox;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Fotos y vídeos: cuadrícula de miniaturas por categoría; tocar marca, mantener pulsado abre. */
public class PhotoScreen implements MainActivity.Screen {
    private final MainActivity a;
    private List<Photos.Cat> cats;
    private Photos running;
    private final TextView status;
    private String lastResult;
    private final Map<String, Integer> shown = new HashMap<>();
    private static final int PAGE = 45;
    private final LruCache<Long, Bitmap> thumbs = new LruCache<Long, Bitmap>(24 * 1024 * 1024) {
        @Override protected int sizeOf(Long k, Bitmap b) { return b.getByteCount(); }
    };
    private final ExecutorService loader = Executors.newFixedThreadPool(2);

    PhotoScreen(MainActivity a) { this.a = a; status = Ui.sub(a, ""); }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);
        if (!Util.hasAllFiles()) {
            v.addView(a.permCard("Acceso a todos los archivos", "Para analizar y borrar fotos y vídeos.", a::askAllFiles));
            return v;
        }
        LinearLayout head = Ui.card(a, Ui.ACCENT_TEXT);
        head.addView(Ui.label(a, "Fotos y vídeos", Ui.SUB));
        head.addView(Ui.gap(a, 4));
        if (running != null) {
            status.setTextColor(Ui.SUB);
            head.addView(Ui.body(a, "Analizando fotos…"));
            head.addView(Ui.buttons(a, Ui.ghost(a, "Cancelar", x -> running.cancelled = true)));
            v.addView(head);
            v.addView(a.busyCard(status));
            return v;
        }
        if (cats == null) {
            head.addView(Ui.body(a, "Agrupa las fotos casi iguales, las que salieron mal, las capturas, lo que llegó por chat y los vídeos que más ocupan."));
            head.addView(Ui.sub(a, "No se marca nada solo: tú eliges. Mantén pulsada una miniatura para abrirla."));
            if (lastResult != null) { head.addView(Ui.gap(a, 6)); head.addView(Ui.text(a, lastResult, 14, Ui.GREEN_TEXT, true)); }
            head.addView(Ui.buttons(a, Ui.primary(a, "Analizar fotos", x -> scan())));
            v.addView(head);
            return v;
        }
        long sel = 0; int n = 0;
        Set<String> seen = new java.util.HashSet<>();
        for (Photos.Cat c : cats) for (Photos.Media m : c.items) if (m.checked && seen.add(m.path)) { sel += m.size; n++; }
        head.addView(Ui.kpi(a, Util.size(sel), Ui.ACCENT_TEXT));
        head.addView(Ui.sub(a, "seleccionado · " + Util.plural(n, "archivo", "archivos")));
        if (lastResult != null) { head.addView(Ui.gap(a, 6)); head.addView(Ui.text(a, lastResult, 14, Ui.GREEN_TEXT, true)); }
        final long fs = sel; final int fn = n;
        TextView del = Ui.danger(a, "Borrar", x -> a.confirm("Borrar " + Util.size(fs), "Se borrarán " + Util.plural(fn, "archivo", "archivos")
                + " de forma permanente. Si usas Google Fotos con copia de seguridad, las copias en la nube no se tocan.", "Borrar", true, this::delete));
        del.setEnabled(n > 0);
        head.addView(Ui.buttons(a, Ui.ghost(a, "Volver a analizar", x -> scan()), del));
        v.addView(head);
        for (Photos.Cat c : cats) v.addView(catCard(c));
        return v;
    }

    @Override
    public View dock() {
        if (cats == null || running != null) return null;
        long sel = 0; int n = 0;
        Set<String> seen = new java.util.HashSet<>();
        for (Photos.Cat c : cats) for (Photos.Media m : c.items) if (m.checked && seen.add(m.path)) { sel += m.size; n++; }
        if (n == 0) return null;
        final long fs = sel; final int fn = n;
        LinearLayout r = Ui.row(a);
        r.setPadding(0, Ui.dp(a, 8), 0, 0);
        r.addView(Ui.text(a, Util.size(sel) + " · " + Util.plural(n, "archivo", "archivos"), 14, Ui.TEXT, true), Ui.weight(1));
        r.addView(Ui.danger(a, "Borrar", x -> a.confirm("Borrar " + Util.size(fs), "Se borrarán " + Util.plural(fn, "archivo", "archivos")
                + " de forma permanente. Si usas Google Fotos con copia de seguridad, las copias en la nube no se tocan.", "Borrar", true, this::delete)));
        return r;
    }

    public void scan() {
        if (running != null || !Util.hasAllFiles()) { a.refresh(); return; }
        Photos p = new Photos();
        running = p; lastResult = null; shown.clear();
        status.setText("Preparando…");
        a.refresh();
        a.bg(() -> {
            List<Photos.Cat> r = p.scan(a, msg -> a.ui(() -> status.setText(msg)));
            a.ui(() -> {
                running = null;
                cats = p.cancelled ? null : r;
                if (p.cancelled) lastResult = "Análisis cancelado.";
                if ("fotos".equals(a.current())) a.refresh();
            });
        });
    }

    private void delete() {
        List<Photos.Cat> l = cats;
        running = new Photos();
        status.setText("Borrando…");
        a.refresh();
        a.bg(() -> {
            Photos.Result r = Photos.delete(a, l, msg -> a.ui(() -> status.setText(msg)));
            Util.log(a, "Fotos: " + r.ok + " borradas, " + Util.size(r.bytes));
            Util.history(a, "Fotos", r.bytes, Util.plural(r.ok, "archivo", "archivos"));
            a.ui(() -> {
                running = null;
                lastResult = Util.size(r.bytes) + " liberados · " + Util.plural(r.ok, "archivo borrado", "archivos borrados")
                        + (r.failed > 0 ? " · " + r.failed + " no se pudieron borrar" : "");
                scan();
            });
        });
    }

    private View catCard(Photos.Cat c) {
        LinearLayout card = Ui.card(a, c.items.isEmpty() ? 0 : Ui.ACCENT_TEXT);
        LinearLayout top = Ui.row(a);
        CheckBox cb = Ui.check(a, c.selectedCount() > 0);
        cb.setEnabled(!c.items.isEmpty());
        cb.setOnClickListener(x -> {
            if (cb.isChecked() && c.id.equals("similares")) markCopies(c);
            else for (Photos.Media m : c.items) m.checked = cb.isChecked();
            a.refresh();
        });
        top.addView(cb);
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, c.title, 15, Ui.TEXT, true));
        t.addView(Ui.text(a, c.items.isEmpty() ? "Nada encontrado" : Util.plural(c.items.size(), "archivo", "archivos") + " · " + Util.size(c.total())
                + (c.selectedCount() > 0 ? " · " + c.selectedCount() + " marcados" : ""), 13, c.items.isEmpty() ? Ui.FAINT : Ui.ACCENT_TEXT, true));
        top.addView(t, Ui.weight(1));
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
        int limit = shown.getOrDefault(c.id, PAGE);
        if (c.id.equals("similares")) {
            card.addView(Ui.buttons(a, Ui.ghost(a, "Marcar copias", x -> { markCopies(c); a.refresh(); }),
                    Ui.ghost(a, "Desmarcar todo", x -> { for (Photos.Media m : c.items) m.checked = false; a.refresh(); })));
            int n = 0, g = 0;
            for (List<Photos.Media> group : c.groups) {
                if (n >= limit) break;
                g++;
                TextView gh = Ui.label(a, "Grupo " + g + " · " + group.size() + " fotos", Ui.ACCENT_TEXT);
                gh.setPadding(0, Ui.dp(a, 10), 0, Ui.dp(a, 4));
                card.addView(gh);
                card.addView(grid(group, group.size()));
                n += group.size();
            }
            if (n < c.items.size()) card.addView(more(c, c.items.size() - n));
        } else {
            card.addView(grid(c.items, limit));
            if (c.items.size() > limit) card.addView(more(c, c.items.size() - limit));
        }
        return card;
    }

    private View more(Photos.Cat c, int left) {
        return Ui.buttons(a, Ui.ghost(a, "Mostrar más (" + left + " restantes)", x -> { shown.put(c.id, shown.getOrDefault(c.id, PAGE) + PAGE * 2); a.refresh(); }));
    }

    private static void markCopies(Photos.Cat c) {
        for (List<Photos.Media> g : c.groups) {
            Photos.Media best = g.get(0);
            for (Photos.Media m : g) if (m.sharp > best.sharp) best = m;
            for (Photos.Media m : g) m.checked = m != best;
        }
    }

    private View grid(List<Photos.Media> items, int limit) {
        LinearLayout col = Ui.col(a);
        int cols = 3, gap = Ui.dp(a, 4);
        int width = a.getResources().getDisplayMetrics().widthPixels - Ui.dp(a, 24 + 32);
        int cell = (width - gap * (cols - 1)) / cols;
        LinearLayout row = null;
        int n = Math.min(limit, items.size());
        for (int i = 0; i < n; i++) {
            if (i % cols == 0) {
                row = Ui.row(a);
                row.setGravity(Gravity.TOP);
                LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
                lp.bottomMargin = gap;
                col.addView(row, lp);
            }
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(cell, -2);
            if (i % cols > 0) lp.leftMargin = gap;
            row.addView(cell(items.get(i), cell), lp);
        }
        return col;
    }

    private View cell(Photos.Media m, int size) {
        LinearLayout box = Ui.col(a);
        FrameLayout f = new FrameLayout(a);
        ImageView iv = new ImageView(a);
        iv.setScaleType(ImageView.ScaleType.CENTER_CROP);
        iv.setBackgroundColor(Ui.TRACK);
        f.addView(iv, new FrameLayout.LayoutParams(size, size));
        Bitmap b = thumbs.get(m.id);
        if (b != null) iv.setImageBitmap(b);
        else loader.execute(() -> {
            try {
                Bitmap t = a.getContentResolver().loadThumbnail(m.uri, new Size(256, 256), null);
                thumbs.put(m.id, t);
                a.ui(() -> iv.setImageBitmap(t));
            } catch (Exception ignored) {}
        });
        // Marco de selección
        View frame = new View(a);
        GradientDrawable fd = new GradientDrawable();
        fd.setColor(m.checked ? Ui.alpha(Ui.DANGER, 0x40) : Color.TRANSPARENT);
        fd.setStroke(Ui.dp(a, m.checked ? 3 : 0), Ui.DANGER);
        frame.setBackground(fd);
        f.addView(frame, new FrameLayout.LayoutParams(size, size));
        TextView mark = Ui.badge(a, m.checked ? "BORRAR" : (m.video ? "VÍDEO" : Util.size(m.size)), m.checked ? Ui.ON_DANGER : Color.WHITE);
        GradientDrawable md = new GradientDrawable();
        md.setColor(m.checked ? Ui.DANGER : 0x99000000);
        mark.setBackground(md);
        FrameLayout.LayoutParams mlp = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.START);
        f.addView(mark, mlp);
        box.addView(f);
        TextView note = Ui.text(a, m.note, 10.5f, Ui.SUB, false);
        note.setPadding(0, Ui.dp(a, 2), 0, 0);
        box.addView(note);
        f.setOnClickListener(x -> { m.checked = !m.checked; a.refresh(); });
        f.setOnLongClickListener(x -> {
            Intent i = new Intent(Intent.ACTION_VIEW);
            i.setDataAndType(m.uri, m.video ? "video/*" : "image/*");
            i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            try { a.startActivity(i); } catch (Exception e) { a.toast("No hay ninguna app para abrirla"); }
            return true;
        });
        return box;
    }
}
