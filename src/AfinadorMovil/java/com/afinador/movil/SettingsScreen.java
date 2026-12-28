package com.afinador.movil;

import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileReader;
import java.util.ArrayList;
import java.util.List;
import java.util.Set;

/** Tema, permisos, elementos omitidos, registro y datos de la app. */
public class SettingsScreen implements MainActivity.Screen {
    private final MainActivity a;
    SettingsScreen(MainActivity a) { this.a = a; }

    private void choose(String id) {
        Util.prefs(a).edit().putString(Ui.KEY, id).apply();
        a.restartTheme();
    }

    @Override public void onResume() { a.refresh(); }
    @Override public boolean onBack() { a.show("inicio"); return true; }

    @Override
    public View build() {
        LinearLayout v = Ui.col(a);

        LinearLayout t = Ui.card(a, Ui.ACCENT);
        t.addView(Ui.label(a, "Colores", Ui.SUB));
        t.addView(Ui.gap(a, 6));
        Ui.FlowLayout f = Ui.flow(a);
        String cur = Ui.chosen(a);
        for (Ui.Palette o : Ui.PALETTES) {
            TextView b = Ui.chip(a, o.name, cur.equals(o.id), x -> choose(o.id));
            b.setCompoundDrawables(Ui.swatch(a, o), null, null, null);
            b.setCompoundDrawablePadding(Ui.dp(a, 8));
            f.addView(b);
        }
        f.addView(Ui.chip(a, "Como el sistema", cur.equals(Ui.SYSTEM), x -> choose(Ui.SYSTEM)));
        t.addView(f);
        v.addView(t);

        LinearLayout p = Ui.card(a, Ui.ACCENT_TEXT);
        p.addView(Ui.label(a, "Permisos", Ui.SUB));
        p.addView(Ui.gap(a, 4));
        p.addView(perm("Acceso a todos los archivos", "Buscar y borrar archivos y fotos.", Util.hasAllFiles(), a::askAllFiles));
        p.addView(perm("Acceso a los datos de uso", "Tamaño, caché, último uso y datos de cada app.", Util.hasUsage(a), a::askUsage));
        if (Util.modoPc(a)) {
            p.addView(Ui.text(a, "Servicio de accesibilidad", 14, Ui.TEXT, true));
            p.addView(Ui.text(a, MainActivity.PROTEGIDO, 12, Ui.SUB, false));
        } else p.addView(perm("Servicio de accesibilidad", "Borrar caché, detener y restringir apps.", Util.hasAccessibility(a), a::askAccessibility));
        p.addView(perm("Notificaciones", "Aviso al terminar la limpieza automática.", Util.hasNotifications(a), a::askNotifications));
        p.addView(Ui.sub(a, "La app no tiene permiso de Internet: no envía nada a ningún sitio."));
        v.addView(p);

        LinearLayout o = Ui.card(a, 0);
        o.addView(Ui.label(a, "Omitidos", Ui.SUB));
        o.addView(Ui.gap(a, 4));
        Set<String> om = Util.set(a, "omitidos");
        if (om.isEmpty()) o.addView(Ui.sub(a, "Nada omitido. Mantén pulsado un archivo en «Basura» para que no vuelva a aparecer."));
        List<String> sorted = new ArrayList<>(om);
        java.util.Collections.sort(sorted);
        for (String path : sorted) {
            LinearLayout r = Ui.row(a);
            r.setPadding(0, Ui.dp(a, 4), 0, Ui.dp(a, 4));
            r.addView(Ui.text(a, path.replace(Util.root().getAbsolutePath() + "/", ""), 13, Ui.TEXT, false), Ui.weight(1));
            TextView back = Ui.ghost(a, "Restaurar", x -> {
                Set<String> s = Util.set(a, "omitidos"); s.remove(path); Util.putSet(a, "omitidos", s); a.refresh();
            });
            back.setMinHeight(Ui.dp(a, 36));
            r.addView(back);
            o.addView(r);
        }
        v.addView(o);

        LinearLayout l = Ui.card(a, 0);
        l.addView(Ui.label(a, "Registro", Ui.SUB));
        l.addView(Ui.gap(a, 4));
        l.addView(Ui.sub(a, "Todo lo que hace la app queda anotado en su carpeta privada (" + new File(a.getFilesDir(), "afinador.log").getAbsolutePath() + ")."));
        l.addView(Ui.buttons(a, Ui.ghost(a, "Ver registro", x -> a.info("Registro", readLog()))));
        v.addView(l);

        LinearLayout ab = Ui.card(a, 0);
        String ver = "";
        try { ver = a.getPackageManager().getPackageInfo(a.getPackageName(), 0).versionName; } catch (Exception ignored) {}
        ab.addView(Ui.text(a, "Afinador Móvil " + ver, 14, Ui.TEXT, true));
        ab.addView(Ui.sub(a, "Limpieza y control de apps. Sin anuncios, sin cuentas, sin Internet y sin procesos en segundo plano."));
        v.addView(ab);
        return v;
    }

    private View perm(String name, String what, boolean ok, Runnable grant) {
        LinearLayout r = Ui.row(a);
        r.setPadding(0, Ui.dp(a, 6), 0, Ui.dp(a, 6));
        LinearLayout t = Ui.col(a);
        t.addView(Ui.text(a, name, 14, Ui.TEXT, true));
        t.addView(Ui.text(a, what, 12, Ui.SUB, false));
        r.addView(t, Ui.weight(1));
        if (ok) r.addView(Ui.badge(a, "Concedido", Ui.GREEN_TEXT));
        else {
            TextView b = Ui.primary(a, "Conceder", x -> grant.run());
            b.setMinHeight(Ui.dp(a, 36));
            r.addView(b);
        }
        return r;
    }

    private String readLog() {
        File f = new File(a.getFilesDir(), "afinador.log");
        if (!f.exists()) return "Vacío.";
        List<String> lines = new ArrayList<>();
        try (BufferedReader r = new BufferedReader(new FileReader(f))) {
            String s; while ((s = r.readLine()) != null) lines.add(s);
        } catch (Exception e) { return "No se pudo leer: " + e.getMessage(); }
        StringBuilder sb = new StringBuilder();
        for (int i = lines.size() - 1; i >= Math.max(0, lines.size() - 200); i--) sb.append(lines.get(i)).append('\n');
        return sb.toString();
    }
}
