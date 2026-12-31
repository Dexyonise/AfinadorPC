package com.afinador.movil;

import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.drawable.Drawable;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;
import java.io.FileWriter;
import java.text.Collator;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Apps de fábrica (bloatware y telemetría), apps que arrancan con el teléfono y la cola
 * de apps que se quitan o reinstalan desde el PC (Android no deja a una app desinstalar
 * apps de fábrica; con adb sí: «pm uninstall --user 0», reversible con «install-existing»).
 */
final class Factory {
    private Factory() {}

    static final int SAFE = 0, CAREFUL = 1, UNKNOWN = 2;

    /** Catálogo: paquete → {nombre, qué hace, riesgo}. Solo se muestran las que están en el teléfono. */
    static final Map<String, Object[]> CATALOG = new LinkedHashMap<>();
    private static void cat(String pkg, String name, String what, int risk) { CATALOG.put(pkg, new Object[]{name, what, risk}); }
    static {
        // Telemetría y diagnóstico
        cat("com.sonyericsson.idd.agent", "Diagnóstico de Sony (IDD)", "Recoge datos de uso y fallos del teléfono y los envía a Sony.", SAFE);
        cat("com.sonymobile.gotaidd.service", "Envío de diagnóstico de Sony", "Sube a Sony los datos que recoge el diagnóstico IDD.", SAFE);
        cat("com.sonymobile.btidd", "Diagnóstico Bluetooth de Sony", "Registra el uso del Bluetooth para Sony.", SAFE);
        cat("com.sonyericsson.crashmonitor", "Monitor de fallos de Sony", "Envía a Sony los informes de cierres y fallos.", SAFE);
        cat("com.sonymobile.dropbox.system", "Observador de registros de Sony", "Vigila los registros de fallos del sistema para enviarlos a Sony. No tiene nada que ver con la app Dropbox.", SAFE);
        cat("com.sonyericsson.devicemonitor", "Monitor del dispositivo de Sony", "Recoge estadísticas del teléfono para Sony.", CAREFUL);
        cat("com.qualcomm.qti.devicestatisticsservice", "Estadísticas de Qualcomm", "Recoge estadísticas de uso del chip para el fabricante.", SAFE);
        cat("com.google.android.feedback", "Informes de fallos de Google", "Envía a Google los informes cuando una app se cierra de golpe.", SAFE);
        cat("com.google.mainline.telemetry", "Telemetría de módulos de Google", "Envía a Google datos de los módulos del sistema. Puede que Android no deje quitarla.", CAREFUL);
        // Meta / Facebook preinstalado
        cat("com.facebook.services", "Meta Services", "Servicio de Facebook preinstalado: funciona en segundo plano aunque no uses Facebook.", SAFE);
        cat("com.facebook.system", "Meta App Installer", "Instala y actualiza apps de Meta sin pasar por la Play Store.", SAFE);
        cat("com.facebook.appmanager", "Meta App Manager", "Actualiza las apps de Meta en segundo plano.", SAFE);
        cat("com.facebook.katana", "Facebook", "La app de Facebook preinstalada. Quítala si no la usas.", SAFE);
        // Promociones y demos
        cat("com.netflix.partner.activation", "Activación de Netflix", "Componente de fábrica de Netflix que la mantiene preparada.", SAFE);
        cat("com.netflix.mediaclient", "Netflix", "La app de Netflix preinstalada.", SAFE);
        cat("com.sonymobile.retaildemo", "Demo de tienda de Sony", "Modo de demostración para las tiendas.", SAFE);
        cat("com.sonymobile.support", "Soporte de Xperia", "App de ayuda y pruebas del teléfono de Sony.", SAFE);
        cat("com.sonymobile.infoapp", "Información de Xperia", "Avisos y promociones de Sony.", SAFE);
        cat("com.google.android.apps.subscriptions.red", "Google One", "Suscripción de almacenamiento de Google. Quítala si no la pagas.", SAFE);
        cat("com.google.android.apps.tachyon", "Google Meet (Duo)", "Videollamadas de Google.", SAFE);
        cat("com.google.android.videos", "Google TV", "Tienda de películas de Google.", SAFE);
        cat("com.google.android.apps.podcasts", "Google Podcasts", "App de pódcast de Google (ya retirada por Google).", SAFE);
        cat("com.google.android.apps.youtube.music", "YouTube Music", "Música de YouTube. Quítala si no la usas.", SAFE);
        cat("com.google.ar.lens", "Google Lens", "Búsqueda con la cámara. Quítala si no la usas.", SAFE);
        cat("com.sonyericsson.music", "Música de Sony", "Reproductor de música de Sony.", SAFE);
        cat("com.sonymobile.pip", "Imagen en imagen de Sony", "Ventana flotante de vídeo de Sony.", CAREFUL);
        // Predicción y extras de Sony
        cat("com.sonymobile.appprediction", "Predicción de apps de Sony", "Analiza qué apps usas para sugerirlas.", CAREFUL);
        cat("com.sonymobile.prediction", "Predicción inteligente de Sony", "Analiza tus hábitos de uso para hacer sugerencias.", CAREFUL);
        cat("com.sonymobile.datadisclaimer", "Aviso de datos de Sony", "Pantalla de aviso sobre la recogida de datos.", CAREFUL);
        cat("com.google.android.apps.docs", "Google Drive", "Archivos en la nube de Google. Con cuidado si haces copias de seguridad en Drive.", CAREFUL);
        cat("com.google.android.apps.walletnfcrel", "Google Wallet", "Pagos con el móvil. Con cuidado si pagas con el teléfono.", CAREFUL);
    }

