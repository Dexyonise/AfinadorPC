package com.afinador.movil;

import android.content.ContentResolver;
import android.content.ContentUris;
import android.content.Context;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.provider.MediaStore;
import android.util.Size;

import java.io.File;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/**
 * Fotos y vídeos: similares, de mala calidad (borrosas u oscuras), capturas de pantalla,
 * imágenes de chats y vídeos grandes. Solo marca; el usuario elige qué borrar.
 */
public final class Photos {

    public static final class Media {
        public long id;
        public Uri uri;
        public String path, relPath;
        public long size, taken;
        public boolean video, checked;
        public double sharp = -1, bright = -1;
        public long hash;
        public String note = "";
    }

    public static final class Cat {
        public final String id, title, desc;
        public final List<Media> items = new ArrayList<>();
        public final List<List<Media>> groups = new ArrayList<>();
        public boolean expanded;
        Cat(String id, String title, String desc) { this.id = id; this.title = title; this.desc = desc; }
        public long total() { long t = 0; for (Media m : items) t += m.size; return t; }
        public long selected() { long t = 0; for (Media m : items) if (m.checked) t += m.size; return t; }
        public int selectedCount() { int n = 0; for (Media m : items) if (m.checked) n++; return n; }
    }

    public interface Progress { void on(String msg); }

    public static final double BLUR = 45, DARK = 28;   // umbrales: varianza del laplaciano y brillo medio (0-255)
    private static final long BIG_VIDEO = 100L * 1024 * 1024;
    private static final long SIMILAR_WINDOW = 10 * 60 * 1000L;
    private static final int SIMILAR_BITS = 10;

    public volatile boolean cancelled;

    public List<Cat> scan(Context ctx, Progress p) {
        Cat similar = new Cat("similares", "Fotos casi iguales", "Tomadas una tras otra. «Marcar copias» deja la más nítida de cada grupo.");
        Cat bad = new Cat("malas", "Fotos borrosas u oscuras", "Fotos de la cámara que no parecen haber salido bien. Míralas antes de borrar: el análisis puede equivocarse.");
        Cat shots = new Cat("capturas", "Capturas de pantalla", "Todas, empezando por la más antigua.");
        Cat chats = new Cat("chats", "Recibidas y enviadas en chats", "Fotos, vídeos y GIF de WhatsApp, Telegram y otras apps de mensajes.");
        Cat videos = new Cat("videos", "Vídeos que más ocupan", "Los de más de 100 MB.");
        List<Cat> out = new ArrayList<>();
        out.add(similar); out.add(bad); out.add(shots); out.add(chats); out.add(videos);

        List<Media> camera = new ArrayList<>();
        Set ignored = new Set(Util.set(ctx, "omitidos"));
        for (Media m : query(ctx, false)) {
            if (ignored.has(m.path)) continue;
            String rp = m.relPath.toLowerCase(Locale.ROOT);
            if (rp.contains("screenshot") || rp.contains("captura")) { m.note = Util.ago(m.taken); shots.items.add(m); }
            else if (isChat(rp)) { m.note = m.relPath + " · " + Util.ago(m.taken); chats.items.add(m); }
            else if (rp.startsWith("dcim/")) camera.add(m);
        }
        for (Media m : query(ctx, true)) {
            if (ignored.has(m.path)) continue;
            String rp = m.relPath.toLowerCase(Locale.ROOT);
            if (isChat(rp)) { m.note = m.relPath + " · " + Util.ago(m.taken); chats.items.add(m); }
            else if (m.size >= BIG_VIDEO) { m.note = m.relPath + " · " + Util.ago(m.taken); videos.items.add(m); }
        }
        Collections.sort(shots.items, (a, b) -> Long.compare(a.taken, b.taken));
        Collections.sort(chats.items, (a, b) -> Long.compare(b.size, a.size));
        Collections.sort(videos.items, (a, b) -> Long.compare(b.size, a.size));

        // Análisis de las fotos de la cámara (miniatura de 256 px)
        Collections.sort(camera, (a, b) -> Long.compare(a.taken, b.taken));
        ContentResolver cr = ctx.getContentResolver();
        int i = 0;
        for (Media m : camera) {
            if (cancelled) return out;
            i++;
            if (p != null) p.on("Analizando fotos " + i + "/" + camera.size() + "…");
            try {
                Bitmap b = cr.loadThumbnail(m.uri, new Size(256, 256), null);
                analyze(m, b);
                b.recycle();
            } catch (Exception ignoredE) {}
        }
        for (Media m : camera) {
            if (m.sharp < 0) continue;
            boolean blurry = m.sharp < BLUR, dark = m.bright < DARK;
            if (blurry || dark) {
                m.note = (blurry && dark ? "Borrosa y oscura" : blurry ? "Borrosa" : "Muy oscura") + " · " + Util.ago(m.taken);
                bad.items.add(m);
            }
        }
        // Similares: fotos consecutivas (≤ 10 min) con huella perceptiva cercana
        List<Media> cur = new ArrayList<>();
        for (Media m : camera) {
            if (m.sharp < 0) continue;
            if (!cur.isEmpty()) {
                Media last = cur.get(cur.size() - 1);
                if (m.taken - last.taken <= SIMILAR_WINDOW && Long.bitCount(m.hash ^ last.hash) <= SIMILAR_BITS) { cur.add(m); continue; }
                closeGroup(cur, similar);
            }
            cur = new ArrayList<>();
            cur.add(m);
        }
        closeGroup(cur, similar);
        return out;
    }

