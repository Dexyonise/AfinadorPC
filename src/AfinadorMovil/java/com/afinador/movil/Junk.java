package com.afinador.movil;

import android.content.Context;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.media.MediaScannerConnection;

import java.io.File;
import java.io.FileInputStream;
import java.io.RandomAccessFile;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.regex.Pattern;

/**
 * Archivos basura del almacenamiento compartido. Un solo recorrido de /storage/emulated/0
 * (Android/data y Android/obb quedan fuera: Android 11+ no deja entrar ahí).
 * Nada se borra sin que el usuario lo vea y lo marque, salvo en la limpieza automática,
 * que solo usa las categorías que el usuario eligió para ella.
 */
public final class Junk {

    public static final class Item {
        public final File file;
        public long size;
        public final long mtime;
        public String note;
        public boolean checked;
        public final boolean dir;
        Item(File f, long size, boolean dir, String note, boolean checked) {
            this.file = f; this.size = size; this.dir = dir; this.note = note; this.checked = checked;
            this.mtime = f.lastModified();
        }
    }

    public static final class Cat {
        public final String id, title, desc;
        public final boolean autoAllowed;     // se puede usar en la limpieza automática
        public final boolean autoDefault;     // marcada por defecto en la limpieza automática
        public final List<Item> items = new ArrayList<>();
        public final List<List<Item>> groups = new ArrayList<>();   // solo duplicados
        public boolean expanded;
        Cat(String id, String title, String desc, boolean autoAllowed, boolean autoDefault) {
            this.id = id; this.title = title; this.desc = desc; this.autoAllowed = autoAllowed; this.autoDefault = autoDefault;
        }
        public long total() { long t = 0; for (Item i : items) t += i.size; return t; }
        public long selected() { long t = 0; for (Item i : items) if (i.checked) t += i.size; return t; }
        public int selectedCount() { int n = 0; for (Item i : items) if (i.checked) n++; return n; }
    }

    public interface Progress { void on(String msg); }

    /** Categorías en el orden en que se muestran. */
    public static List<Cat> newCats() {
        List<Cat> l = new ArrayList<>();
        l.add(new Cat("miniaturas", "Vistas previas", "Copias pequeñas de tus fotos y vídeos. La galería las crea otra vez cuando las necesita.", true, true));
        l.add(new Cat("papelera", "Ya en la papelera", "Fotos y archivos que borraste desde la galería o Files. Android los elimina a los 30 días.", true, true));
        l.add(new Cat("registros", "Registros y restos sueltos", "Archivos .log y .tmp, y los que dejan Windows y Mac (Thumbs.db, desktop.ini, .DS_Store), sin cambios en las últimas 24 horas.", true, true));
        l.add(new Cat("vacias", "Carpetas sin nada dentro", "Se respetan las carpetas habituales del teléfono y las de las apps (Android/).", true, true));
        l.add(new Cat("residuos", "Lo que dejaron apps que ya no tienes", "Carpetas con el nombre de una app desinstalada, en la raíz y en Android/media.", true, false));
        l.add(new Cat("apk", "Instaladores APK", "Archivos para instalar apps. Se marcan solos los de apps que ya tienes puestas.", true, true));
        l.add(new Cat("descargas", "Carpeta Download", "Todo lo que has descargado. Míralo bien antes de borrar.", false, false));
        l.add(new Cat("grandes", "Lo que más ocupa", "Archivos de más de 50 MB, empezando por el mayor.", false, false));
        l.add(new Cat("duplicados", "Archivos repetidos", "Tienen el mismo contenido, comprobado con MD5. «Marcar copias» deja el más antiguo de cada grupo.", false, false));
        return l;
    }

    public static Cat find(List<Cat> cats, String id) {
        for (Cat c : cats) if (c.id.equals(id)) return c;
        return null;
    }