    /** Apps que envían datos de uso o fallos (sección «Telemetría»). */
    static final String[] TELE = {
            "com.sonyericsson.idd.agent", "com.sonymobile.gotaidd.service", "com.sonymobile.btidd", "com.sonyericsson.crashmonitor",
            "com.sonymobile.dropbox.system", "com.sonyericsson.devicemonitor", "com.qualcomm.qti.devicestatisticsservice",
            "com.google.android.feedback", "com.google.mainline.telemetry",
            "com.facebook.services", "com.facebook.system", "com.facebook.appmanager"};

    /** Las de TELE que están en el teléfono (activas, inhabilitadas o quitadas). */
    static List<Item> telemetry(Context c, boolean icons) {
        PackageManager pm = c.getPackageManager();
        int flags = PackageManager.MATCH_UNINSTALLED_PACKAGES | PackageManager.MATCH_DISABLED_COMPONENTS;
        Set<String> boot = bootPackages(c);
        List<Item> out = new ArrayList<>();
        for (String pkg : TELE) {
            try {
                Item it = item(pm, pm.getApplicationInfo(pkg, flags), icons);
                it.boot = boot.contains(pkg);
                out.add(it);
            } catch (Exception ignored) {}
        }
        return out;
    }

    /** {cortadas, total} contando las apps de telemetría y los ajustes de telemetría de Android. */
    static int[] teleCount(Context c) {
        int off = 0, total = 0;
        for (Item x : telemetry(c, false)) { total++; if (!x.installed || !x.enabled) off++; }
        for (Tweaks.Def d : Tweaks.list(true)) { total++; if (Tweaks.isOn(c, d)) off++; }
        return new int[]{off, total};
    }

    /** Bienestar digital: maneja el modo Hora de dormir. Restringida, no lo apaga a su hora; no aparece en ninguna lista. */
    static final String WELLBEING = "com.google.android.apps.wellbeing";

    /** Nunca se ofrecen: quitarlas puede dejar el teléfono sin arrancar, sin llamadas o sin tienda. */
    static final String[] PROTECTED = {
            "android", "com.android.systemui", "com.android.settings", "com.android.phone", "com.android.vending",
            "com.google.android.gms", "com.google.android.gsf", "com.android.shell", "com.android.bluetooth",
            "com.android.nfc", "com.android.permissioncontroller", "com.google.android.permissioncontroller",
            "com.android.packageinstaller", "com.google.android.packageinstaller", "com.google.android.inputmethod.latin",
            "com.android.server.telecom", "com.google.android.webview", "com.android.webview", "com.google.android.trichromelibrary",
            "com.android.externalstorage", "com.android.mtp", "com.android.location.fused", "com.google.android.ext.services",
            "com.android.keychain", "com.android.certinstaller", "com.sonymobile.xperiasystemserver",
            "com.google.android.apps.turbo", "com.google.android.dialer", "com.google.android.contacts",
            "com.google.android.apps.messaging", "com.sonyericsson.android.camera", "com.google.android.deskclock",
            "com.afinador.movil", WELLBEING};