    private static void closeGroup(List<Media> g, Cat similar) {
        if (g.size() < 2) return;
        Media best = g.get(0);
        for (Media m : g) if (m.sharp > best.sharp) best = m;
        List<Media> copy = new ArrayList<>();
        for (Media m : g) {
            Media c = m;   // mismo objeto: si también está en «mala calidad», marcarlo en un sitio lo marca en ambos
            c.note = (m == best ? "La más nítida · " : "") + Util.ago(m.taken);
            copy.add(c);
            similar.items.add(c);
        }
        similar.groups.add(copy);
    }

    private static boolean isChat(String rp) {
        return rp.contains("whatsapp") || rp.contains("telegram") || rp.contains("signal") || rp.contains("messenger")
                || rp.contains("discord") || rp.contains("instagram");
    }

    private static List<Media> query(Context ctx, boolean video) {
        List<Media> l = new ArrayList<>();
        Uri coll = video ? MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL)
                : MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL);
        String[] cols = {MediaStore.MediaColumns._ID, MediaStore.MediaColumns.DATA, MediaStore.MediaColumns.SIZE,
                MediaStore.MediaColumns.DATE_TAKEN, MediaStore.MediaColumns.DATE_MODIFIED, MediaStore.MediaColumns.RELATIVE_PATH};
        try (Cursor c = ctx.getContentResolver().query(coll, cols, null, null, null)) {
            if (c == null) return l;
            while (c.moveToNext()) {
                Media m = new Media();
                m.id = c.getLong(0);
                m.uri = ContentUris.withAppendedId(coll, m.id);
                m.path = c.getString(1);
                m.size = c.getLong(2);
                long taken = c.getLong(3);
                m.taken = taken > 0 ? taken : c.getLong(4) * 1000L;
                String rp = c.getString(5);
                m.relPath = rp == null ? "" : rp;
                m.video = video;
                if (m.path != null) l.add(m);
            }
        } catch (Exception ignored) {}
        return l;
    }

    /** Nitidez (varianza del laplaciano), brillo medio y dHash de 64 bits. */
    static void analyze(Media m, Bitmap src) {
        int W = 128, H = 128;
        Bitmap s = Bitmap.createScaledBitmap(src, W, H, true);
        int[] px = new int[W * H];
        s.getPixels(px, 0, W, 0, 0, W, H);
        if (s != src) s.recycle();
        double[] g = new double[W * H];
        double sum = 0;
        for (int i = 0; i < px.length; i++) {
            int c = px[i];
            double y = 0.299 * ((c >> 16) & 255) + 0.587 * ((c >> 8) & 255) + 0.114 * (c & 255);
            g[i] = y; sum += y;
        }
        m.bright = sum / g.length;
        double ls = 0, ls2 = 0; int n = 0;
        for (int y = 1; y < H - 1; y++) for (int x = 1; x < W - 1; x++) {
            double v = g[(y - 1) * W + x] + g[(y + 1) * W + x] + g[y * W + x - 1] + g[y * W + x + 1] - 4 * g[y * W + x];
            ls += v; ls2 += v * v; n++;
        }
        double mean = ls / n;
        m.sharp = ls2 / n - mean * mean;
        // dHash: 9x8 en gris, compara vecinos horizontales
        long h = 0; int bit = 0;
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) {
            double a = cell(g, W, H, x, y), b = cell(g, W, H, x + 1, y);
            if (a > b) h |= 1L << bit;
            bit++;
        }
        m.hash = h;
    }

    private static double cell(double[] g, int W, int H, int cx, int cy) {
        int x0 = cx * W / 9, x1 = (cx + 1) * W / 9, y0 = cy * H / 8, y1 = (cy + 1) * H / 8;
        double s = 0; int n = 0;
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) { s += g[y * W + x]; n++; }
        return n == 0 ? 0 : s / n;
    }

    public static final class Result { public long bytes; public int ok, failed; }

    public static Result delete(Context ctx, List<Cat> cats, Progress p) {
        Result r = new Result();
        java.util.HashSet<String> seen = new java.util.HashSet<>();
        List<String> scan = new ArrayList<>();
        for (Cat c : cats) for (Media m : c.items) {
            if (!m.checked || !seen.add(m.path)) continue;
            if (p != null) p.on("Borrando " + seen.size() + "…");
            File f = new File(m.path);
            boolean ok = !f.exists() || f.delete();
            if (ok) {
                try { ctx.getContentResolver().delete(m.uri, null, null); } catch (Exception ignored) {}
                r.ok++; r.bytes += m.size; scan.add(m.path);
            } else r.failed++;
        }
        if (!scan.isEmpty()) MediaScannerConnection.scanFile(ctx, scan.toArray(new String[0]), null, null);
        return r;
    }

    /** Envoltorio mínimo para no importar java.util.Set con el mismo nombre que la clase interna. */
    private static final class Set {
        final java.util.Set<String> s;
        Set(java.util.Set<String> s) { this.s = s; }
        boolean has(String v) { return s.contains(v); }
    }
}
