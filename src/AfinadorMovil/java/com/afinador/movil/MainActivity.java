package com.afinador.movil;

import android.app.Activity;
import android.app.Dialog;
import android.content.Intent;
import android.content.res.Configuration;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.LayerDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Ventana única: cabecera, contenido desplazable y barra de secciones con botones cuadrados. */
public class MainActivity extends Activity {

    public interface Screen { View build(); default void onResume() {} default boolean onBack() { return false; }
        /** Barra fija sobre las secciones (acciones con la selección actual); null si no hay. */
        default View dock() { return null; } }

    private final ExecutorService pool = Executors.newSingleThreadExecutor();
    private final Handler main = new Handler(Looper.getMainLooper());

    private LinearLayout rootView, navBar;
    private ScrollView scroll;
    private FrameLayout dock;
    private LinearLayout content;
    private String current = "inicio";

    HomeScreen home; JunkScreen junk; PhotoScreen photos; AppsScreen apps; SistemaScreen sistema; AutoScreen auto; SettingsScreen settings;

    private static final String[][] TABS = {{"inicio", "Estado"}, {"basura", "Basura"}, {"fotos", "Fotos"}, {"apps", "Apps"}, {"sistema", "Sistema"}, {"auto", "Auto"}};

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        applyTheme();
        home = new HomeScreen(this); junk = new JunkScreen(this); photos = new PhotoScreen(this);
        apps = new AppsScreen(this); sistema = new SistemaScreen(this); auto = new AutoScreen(this); settings = new SettingsScreen(this);
        buildShell();
        show(b != null ? b.getString("seccion", "inicio") : "inicio");
    }

    @Override protected void onSaveInstanceState(Bundle out) { super.onSaveInstanceState(out); out.putString("seccion", current); }

    @Override
    protected void onResume() {
        super.onResume();
        // Si el servicio está apagado al abrir la app es porque lo apagó el usuario (tras una actualización
        // Revive ya lo habría vuelto a encender): se respeta y no se vuelve a encender solo.
        if (!Util.hasAccessibility(this)) Util.prefs(this).edit().putBoolean(Revive.WANTED, false).apply();
        Screen s = screen(current);
        if (s != null) s.onResume();
    }

    @Override
    public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (Ui.SYSTEM.equals(Ui.chosen(this))) restartTheme();
    }

    @Override
    public void onBackPressed() {
        Screen s = screen(current);
        if (s != null && s.onBack()) return;
        if (!current.equals("inicio")) { show("inicio"); return; }
        super.onBackPressed();
    }

    // ---------- Tema ----------

    void applyTheme() {
        Ui.apply(this);
        Window w = getWindow();
        w.setStatusBarColor(Ui.BG);
        w.setNavigationBarColor(Ui.NAV_BG);
        w.setBackgroundDrawable(new ColorDrawable(Ui.BG));
        int flags = 0;
        if (!Ui.dark) flags |= View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR;   // la barra de secciones es oscura en todas las paletas
        w.getDecorView().setSystemUiVisibility(flags);
    }

    void restartTheme() {
        applyTheme();
        buildShell();
        show(current);
    }

    // ---------- Estructura ----------

    private void buildShell() {
        rootView = Ui.col(this);
        rootView.setBackgroundColor(Ui.BG);

        // Cabecera
        LinearLayout head = Ui.row(this);
        int p = Ui.dp(this, 16);
        head.setPadding(p, Ui.dp(this, 12), Ui.dp(this, 10), Ui.dp(this, 10));
        View dot = new View(this);
        GradientDrawable dd = new GradientDrawable();
        dd.setShape(GradientDrawable.OVAL); dd.setColor(Ui.ACCENT);
        dot.setBackground(dd);
        LinearLayout.LayoutParams dlp = new LinearLayout.LayoutParams(Ui.dp(this, 9), Ui.dp(this, 9));
        dlp.rightMargin = Ui.dp(this, 10);
        head.addView(dot, dlp);
        dot.animate().alpha(0.5f).scaleX(1.3f).scaleY(1.3f).setDuration(1250).withEndAction(new Runnable() {
            boolean in = true;
            @Override public void run() {
                in = !in;
                dot.animate().alpha(in ? 0.5f : 1f).scaleX(in ? 1.3f : 1f).scaleY(in ? 1.3f : 1f).setDuration(1250).withEndAction(this).start();
            }
        }).start();
        TextView title = Ui.text(this, "AFINADOR MÓVIL", 15, Ui.dark ? Ui.ACCENT_TEXT : Ui.TEXT, true);
        title.setLetterSpacing(0.08f);
        if (Ui.glow) title.setShadowLayer(18, 0, 0, Ui.alpha(Ui.ACCENT, 0x59));
        head.addView(title, Ui.weight(1));
        TextView gear = Ui.ghost(this, "Ajustes", v -> show("ajustes"));
        gear.setTextSize(11.5f);
        gear.setMinHeight(Ui.dp(this, 36));
        gear.setPadding(Ui.dp(this, 12), Ui.dp(this, 6), Ui.dp(this, 12), Ui.dp(this, 6));
        head.addView(gear);
        rootView.addView(head);
        View line = new View(this);
        line.setBackgroundColor(Ui.BORDER);
        rootView.addView(line, new LinearLayout.LayoutParams(-1, Math.max(1, Ui.dp(this, 1))));

        // Contenido
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setVerticalScrollBarEnabled(true);
        content = Ui.col(this);
        int cp = Ui.dp(this, 12);
        content.setPadding(cp, cp, cp, cp);
        scroll.addView(content, new FrameLayout.LayoutParams(-1, -2));
        rootView.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));

        // Barra de acciones fija (solo cuando la sección tiene algo seleccionado)
        dock = new FrameLayout(this);
        rootView.addView(dock, new LinearLayout.LayoutParams(-1, -2));

        // Barra de secciones
        navBar = Ui.row(this);
        navBar.setBackgroundColor(Ui.NAV_BG);
        rootView.addView(navBar, new LinearLayout.LayoutParams(-1, -2));

        rootView.setOnApplyWindowInsetsListener((v, ins) -> {
            v.setPadding(0, ins.getSystemWindowInsetTop(), 0, ins.getSystemWindowInsetBottom());
            return ins.consumeSystemWindowInsets();
        });
        rootView.setFitsSystemWindows(true);
        setContentView(rootView);
    }

    private void buildNav() {
        navBar.removeAllViews();
        for (String[] t : TABS) {
            boolean sel = t[0].equals(current);
            TextView b = Ui.text(this, t[1], 12.5f, sel ? Ui.ACCENT_TEXT : Ui.NAV_SUB, sel);
            b.setGravity(Gravity.CENTER);
            b.setPadding(0, Ui.dp(this, 14), 0, Ui.dp(this, 14));
            GradientDrawable bg = new GradientDrawable();
            bg.setColor(sel ? Ui.BG : Color.TRANSPARENT);
            if (sel) {
                GradientDrawable top = new GradientDrawable();
                top.setColor(Ui.ACCENT);
                LayerDrawable ld = new LayerDrawable(new android.graphics.drawable.Drawable[]{bg, top});
                ld.setLayerHeight(1, Ui.dp(this, 2));
                ld.setLayerGravity(1, Gravity.TOP);
                b.setBackground(ld);
            } else {
                GradientDrawable top = new GradientDrawable();
                top.setColor(Ui.NAV_LINE);
                LayerDrawable ld = new LayerDrawable(new android.graphics.drawable.Drawable[]{bg, top});
                ld.setLayerHeight(1, Math.max(1, Ui.dp(this, 0.5f)));
                ld.setLayerGravity(1, Gravity.TOP);
                b.setBackground(ld);
            }
            b.setOnClickListener(v -> show(t[0]));
            navBar.addView(b, new LinearLayout.LayoutParams(0, -2, 1));
        }
    }

    Screen screen(String id) {
        switch (id) {
            case "inicio": return home;
            case "basura": return junk;
            case "fotos": return photos;
            case "apps": return apps;
            case "sistema": return sistema;
            case "auto": return auto;
            case "ajustes": return settings;
        }
        return null;
    }

    public void show(String id) {
        boolean same = id.equals(current);
        current = id;
        buildNav();
        refresh();
        if (!same) scroll.scrollTo(0, 0);
    }

    /** Vuelve a construir la sección actual conservando la posición de desplazamiento. */
    public void refresh() {
        int y = scroll.getScrollY();
        content.removeAllViews();
        Screen s = screen(current);
        if (s != null) content.addView(s.build());
        dock.removeAllViews();
        View d = s == null ? null : s.dock();
        if (d != null) {
            LinearLayout box = Ui.col(this);
            box.setBackgroundColor(Ui.CARD);
            View line = new View(this);
            line.setBackgroundColor(Ui.alpha(Ui.ACCENT, 0x66));
            box.addView(line, new LinearLayout.LayoutParams(-1, Math.max(1, Ui.dp(this, 1))));
            int p = Ui.dp(this, 12);
            box.setPadding(p, 0, p, Ui.dp(this, 8));
            box.addView(d);
            dock.addView(box);
        }
        scroll.post(() -> scroll.scrollTo(0, y));
    }

    public String current() { return current; }

    public void scrollTop() { scroll.post(() -> scroll.scrollTo(0, 0)); }

    // ---------- Hilos ----------

    public void bg(Runnable r) { pool.execute(() -> { try { r.run(); } catch (Exception e) { Util.log(this, "Error: " + e); ui(() -> toast("Error: " + e.getMessage())); } }); }
    public void ui(Runnable r) { main.post(r); }

    public void toast(String s) { android.widget.Toast.makeText(this, s, android.widget.Toast.LENGTH_LONG).show(); }

    // ---------- Componentes compartidos ----------

    /** Tarjeta de «trabajando…» con barra indeterminada y texto de avance. */
    public LinearLayout busyCard(TextView status) {
        LinearLayout c = Ui.card(this, Ui.ACCENT);
        ProgressBar pb = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        pb.setIndeterminate(true);
        pb.setIndeterminateTintList(android.content.res.ColorStateList.valueOf(Ui.ACCENT));
        c.addView(pb, new LinearLayout.LayoutParams(-1, Ui.dp(this, 8)));
        c.addView(Ui.gap(this, 6));
        if (status.getParent() != null) ((android.view.ViewGroup) status.getParent()).removeView(status);
        c.addView(status);
        return c;
    }

    /** Diálogo de confirmación con el tema de la app (botones cuadrados). */
    public void confirm(String title, String msg, String ok, boolean danger, Runnable yes) {
        Dialog d = new Dialog(this);
        d.requestWindowFeature(Window.FEATURE_NO_TITLE);
        LinearLayout c = Ui.card(this, danger ? Ui.DANGER : Ui.ACCENT);
        c.addView(Ui.text(this, title, 17, Ui.TEXT, true));
        c.addView(Ui.gap(this, 8));
        c.addView(Ui.body(this, msg));
        TextView no = Ui.ghost(this, "Cancelar", v -> d.dismiss());
        TextView si = danger ? Ui.danger(this, ok, v -> { d.dismiss(); yes.run(); }) : Ui.primary(this, ok, v -> { d.dismiss(); yes.run(); });
        c.addView(Ui.buttons(this, no, si));
        d.setContentView(c);
        Window w = d.getWindow();
        if (w != null) {
            w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
            w.setLayout((int) (getResources().getDisplayMetrics().widthPixels * 0.9), -2);
        }
        d.show();
    }

    /** Diálogo informativo con texto largo desplazable. */
    public void info(String title, CharSequence msg) {
        Dialog d = new Dialog(this);
        d.requestWindowFeature(Window.FEATURE_NO_TITLE);
        LinearLayout c = Ui.card(this, Ui.ACCENT_TEXT);
        c.addView(Ui.text(this, title, 17, Ui.TEXT, true));
        c.addView(Ui.gap(this, 8));
        ScrollView sv = new ScrollView(this);
        TextView t = Ui.text(this, msg, 12.5f, Ui.TEXT2, false);
        t.setTextIsSelectable(true);
        sv.addView(t);
        c.addView(sv, new LinearLayout.LayoutParams(-1, Ui.dp(this, 420)));
        c.addView(Ui.buttons(this, Ui.primary(this, "Cerrar", v -> d.dismiss())));
        d.setContentView(c);
        Window w = d.getWindow();
        if (w != null) {
            w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
            w.setLayout((int) (getResources().getDisplayMetrics().widthPixels * 0.92), -2);
        }
        d.show();
    }

    /** Tarjeta que explica un permiso que falta, con botón para concederlo. */
    public View permCard(String what, String why, Runnable grant) {
        LinearLayout c = Ui.card(this, Ui.AMBER);
        c.addView(Ui.label(this, "Falta un permiso", Ui.WARN));
        c.addView(Ui.gap(this, 4));
        c.addView(Ui.text(this, what, 15, Ui.TEXT, true));
        c.addView(Ui.gap(this, 4));
        c.addView(Ui.sub(this, why));
        c.addView(Ui.buttons(this, Ui.primary(this, "Conceder", v -> grant.run())));
        return c;
    }

    // ---------- Permisos ----------

    public void askAllFiles() {
        try {
            startActivity(new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, Uri.parse("package:" + getPackageName())));
        } catch (Exception e) { startActivity(new Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)); }
    }

    public void askUsage() {
        try { startActivity(new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS, Uri.parse("package:" + getPackageName()))); }
        catch (Exception e) { startActivity(new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS)); }
    }

    static final String PROTEGIDO = "La Protección Avanzada de Android está encendida y no permite el servicio de accesibilidad. No hace falta apagarla:\n"
            + "· Borrar caché: la app abre el aviso de Android, que la borra de todas las apps.\n"
            + "· Detener, restringir, apagar e inhabilitar: se apuntan en una lista y se aplican desde el PC, por cable.\n"
            + "· El vigilante no actúa; en su lugar, la restricción de batería queda puesta hasta que la quites.";

    public void askAccessibility() {
        if (Util.protegido(this)) { info("Protección Avanzada", PROTEGIDO); return; }
        // Con el permiso del PC se activa directamente (el usuario lo pide al pulsar el botón)
        if (Revive.enableAccessibility(this)) {
            toast("Servicio de accesibilidad activado");
            main.postDelayed(this::refresh, 1500);
            return;
        }
        confirm("Activar la accesibilidad",
                "En la pantalla que se abre, entra en «Apps descargadas» (o «Servicios instalados») → «" + getString(R.string.acc_label) + "» y actívalo.\n\n"
                        + "Android muestra un aviso genérico de control total: la app solo lee las pantallas de Ajustes, solo actúa cuando tú lanzas una tarea y no tiene permiso de Internet.",
                "Abrir ajustes", false, () -> startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)));
    }

    public void askNotifications() {
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"}, 1);
        else {
            Intent i = new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS);
            i.putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName());
            startActivity(i);
        }
    }

    /** true si el usuario aceptó el último aviso de clearAllCache(). */
    boolean cacheAccepted;

    /** Aviso de Android que borra la caché de todas las apps, tras confirmarlo el usuario. */
    @SuppressWarnings("deprecation")
    public boolean clearAllCache() {
        cacheAccepted = false;
        if (Build.VERSION.SDK_INT < 30 || !Util.hasAllFiles()) return false;
        try { startActivityForResult(new Intent(android.os.storage.StorageManager.ACTION_CLEAR_APP_CACHE), 78); return true; }
        catch (Exception e) { Util.log(this, "Borrar caché de todas: " + e); return false; }
    }

    public void openAppInfo(String pkg) {
        startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + pkg)));
    }

    // ---------- Desinstalación en lote (Android pide confirmación por cada app) ----------

    private final List<String> uninstallQueue = new ArrayList<>();
    private Runnable uninstallDone;
    private int uninstalled;

    @SuppressWarnings("deprecation")
    public void uninstall(List<String> pkgs, Runnable done) {
        uninstallQueue.clear(); uninstallQueue.addAll(pkgs);
        uninstallDone = done; uninstalled = 0;
        nextUninstall();
    }

    @SuppressWarnings("deprecation")
    private void nextUninstall() {
        if (uninstallQueue.isEmpty()) { if (uninstallDone != null) uninstallDone.run(); return; }
        String pkg = uninstallQueue.remove(0);
        Intent i = new Intent(Intent.ACTION_UNINSTALL_PACKAGE, Uri.parse("package:" + pkg));
        i.putExtra(Intent.EXTRA_RETURN_RESULT, true);
        try { startActivityForResult(i, 77); } catch (Exception e) { nextUninstall(); }
    }

    public int uninstalledCount() { return uninstalled; }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == 78) cacheAccepted = res == RESULT_OK;
        if (req == 77) {
            if (res == RESULT_OK) uninstalled++;
            main.postDelayed(this::nextUninstall, 300);
        }
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        pool.shutdownNow();
    }

}