    static boolean isProtected(String pkg) {
        for (String p : PROTECTED) if (p.equals(pkg)) return true;
        return pkg.startsWith("com.android.providers.") || pkg.startsWith("com.android.networkstack") || pkg.startsWith("com.google.android.networkstack")
                || pkg.startsWith("com.android.ims") || pkg.startsWith("com.qualcomm.qti.ims") || pkg.startsWith("com.android.cellbroadcast")
                || pkg.startsWith("com.google.android.cellbroadcast") || pkg.startsWith("com.android.wifi") || pkg.startsWith("com.android.launcher");
    }

    static final class Item {
        String pkg, label, what;
        /** Nombre que se muestra (el del catálogo si lo hay); «label» es el de Android, el que sale en Ajustes. */
        String title;
        int risk = UNKNOWN;
        boolean system, enabled = true, installed = true, stopped, updated, boot, checked;
        Drawable icon;
    }

    private static Item item(PackageManager pm, ApplicationInfo ai, boolean icons) {
        Item it = new Item();
        it.pkg = ai.packageName;
        Object[] c = CATALOG.get(ai.packageName);
        String label;
        try { label = String.valueOf(pm.getApplicationLabel(ai)); } catch (Exception e) { label = ai.packageName; }
        it.label = label;
        it.title = label;
        if (c != null) { it.what = (String) c[1]; it.risk = (Integer) c[2]; it.title = (String) c[0]; }
        it.system = (ai.flags & ApplicationInfo.FLAG_SYSTEM) != 0;
        it.updated = (ai.flags & ApplicationInfo.FLAG_UPDATED_SYSTEM_APP) != 0;
        it.installed = (ai.flags & ApplicationInfo.FLAG_INSTALLED) != 0;
        it.enabled = ai.enabled;
        it.stopped = (ai.flags & ApplicationInfo.FLAG_STOPPED) != 0;
        if (icons && it.installed) try { it.icon = pm.getApplicationIcon(ai); } catch (Exception ignored) {}
        return it;
    }

    /** Paquetes con receptor de BOOT_COMPLETED o LOCKED_BOOT_COMPLETED (se ponen en marcha al encender). */
    static Set<String> bootPackages(Context c) {
        PackageManager pm = c.getPackageManager();
        Set<String> s = new HashSet<>();
        for (String act : new String[]{Intent.ACTION_BOOT_COMPLETED, Intent.ACTION_LOCKED_BOOT_COMPLETED}) {
            List<ResolveInfo> l = pm.queryBroadcastReceivers(new Intent(act), 0);
            for (ResolveInfo r : l) if (r.activityInfo != null) s.add(r.activityInfo.packageName);
        }
        s.remove(c.getPackageName());
        return s;
    }

    /** Apps que arrancan con el teléfono (de usuario y de fábrica no protegidas). */
    static List<Item> startup(Context c, boolean icons) {
        PackageManager pm = c.getPackageManager();
        List<Item> out = new ArrayList<>();
        for (String pkg : bootPackages(c)) {
            if (isProtected(pkg)) continue;
            try { out.add(item(pm, pm.getApplicationInfo(pkg, 0), icons)); } catch (Exception ignored) {}
        }
        for (Item it : out) it.boot = true;
        sort(out);
        return out;
    }