    private static final Pattern PKG = Pattern.compile("^[a-z][a-z0-9_]*(\\.[a-z0-9_]+){1,}$");
    private static final Set<String> STD = new HashSet<>(Arrays.asList(
            "android", "dcim", "pictures", "music", "movies", "download", "documents", "alarms", "notifications",
            "ringtones", "podcasts", "audiobooks", "recordings"));
    private static final long LARGE = 50L * 1024 * 1024;
    private static final long DUPE_MIN = 64L * 1024;

    private final Context ctx;
    private final PackageManager pm;
    private final Set<String> ignored;
    private final long keepMs;
    private final List<Cat> cats;
    private final Map<Long, List<File>> bySize = new HashMap<>();
    private final String rootPath;
    private int files;
    private Progress progress;
    private long lastReport;
    public volatile boolean cancelled;

    /** keepDays: no listar archivos modificados en los últimos N días (demora). */
    public Junk(Context ctx, int keepDays) {
        this.ctx = ctx;
        this.pm = ctx.getPackageManager();
        this.ignored = Util.set(ctx, "omitidos");
        this.keepMs = keepDays * 86400000L;
        this.cats = newCats();
        this.rootPath = Util.root().getAbsolutePath();
    }

    public List<Cat> scan(Progress p) {
        progress = p;
        File root = Util.root();
        walk(root, 0);
        residuals(root);
        if (!cancelled) duplicates();
        for (Cat c : cats) {
            if (c.id.equals("duplicados")) continue;
            Collections.sort(c.items, (a, b) -> Long.compare(b.size, a.size));
        }
        return cats;
    }

    private boolean old(File f) { return keepMs <= 0 || System.currentTimeMillis() - f.lastModified() >= keepMs; }

    private void report(String s) {
        long now = System.currentTimeMillis();
        if (progress != null && now - lastReport > 150) { lastReport = now; progress.on(s); }
    }

    /** Devuelve true si la carpeta no contiene ningún archivo (recursivamente). */
    private boolean walk(File dir, int depth) {
        if (cancelled) return false;
        File[] list = dir.listFiles();
        if (list == null) return false;
        String rel = rel(dir);
        boolean empty = true;
        for (File f : list) {
            String path = f.getAbsolutePath();
            if (ignored.contains(path)) { empty = false; continue; }
            if (f.isDirectory()) {
                String r = rel(f).toLowerCase(Locale.ROOT);
                if (r.equals("android/data") || r.equals("android/obb")) { empty = false; continue; }
                if (f.getName().equals(".thumbnails")) {
                    long s = du(f);
                    if (s > 0) add("miniaturas", new Item(f, s, true, rel(f), true));
                    empty = false;
                    continue;
                }
                boolean sub = walk(f, depth + 1);
                if (sub && !isStandard(f)) {
                    add("vacias", new Item(f, 0, true, rel(f), true));
                    // al marcar la carpeta padre como vacía, se quitan las hijas ya añadidas
                } else if (!sub) empty = false;
                if (sub && isStandard(f)) empty = false;
            } else {
                empty = false;
                file(f, rel);
            }
        }
        if (empty && depth > 0) {
            // Si una carpeta entera está vacía, se listan solo las de nivel superior:
            Cat v = find(cats, "vacias");
            String prefix = dir.getAbsolutePath() + "/";
            v.items.removeIf(i -> i.file.getAbsolutePath().startsWith(prefix));
        }
        return empty;
    }

    private boolean isStandard(File f) {
        String r = rel(f).toLowerCase(Locale.ROOT);
        // Dentro de Android/ todo es estructura de las apps: la vuelven a crear, no se listan como vacías
        if (r.equals("android") || r.startsWith("android/")) return true;
        return !r.contains("/") && STD.contains(r);
    }

    private String rel(File f) {
        String p = f.getAbsolutePath();
        return p.length() > rootPath.length() ? p.substring(rootPath.length() + 1) : "";
    }