    /**
     * Apps de fábrica: las del catálogo que están en el teléfono (activas, inhabilitadas o quitadas)
     * y, con «all», el resto de apps de fábrica con icono en el menú, salvo las protegidas.
     */
    static List<Item> factory(Context c, boolean all, boolean icons) {
        PackageManager pm = c.getPackageManager();
        int flags = PackageManager.MATCH_UNINSTALLED_PACKAGES | PackageManager.MATCH_DISABLED_COMPONENTS;
        Set<String> launcher = new HashSet<>();
        if (all) {
            Intent i = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER);
            for (ResolveInfo r : pm.queryIntentActivities(i, flags)) launcher.add(r.activityInfo.packageName);
        }
        Set<String> boot = bootPackages(c);
        Set<String> removed = Util.set(c, "fabrica.quitadas");
        List<Item> out = new ArrayList<>();
        for (ApplicationInfo ai : pm.getInstalledApplications(flags)) {
            if ((ai.flags & ApplicationInfo.FLAG_SYSTEM) == 0 || isProtected(ai.packageName)) continue;
            boolean known = CATALOG.containsKey(ai.packageName);
            boolean gone = (ai.flags & ApplicationInfo.FLAG_INSTALLED) == 0;
            if (!known && !(all && (launcher.contains(ai.packageName) || (gone && removed.contains(ai.packageName))))) continue;
            Item it = item(pm, ai, icons);
            it.boot = boot.contains(it.pkg);
            out.add(it);
        }
        // Catálogo primero (por riesgo), luego el resto por nombre
        Collator col = Collator.getInstance(Util.ES);
        Collections.sort(out, (p, q) -> {
            if (p.risk != q.risk) return Integer.compare(p.risk, q.risk);
            return col.compare(p.title, q.title);
        });
        return out;
    }

    private static void sort(List<Item> l) {
        Collator col = Collator.getInstance(Util.ES);
        Collections.sort(l, (p, q) -> {
            if (p.system != q.system) return p.system ? 1 : -1;
            return col.compare(p.label, q.label);
        });
    }

    // ---------- Cola para el PC ----------
    // Archivo en Android/data/com.afinador.movil/files/ (el PC lo lee por adb; ninguna otra app puede).
    // Formato: accion|paquete|nombre   con una de estas acciones:
    private static final Set<String> ACTIONS = new java.util.HashSet<>(java.util.Arrays.asList(
            "quitar", "reinstalar", "inhabilitar", "habilitar", "detener", "restringir", "optimizar", "apagar", "encender"));

    static String todo(String act) {
        switch (act) {
            case "quitar": return "Desinstalar"; case "inhabilitar": return "Inhabilitar"; case "habilitar": return "Habilitar";
            case "detener": return "Detener"; case "restringir": return "Restringir"; case "optimizar": return "Optimizar";
            case "apagar": return "Apagar"; case "encender": return "Encender"; default: return "Reinstalar";
        }
    }

    static String doneName(String act) {
        switch (act) {
            case "quitar": return "Quitada"; case "inhabilitar": return "Inhabilitada"; case "habilitar": return "Habilitada";
            case "detener": return "Detenida"; case "restringir": return "Restringida"; case "optimizar": return "Optimizada";
            case "apagar": return "Apagada"; case "encender": return "Encendida"; default: return "Reinstalada";
        }
    }

    static String pending(String act) { return "Pendiente en el PC: " + todo(act).toLowerCase(Util.ES); }

    /** Añade apps a la lista del PC (las imprescindibles se omiten). Devuelve el texto para el usuario. */
    static String enqueue(Context c, String action, Map<String, String> apps) {
        Map<String, String[]> q = queue(c);
        int n = 0;
        StringBuilder skip = new StringBuilder();
        for (Map.Entry<String, String> e : apps.entrySet()) {
            if (isProtected(e.getKey())) { skip.append("\n· ").append(e.getValue()); continue; }
            q.put(e.getKey(), new String[]{action, e.getValue()});
            n++;
        }
        if (n > 0) saveQueue(c, q);
        Util.log(c, "Cola del PC (" + action + "): " + q.keySet());
        return (n == 0 ? "No se añadió nada a la lista del PC." : todo(action) + ": " + Util.plural(n, "app añadida", "apps añadidas")
                + " a la lista del PC. Todavía no se ha aplicado: conecta el cable y ejecuta scripts\\fabrica-movil.ps1 en el PC. La lista está en Sistema → De fábrica.")
                + (skip.length() > 0 ? "\nSe omiten por ser imprescindibles:" + skip : "");
    }

    static File queueFile(Context c) { return new File(c.getExternalFilesDir(null), "fabrica.txt"); }
    static File resultFile(Context c) { return new File(c.getExternalFilesDir(null), "fabrica-resultado.txt"); }

    /** paquete → {acción, nombre} */
    static Map<String, String[]> queue(Context c) {
        Map<String, String[]> m = new LinkedHashMap<>();
        File f = queueFile(c);
        if (!f.exists()) return m;
        try (BufferedReader r = new BufferedReader(new FileReader(f))) {
            String l;
            while ((l = r.readLine()) != null) {
                String[] s = l.split("\\|", 3);
                if (s.length == 3 && ACTIONS.contains(s[0])) m.put(s[1], new String[]{s[0], s[2]});
            }
        } catch (Exception ignored) {}
        return m;
    }

    static void saveQueue(Context c, Map<String, String[]> m) {
        File f = queueFile(c);
        if (m.isEmpty()) { f.delete(); return; }
        try (FileWriter w = new FileWriter(f, false)) {
            for (Map.Entry<String, String[]> e : m.entrySet())
                w.write(e.getValue()[0] + "|" + e.getKey() + "|" + e.getValue()[1].replace('|', ' ').replace('\n', ' ') + "\n");
        } catch (Exception e) { Util.log(c, "Cola del PC: error " + e); }
    }

    /**
     * Lee el resultado que deja el script del PC (marca|accion|paquete|ok|mensaje), recuerda las
     * apps quitadas (para poder reinstalarlas) y borra el archivo. Devuelve las líneas leídas.
     */
    static List<String[]> consumeResults(Context c) {
        List<String[]> out = new ArrayList<>();
        File f = resultFile(c);
        if (!f.exists()) return out;
        Set<String> removed = Util.set(c, "fabrica.quitadas");
        try (BufferedReader r = new BufferedReader(new FileReader(f))) {
            String l;
            while ((l = r.readLine()) != null) {
                String[] s = l.split("\\|", 5);
                if (s.length < 5) continue;
                out.add(s);
                boolean ok = "ok".equals(s[3]);
                if (ok && s[1].equals("quitar")) removed.add(s[2]);
                if (ok && s[1].equals("reinstalar")) removed.remove(s[2]);
                if (ok && s[1].equals("detener") || ok && s[1].equals("apagar")) Vigilante.stopped(c, s[2]);
                if (ok && (s[1].equals("restringir") || s[1].equals("apagar") || s[1].equals("optimizar") || s[1].equals("encender")))
                    Util.putSet(c, "restringidas", Automator.add(Util.set(c, "restringidas"), s[2], s[1].equals("restringir") || s[1].equals("apagar")));
                if (ok && (s[1].equals("apagar") || s[1].equals("encender") || s[1].equals("optimizar")))
                    Util.putSet(c, Vigilante.APAGADAS, Automator.add(Vigilante.apagadas(c), s[2], s[1].equals("apagar")));
                if (ok && (s[1].equals("inhabilitar") || s[1].equals("habilitar")))
                    Util.putSet(c, "inhabilitadas", Automator.add(Util.set(c, "inhabilitadas"), s[2], s[1].equals("inhabilitar")));
            }
        } catch (Exception ignored) {}
        Util.putSet(c, "fabrica.quitadas", removed);
        StringBuilder sb = new StringBuilder();
        for (String[] s : out) sb.append(s[1]).append(' ').append(s[2]).append(": ").append(s[4]).append("; ");
        Util.log(c, "Resultado del PC: " + sb);
        try (FileWriter w = new FileWriter(new File(c.getFilesDir(), "fabrica-historial.txt"), true)) {
            for (String[] s : out) w.write(String.join("|", s) + "\n");
        } catch (Exception ignored) {}
        f.delete();
        return out;
    }

    static List<String[]> history(Context c, int max) {
        List<String[]> out = new ArrayList<>();
        File f = new File(c.getFilesDir(), "fabrica-historial.txt");
        if (!f.exists()) return out;
        try (BufferedReader r = new BufferedReader(new FileReader(f))) {
            String l;
            while ((l = r.readLine()) != null) { String[] s = l.split("\\|", 5); if (s.length == 5) out.add(0, s); }
        } catch (Exception ignored) {}
        return out.size() > max ? out.subList(0, max) : out;
    }

    static String riskName(int r) { return r == SAFE ? "Se puede quitar" : r == CAREFUL ? "Con cuidado" : "Sin información"; }

    static Map<String, String> labels(List<Item> l) {
        Map<String, String> m = new HashMap<>();
        for (Item x : l) m.put(x.pkg, x.label);
        return m;
    }
}