    private void file(File f, String relDir) {
        files++;
        if ((files & 63) == 0) report("Analizando " + files + " archivos…\n" + relDir);
        String name = f.getName();
        String low = name.toLowerCase(Locale.ROOT);
        long size = f.length();
        boolean old = old(f);

        if (name.startsWith(".trashed-")) {
            add("papelera", new Item(f, size, false, trashName(name), true));
            return;   // los de la papelera no cuentan para otras categorías
        }
        // Temporales: nunca los de las últimas 24 h (pueden estar en uso, p. ej. un envío de WhatsApp)
        boolean idle = System.currentTimeMillis() - f.lastModified() >= 86400000L;
        if (old && idle && (low.endsWith(".log") || low.endsWith(".tmp") || low.endsWith(".temp")
                || low.equals("thumbs.db") || low.equals(".ds_store") || low.equals("desktop.ini"))) {
            add("registros", new Item(f, size, false, relDir, true));
        }
        if (low.endsWith(".apk") && old) apk(f, size);
        if (old && relDir.toLowerCase(Locale.ROOT).startsWith("download")) add("descargas", new Item(f, size, false, relDir + " · " + Util.ago(f.lastModified()), false));
        if (size >= LARGE && old) add("grandes", new Item(f, size, false, relDir + " · " + Util.ago(f.lastModified()), false));
        if (size >= DUPE_MIN && !name.startsWith(".")) {
            List<File> l = bySize.get(size);
            if (l == null) { l = new ArrayList<>(2); bySize.put(size, l); }
            l.add(f);
        }
    }

    private static String trashName(String name) {
        // .trashed-<caducidad>-<nombre original>
        String[] p = name.split("-", 3);
        return p.length == 3 ? p[2] : name;
    }

    private void apk(File f, long size) {
        String note; boolean check;
        PackageInfo info = null;
        try { info = pm.getPackageArchiveInfo(f.getAbsolutePath(), 0); } catch (Exception ignored) {}
        if (info == null) { note = "APK dañado o incompleto"; check = true; }
        else {
            try {
                PackageInfo inst = pm.getPackageInfo(info.packageName, 0);
                if (inst.getLongVersionCode() >= info.getLongVersionCode()) { note = "Ya instalada (" + info.packageName + ")"; check = true; }
                else { note = "Versión más nueva que la instalada (" + info.packageName + ")"; check = false; }
            } catch (PackageManager.NameNotFoundException e) {
                note = "No instalada (" + info.packageName + ")"; check = false;
            }
        }
        add("apk", new Item(f, size, false, note, check));
    }

    private void residuals(File root) {
        List<File> cand = new ArrayList<>();
        File[] top = root.listFiles();
        if (top != null) cand.addAll(Arrays.asList(top));
        File[] media = new File(root, "Android/media").listFiles();
        if (media != null) cand.addAll(Arrays.asList(media));
        for (File d : cand) {
            if (!d.isDirectory() || ignored.contains(d.getAbsolutePath())) continue;
            String n = d.getName();
            if (!PKG.matcher(n).matches()) continue;
            if (installed(n)) continue;
            long s = du(d);
            add("residuos", new Item(d, s, true, rel(d), true));
        }
    }

    private boolean installed(String pkg) {
        try { pm.getPackageInfo(pkg, PackageManager.MATCH_UNINSTALLED_PACKAGES); return true; }
        catch (PackageManager.NameNotFoundException e) { return false; }
    }

    private void duplicates() {
        Cat c = find(cats, "duplicados");
        int done = 0, total = 0;
        for (List<File> l : bySize.values()) if (l.size() > 1) total += l.size();
        List<Long> sizes = new ArrayList<>(bySize.keySet());
        Collections.sort(sizes, Collections.reverseOrder());
        for (Long size : sizes) {
            List<File> l = bySize.get(size);
            if (l.size() < 2) continue;
            if (cancelled) return;
            // 1) huella rápida (primeros y últimos 64 KB); 2) MD5 completo para confirmar
            Map<String, List<File>> quick = new LinkedHashMap<>();
            for (File f : l) {
                done++;
                report("Buscando duplicados " + done + "/" + total + "…\n" + rel(f.getParentFile()));
                String h = quickHash(f, size);
                if (h == null) continue;
                List<File> q = quick.get(h);
                if (q == null) { q = new ArrayList<>(); quick.put(h, q); }
                q.add(f);
            }
            for (List<File> q : quick.values()) {
                if (q.size() < 2) continue;
                Map<String, List<File>> full = new LinkedHashMap<>();
                for (File f : q) {
                    String h = size <= 128 * 1024 ? "q" : fullHash(f);
                    if (h == null) continue;
                    List<File> g = full.get(h);
                    if (g == null) { g = new ArrayList<>(); full.put(h, g); }
                    g.add(f);
                }
                for (List<File> g : full.values()) {
                    if (g.size() < 2) continue;
                    Collections.sort(g, (a, b) -> Long.compare(a.lastModified(), b.lastModified()));
                    List<Item> group = new ArrayList<>();
                    for (int i = 0; i < g.size(); i++) {
                        Item it = new Item(g.get(i), size, false, rel(g.get(i).getParentFile()) + " · " + Util.ago(g.get(i).lastModified()) + (i == 0 ? " · la más antigua" : ""), false);
                        group.add(it);
                        c.items.add(it);
                    }
                    c.groups.add(group);
                }
            }
        }
    }

    private static String quickHash(File f, long size) {
        try (RandomAccessFile r = new RandomAccessFile(f, "r")) {
            MessageDigest md = MessageDigest.getInstance("MD5");
            byte[] buf = new byte[(int) Math.min(65536, size)];
            r.readFully(buf); md.update(buf);
            if (size > 65536) { r.seek(size - buf.length); r.readFully(buf); md.update(buf); }
            return hex(md.digest());
        } catch (Exception e) { return null; }
    }

    private static String fullHash(File f) {
        try (FileInputStream in = new FileInputStream(f)) {
            MessageDigest md = MessageDigest.getInstance("MD5");
            byte[] buf = new byte[256 * 1024]; int n;
            while ((n = in.read(buf)) > 0) md.update(buf, 0, n);
            return hex(md.digest());
        } catch (Exception e) { return null; }
    }

    private static String hex(byte[] b) {
        StringBuilder sb = new StringBuilder();
        for (byte x : b) sb.append(String.format("%02x", x));
        return sb.toString();
    }

    private void add(String cat, Item it) { find(cats, cat).items.add(it); }

    public static long du(File f) {
        if (f.isFile()) return f.length();
        long t = 0;
        File[] l = f.listFiles();
        if (l != null) for (File x : l) t += du(x);
        return t;
    }

    // ---------- Borrado ----------

    public static final class Result { public long bytes; public int ok, failed; }

    /** Borra los elementos marcados de las categorías dadas (sin repetir rutas). */
    public static Result delete(Context ctx, List<Cat> cats, Progress p) {
        Result r = new Result();
        Set<String> seen = new HashSet<>();
        List<String> scan = new ArrayList<>();
        int total = 0;
        for (Cat c : cats) total += c.selectedCount();
        int n = 0;
        for (Cat c : cats) {
            for (Item it : c.items) {
                if (!it.checked) continue;
                String path = it.file.getAbsolutePath();
                if (!seen.add(path)) continue;
                n++;
                if (p != null && (n & 15) == 0) p.on("Borrando " + n + "/" + total + "…");
                if (!it.file.exists()) continue;
                long s = it.dir ? du(it.file) : it.file.length();
                boolean ok = it.dir ? rm(it.file, scan) : it.file.delete();
                if (ok && !it.file.exists()) { r.ok++; r.bytes += s; if (!it.dir) scan.add(path); }
                else r.failed++;
            }
        }
        // Avisar a MediaStore para que la galería no muestre huecos
        if (!scan.isEmpty()) {
            for (int i = 0; i < scan.size(); i += 200) {
                List<String> part = scan.subList(i, Math.min(scan.size(), i + 200));
                MediaScannerConnection.scanFile(ctx, part.toArray(new String[0]), null, null);
            }
        }
        return r;
    }

    private static boolean rm(File f, List<String> scan) {
        if (f.isDirectory()) {
            File[] l = f.listFiles();
            if (l != null) for (File x : l) rm(x, scan);
        } else scan.add(f.getAbsolutePath());
        return f.delete();
    }
}
