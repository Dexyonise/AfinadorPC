package com.afinador.movil;

import android.accessibilityservice.AccessibilityService;
import android.content.Context;
import android.content.Intent;
import android.graphics.PixelFormat;
import android.net.Uri;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.text.Normalizer;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;

/**
 * Servicio de accesibilidad: solo actúa cuando el usuario lanza una tarea desde la app.
 * Abre la ficha de cada app en Ajustes y pulsa el botón que toca (Borrar caché,
 * Forzar la detención o el modo de batería). Lee solo ventanas de Ajustes.
 */
public class Automator extends AccessibilityService {

    public static final int CACHE = 1, STOP = 2, RESTRICT = 3, OPTIMIZE = 4, UNRESTRICT = 5, DISABLE = 6, ENABLE = 7, DNS = 8;

    public static final class Task {
        public final String pkg, label;
        public final int action;
        public boolean ok;
        public String result = "";
        public long freed;
        long before = -1;
        public Task(String pkg, String label, int action) { this.pkg = pkg; this.label = label; this.action = action; }
    }

    public interface Listener {
        void onProgress(int index, int total, Task t);
        void onDone(List<Task> tasks, boolean cancelled);
    }

    private static Automator instance;
    private static List<Task> tasks = new ArrayList<>();
    private static int index;
    private static boolean running, cancel;
    private static Listener listener;

    private final Handler h = new Handler(Looper.getMainLooper());
    private int step;
    private long stepAt, lastScroll;
    private View overlay;
    private TextView overlayText;

    public static boolean ready() { return instance != null; }
    public static boolean busy() { return running; }

    public static boolean start(List<Task> list, Listener l) {
        if (instance == null || running || list.isEmpty()) return false;
        tasks = list; index = 0; running = true; cancel = false; listener = l;
        instance.begin();
        return true;
    }

    public static void cancel() { cancel = true; }

    @Override protected void onServiceConnected() {
        instance = this;
        Util.prefs(this).edit().putBoolean(Revive.WANTED, true).apply();   // el usuario lo quiere activo (ver Revive)
        // El sistema puede arrancar el servicio sin que la app esté abierta: cargar la paleta para la capa
        Ui.apply(this);
        Vigilante.attach(this);
    }
    @Override public boolean onUnbind(Intent i) { Vigilante.detach(); instance = null; running = false; hideOverlay(); return super.onUnbind(i); }
    @Override public void onDestroy() { Vigilante.detach(); instance = null; running = false; super.onDestroy(); }
    @Override public void onAccessibilityEvent(AccessibilityEvent e) { /* el bucle de tick() lee la pantalla */ }
    @Override public void onInterrupt() {}

    // ---------- Bucle ----------

    private void begin() {
        showOverlay();
        next(false);
    }

    private void next(boolean advance) {
        if (advance) index++;
        if (cancel || index >= tasks.size()) { finish(); return; }
        Task t = tasks.get(index);
        updateOverlay(t);
        if (listener != null) listener.onProgress(index, tasks.size(), t);
        if (t.action == CACHE) t.before = Apps.cacheOf(this, t.pkg);
        // DNS: «pkg» es el nombre del servidor ("" = Automático) y se entra por Red e Internet
        Intent i = t.action == DNS ? new Intent(Settings.ACTION_WIRELESS_SETTINGS)
                : new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + t.pkg));
        i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK | Intent.FLAG_ACTIVITY_NO_ANIMATION
                | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS);
        try { startActivity(i); } catch (Exception e) { done(t, false, "No se pudo abrir Ajustes"); return; }
        setStep(t.action == DNS ? 20 : 1);
        h.postDelayed(this::tick, 400);
    }

    private void setStep(int s) { step = s; stepAt = System.currentTimeMillis(); }

    private void done(Task t, boolean ok, String msg) {
        t.ok = ok; t.result = msg;
        if (ok && t.action == STOP) Vigilante.stopped(this, t.pkg);
        if (ok && t.action == DNS) Util.prefs(this).edit().putString("dns.elegido", t.pkg).remove("aviso.dns").apply();   // "" = Automático
        if (ok && (t.action == DISABLE || t.action == ENABLE)) Util.putSet(this, "inhabilitadas", add(Util.set(this, "inhabilitadas"), t.pkg, t.action == DISABLE));
        if (ok && t.action == ENABLE) Vigilante.allowTele(this, t.pkg);   // la habilitó el usuario: el vigilante la deja
        Util.log(this, "Accesibilidad " + name(t.action) + " " + t.pkg + ": " + msg);
        step = 0;
        h.postDelayed(() -> next(true), 150);
    }

    private void finish() {
        running = false;
        h.removeCallbacksAndMessages(null);
        hideOverlay();
        Intent back = new Intent(this, MainActivity.class);
        back.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_REORDER_TO_FRONT);
        try { startActivity(back); } catch (Exception ignored) {}
        if (listener != null) listener.onDone(tasks, cancel);
    }

    private void tick() {
        if (!running || step == 0) return;
        if (cancel) { finish(); return; }
        Task t = tasks.get(index);
        if (System.currentTimeMillis() - stepAt > 8000) { done(t, false, "Ajustes no respondió a tiempo"); return; }
        AccessibilityNodeInfo root = settingsRoot();
        if (root != null) {
            try { act(t, root); } catch (Exception e) { done(t, false, "Error: " + e.getMessage()); return; }
        }
        if (running && step != 0) h.postDelayed(this::tick, 250);
    }

    private void act(Task t, AccessibilityNodeInfo root) {
        long elapsed = System.currentTimeMillis() - stepAt;
        switch (step) {
            case 20: { // Red e Internet → «DNS privado»
                AccessibilityNodeInfo n = byTitle(root, "dns privado", "private dns");
                if (n == null) { scroll(root); return; }
                click(n); setStep(21);
                break;
            }
            case 21: { // diálogo: elegir el modo y escribir el nombre del servidor
                String host = t.pkg;
                AccessibilityNodeInfo radio = byId(root, host.isEmpty() ? "com.android.settings:id/private_dns_mode_opportunistic"
                        : "com.android.settings:id/private_dns_mode_provider");
                if (radio == null) return;
                click(radio);
                if (!host.isEmpty()) {
                    AccessibilityNodeInfo edit = byId(root, "com.android.settings:id/private_dns_mode_provider_hostname");
                    if (edit == null) return;
                    android.os.Bundle b = new android.os.Bundle();
                    b.putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, host);
                    edit.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, b);
                }
                setStep(22);
                break;
            }
            case 22: { // comprobar el texto y pulsar «Guardar»
                if (elapsed < 300) return;
                String host = t.pkg;
                if (!host.isEmpty()) {
                    AccessibilityNodeInfo edit = byId(root, "com.android.settings:id/private_dns_mode_provider_hostname");
                    if (edit == null) return;
                    if (!host.equals(norm(edit.getText()))) {
                        android.os.Bundle b = new android.os.Bundle();
                        b.putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, host);
                        edit.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, b);
                        return;
                    }
                }
                AccessibilityNodeInfo ok = byId(root, "android:id/button1");
                if (ok == null || !ok.isEnabled()) return;
                click(ok); setStep(23);
                break;
            }
            case 23: { // comprobar el resumen de «DNS privado» en la lista
                if (elapsed < 800) return;
                if (byId(root, "com.android.settings:id/private_dns_radio_group") != null) {
                    if (elapsed > 2500) done(t, false, "Ajustes no aceptó el nombre del servidor");
                    return;
                }
                AccessibilityNodeInfo n = byTitle(root, "dns privado", "private dns");
                AccessibilityNodeInfo item = n == null ? null : clickable(n);
                AccessibilityNodeInfo sum = item == null ? null : byId(item, "android:id/summary");
                String s = sum == null ? "" : norm(sum.getText());
                if (t.pkg.isEmpty() ? s.startsWith("automatic") : s.contains(t.pkg)) {
                    done(t, true, t.pkg.isEmpty() ? "DNS privado en «Automático»" : "DNS privado: " + t.pkg);
                } else if (elapsed > 4000) done(t, false, "Ajustes muestra «" + (sum == null ? "?" : sum.getText()) + "»");
                break;
            }
            case 1: { // ficha de la app
                AccessibilityNodeInfo title = byId(root, "com.android.settings:id/entity_header_title");
                if (title == null) title = exact(root, norm(t.label));          // Android 17: ficha sin identificadores
                if (title == null || !same(title.getText(), t.label)) return;   // aún no es la ficha correcta
                if (t.action == DISABLE || t.action == ENABLE) {
                    AccessibilityNodeInfo b = byId(root, "com.android.settings:id/button2");
                    if (b == null) b = exact(root, "inhabilitar", "desactivar", "disable", "habilitar", "activar", "enable");
                    if (b == null) {
                        if (elapsed > 3000) done(t, false, "Esta app no se puede inhabilitar desde Ajustes");
                        return;
                    }
                    String txt = label(b);
                    boolean saysDisable = txt.startsWith("inhabilitar") || txt.startsWith("desactivar") || txt.startsWith("disable");
                    boolean saysEnable = !saysDisable && (txt.startsWith("habilitar") || txt.startsWith("activar") || txt.startsWith("enable"));
                    if (!saysDisable && !saysEnable) { done(t, false, "Esta app no se puede inhabilitar desde Ajustes"); return; }
                    if (t.action == DISABLE && saysEnable) { done(t, true, "Ya estaba inhabilitada"); return; }
                    if (t.action == ENABLE && saysDisable) { done(t, true, "Ya estaba habilitada"); return; }
                    if (!usable(b)) { done(t, false, "Android no deja inhabilitarla (botón en gris): solo se puede quitar desde el PC"); return; }
                    click(b); confirms = 0; setStep(t.action == DISABLE ? 7 : 8);
                } else if (t.action == STOP) {
                    AccessibilityNodeInfo b = byId(root, "com.android.settings:id/button3");
                    if (b == null) b = byText(root, "forzar", "force stop");
                    if (b == null) return;
                    if (!usable(b)) { done(t, true, "Ya estaba detenida"); return; }
                    click(b); setStep(3);
                } else if (t.action == CACHE) {
                    AccessibilityNodeInfo s = titled(root, "almacenamiento y cache", "almacenamiento", "storage & cache", "storage and cache", "storage");
                    if (s == null) { scroll(root); return; }
                    click(s); setStep(2);
                } else {
                    AccessibilityNodeInfo s = titled(root, "bateria", "battery", "uso de bateria en la app", "app battery usage");
                    if (s == null) s = batteryRow(root, 0);
                    if (s == null) { scroll(root); return; }
                    click(s); setStep(2);
                }
                break;
            }
            case 2: {
                if (t.action == CACHE) {
                    AccessibilityNodeInfo b = byId(root, "com.android.settings:id/button2");
                    if (b == null || !label(b).contains("cach")) b = byText(root, "borrar cache", "clear cache");
                    if (b == null) return;
                    if (elapsed < 300) return;   // dar tiempo a que se calcule el tamaño
                    if (!usable(b)) { t.freed = 0; done(t, true, "Sin caché"); return; }
                    click(b); setStep(4);
                } else {
                    String[] target = t.action == RESTRICT ? new String[]{"restringida", "restricted"}
                            : t.action == OPTIMIZE ? new String[]{"optimizado", "optimizada", "optimized"}
                            : new String[]{"sin restricciones", "unrestricted"};
                    AccessibilityNodeInfo n = byTitle(root, target);
                    if (n == null) { background(t, root, elapsed); return; }
                    AccessibilityNodeInfo item = clickable(n);
                    AccessibilityNodeInfo radio = item == null ? null : byClass(item, "RadioButton");
                    if (radio != null && radio.isChecked()) { done(t, true, "Ya estaba en «" + target[0] + "»"); return; }
                    click(n); setStep(5);
                }
                break;
            }
            case 9: { // Android 14 y posteriores: comprobar que «Permitir en segundo plano» quedó apagado
                if (elapsed < 600) return;
                AccessibilityNodeInfo sw = byId(root, BG_SWITCH);
                if (sw != null && !sw.isChecked()) {
                    Util.putSet(this, "restringidas", add(Util.set(this, "restringidas"), t.pkg, true));
                    done(t, true, "Batería: sin uso en segundo plano");
                } else if (elapsed > 3000) done(t, false, "No se pudo apagar «Permitir en segundo plano»");
                break;
            }
            case 3: { // diálogo «¿Forzar la detención?»
                AccessibilityNodeInfo ok = confirm(root);
                if (ok == null) return;
                click(ok); setStep(6);
                break;
            }
            case 4: { // comprobar la caché liberada
                if (elapsed < 900) return;
                long after = Apps.cacheOf(this, t.pkg);
                t.freed = (t.before > 0 && after >= 0) ? Math.max(0, t.before - after) : 0;
                done(t, true, after >= 0 && after < Math.max(t.before, 1) ? "Caché borrada" : "Pulsado «Borrar caché»");
                break;
            }
            case 5: { // comprobar el modo de batería
                if (elapsed < 500) return;
                String[] target = t.action == RESTRICT ? new String[]{"restringida", "restricted"}
                        : t.action == OPTIMIZE ? new String[]{"optimizado", "optimizada", "optimized"}
                        : new String[]{"sin restricciones", "unrestricted"};
                AccessibilityNodeInfo n = byTitle(root, target);
                AccessibilityNodeInfo item = n == null ? null : clickable(n);
                AccessibilityNodeInfo radio = item == null ? null : byClass(item, "RadioButton");
                if (radio != null && radio.isChecked()) {
                    if (t.action == RESTRICT) Util.putSet(this, "restringidas", add(Util.set(this, "restringidas"), t.pkg, true));
                    else Util.putSet(this, "restringidas", add(Util.set(this, "restringidas"), t.pkg, false));
                    done(t, true, "Batería: «" + target[0] + "»");
                } else if (elapsed > 2500) done(t, false, "No se pudo marcar «" + target[0] + "»");
                break;
            }
            case 7: { // diálogo «¿Inhabilitar la app?»
                AccessibilityNodeInfo ok = confirm(root);
                if (ok == null) return;
                click(ok); confirms++; setStep(8);
                break;
            }
            case 8: { // comprobar el estado; si sale otro diálogo (versión de fábrica), aceptarlo
                boolean want = t.action == ENABLE;
                if (Boolean.valueOf(want).equals(enabledState(t.pkg))) {
                    if (elapsed < 400) return;
                    done(t, true, want ? "Habilitada" : "Inhabilitada");
                    return;
                }
                AccessibilityNodeInfo ok = confirm(root);
                if (ok != null && confirms < 3 && elapsed > 500) { click(ok); confirms++; setStep(8); return; }
                if (elapsed > 6000) done(t, false, "Android no cambió su estado");
                break;
            }
            case 6: { // comprobar que se detuvo
                if (elapsed < 700) return;
                done(t, Apps.isStopped(this, t.pkg), Apps.isStopped(this, t.pkg) ? "Detenida" : "Android no la marcó como detenida");
                break;
            }
        }
    }

    private int confirms;
    private long lastTap;
    private static final String BG_SWITCH = "com.android.settings:id/switchWidget";

    /** Android 14 y posteriores: en vez de «Restringida» hay un interruptor «Permitir en segundo plano», y
     *  «Optimizado» y «Sin restricciones» están al pulsar esa fila (con el interruptor encendido). */
    private void background(Task t, AccessibilityNodeInfo root, long elapsed) {
        AccessibilityNodeInfo row = byTitle(root, "permitir en segundo plano", "permitir uso en segundo plano",
                "permitir el uso en segundo plano", "allow background usage", "background usage");
        AccessibilityNodeInfo sw = byId(root, BG_SWITCH);
        if (row == null || sw == null || System.currentTimeMillis() - lastTap < 1200) return;
        if (!sw.isEnabled()) { done(t, false, "Android no deja cambiar la batería de esta app"); return; }
        lastTap = System.currentTimeMillis();
        if (t.action == RESTRICT) {
            if (sw.isChecked()) click(sw);
            setStep(9);
        } else if (!sw.isChecked()) click(sw);
        else click(row);
    }

    /** true si está habilitada, null si no está instalada. */
    private Boolean enabledState(String pkg) {
        try {
            return getPackageManager().getApplicationInfo(pkg, android.content.pm.PackageManager.MATCH_DISABLED_COMPONENTS).enabled;
        } catch (Exception e) { return null; }
    }

    static java.util.Set<String> add(java.util.Set<String> s, String v, boolean on) { if (on) s.add(v); else s.remove(v); return s; }

    // ---------- Búsqueda de nodos ----------

    private AccessibilityNodeInfo settingsRoot() {
        try {
            AccessibilityNodeInfo first = null;
            for (AccessibilityWindowInfo w : getWindows()) {
                if (w.getType() == AccessibilityWindowInfo.TYPE_ACCESSIBILITY_OVERLAY) continue;
                AccessibilityNodeInfo r = w.getRoot();
                if (r == null || r.getPackageName() == null || !"com.android.settings".contentEquals(r.getPackageName())) continue;
                // En el paso del diálogo de confirmación, la ventana que importa es la del diálogo
                if ((step == 3 || step == 7 || step == 8 || step == 21 || step == 22) && confirm(r) != null) return r;
                if (first == null) first = r;
            }
            if (first != null) return first;
        } catch (Exception ignored) {}
        AccessibilityNodeInfo r = getRootInActiveWindow();
        if (r != null && r.getPackageName() != null && "com.android.settings".contentEquals(r.getPackageName())) return r;
        return null;
    }

    private static AccessibilityNodeInfo byId(AccessibilityNodeInfo root, String id) {
        List<AccessibilityNodeInfo> l = root.findAccessibilityNodeInfosByViewId(id);
        return l == null || l.isEmpty() ? null : l.get(0);
    }

    /** Un título (android:id/title) cuyo texto es exactamente alguno de los dados. */
    private static AccessibilityNodeInfo byTitle(AccessibilityNodeInfo root, String... texts) {
        List<AccessibilityNodeInfo> l = root.findAccessibilityNodeInfosByViewId("android:id/title");
        if (l != null) for (String want : texts) for (AccessibilityNodeInfo n : l) if (norm(n.getText()).equals(want)) return n;
        return null;
    }

    /** Fila por título; en Android 17 la ficha no tiene identificadores y se busca el texto exacto. */
    private static AccessibilityNodeInfo titled(AccessibilityNodeInfo root, String... texts) {
        AccessibilityNodeInfo n = byTitle(root, texts);
        return n != null ? n : exact(root, texts);
    }

    /** Nodo cuyo texto es exactamente alguno de los dados (sin tildes ni mayúsculas), por orden de preferencia. */
    private static AccessibilityNodeInfo exact(AccessibilityNodeInfo root, String... texts) {
        for (String w : texts) { AccessibilityNodeInfo n = walkExact(root, w, 0); if (n != null) return n; }
        return null;
    }

    private static AccessibilityNodeInfo walkExact(AccessibilityNodeInfo n, String want, int depth) {
        if (n == null || depth > 40) return null;
        if (norm(n.getText()).equals(want)) return n;
        for (int i = 0; i < n.getChildCount(); i++) {
            AccessibilityNodeInfo r = walkExact(n.getChild(i), want, depth + 1);
            if (r != null) return r;
        }
        return null;
    }

    /** «Uso de batería en la app» y sus variantes según el idioma y la versión. */
    private static AccessibilityNodeInfo batteryRow(AccessibilityNodeInfo n, int depth) {
        if (n == null || depth > 40) return null;
        String s = norm(n.getText());
        if (s.startsWith("uso de") && s.contains("bateria")) return n;
        for (int i = 0; i < n.getChildCount(); i++) {
            AccessibilityNodeInfo r = batteryRow(n.getChild(i), depth + 1);
            if (r != null) return r;
        }
        return null;
    }

    /** Botón de aceptar de un diálogo de Ajustes. Sin identificador, solo vale si también hay un «Cancelar». */
    private static AccessibilityNodeInfo confirm(AccessibilityNodeInfo root) {
        AccessibilityNodeInfo ok = byId(root, "android:id/button1");
        if (ok != null) return ok;
        if (exact(root, "cancelar", "cancel") == null) return null;
        return exact(root, "aceptar", "ok", "inhabilitar app", "inhabilitar aplicacion", "inhabilitar la app",
                "desactivar app", "desactivar aplicacion", "disable app", "forzar detencion", "force stop");
    }

    /** Texto de un botón; algunos lo llevan en la descripción (Android 16 y posteriores). */
    private static String label(AccessibilityNodeInfo b) {
        String s = norm(b.getText());
        return s.isEmpty() ? norm(b.getContentDescription()) : s;
    }

    /** false si el botón, o el contenedor que recibe la pulsación, está en gris. */
    private static boolean usable(AccessibilityNodeInfo n) {
        for (int d = 0; n != null && d < 4; d++, n = n.getParent()) {
            if (!n.isEnabled()) return false;
            if (n.isClickable()) return true;
        }
        return true;
    }

    private static AccessibilityNodeInfo byText(AccessibilityNodeInfo root, String... texts) {
        for (String want : texts) {
            List<AccessibilityNodeInfo> l = root.findAccessibilityNodeInfosByText(want);
            if (l != null) for (AccessibilityNodeInfo n : l) if (norm(n.getText()).contains(want)) return n;
        }
        // findAccessibilityNodeInfosByText no ignora tildes: búsqueda manual como respaldo
        return walkText(root, texts, 0);
    }

    private static AccessibilityNodeInfo walkText(AccessibilityNodeInfo n, String[] texts, int depth) {
        if (n == null || depth > 40) return null;
        String s = norm(n.getText());
        for (String w : texts) if (!s.isEmpty() && s.contains(w)) return n;
        for (int i = 0; i < n.getChildCount(); i++) {
            AccessibilityNodeInfo r = walkText(n.getChild(i), texts, depth + 1);
            if (r != null) return r;
        }
        return null;
    }

    private static AccessibilityNodeInfo byClass(AccessibilityNodeInfo n, String cls) {
        if (n == null) return null;
        if (n.getClassName() != null && n.getClassName().toString().endsWith(cls)) return n;
        for (int i = 0; i < n.getChildCount(); i++) {
            AccessibilityNodeInfo r = byClass(n.getChild(i), cls);
            if (r != null) return r;
        }
        return null;
    }

    private static AccessibilityNodeInfo clickable(AccessibilityNodeInfo n) {
        int d = 0;
        while (n != null && !n.isClickable() && d++ < 6) n = n.getParent();
        return n;
    }

    private static void click(AccessibilityNodeInfo n) {
        AccessibilityNodeInfo c = clickable(n);
        if (c != null) c.performAction(AccessibilityNodeInfo.ACTION_CLICK);
    }

    private void scroll(AccessibilityNodeInfo root) {
        if (System.currentTimeMillis() - lastScroll < 700) return;
        lastScroll = System.currentTimeMillis();
        AccessibilityNodeInfo list = byId(root, "com.android.settings:id/recycler_view");
        if (list == null) list = scrollable(root, 0);
        if (list != null) list.performAction(AccessibilityNodeInfo.ACTION_SCROLL_FORWARD);
    }

    private static AccessibilityNodeInfo scrollable(AccessibilityNodeInfo n, int depth) {
        if (n == null || depth > 40) return null;
        if (n.isScrollable()) return n;
        for (int i = 0; i < n.getChildCount(); i++) {
            AccessibilityNodeInfo r = scrollable(n.getChild(i), depth + 1);
            if (r != null) return r;
        }
        return null;
    }

    static String norm(CharSequence cs) {
        if (cs == null) return "";
        String s = Normalizer.normalize(cs.toString(), Normalizer.Form.NFD).replaceAll("\\p{M}", "");
        return s.toLowerCase(Locale.ROOT).trim();
    }

    private static boolean same(CharSequence a, String b) { return norm(a).equals(norm(b)); }

    static String name(int a) {
        switch (a) {
            case CACHE: return "borrar caché";
            case STOP: return "detener";
            case RESTRICT: return "restringir";
            case OPTIMIZE: return "optimizar";
            case DISABLE: return "inhabilitar";
            case ENABLE: return "habilitar";
            case DNS: return "DNS privado";
            default: return "sin restricciones";
        }
    }

    // ---------- Capa de progreso ----------

    private void showOverlay() {
        hideOverlay();
        Context c = this;
        FrameLayout f = new FrameLayout(c);
        f.setBackgroundColor(Ui.alpha(Ui.BG, 0xEE));
        LinearLayout card = Ui.card(c, Ui.ACCENT);
        card.addView(Ui.label(c, "Afinador Móvil", Ui.ACCENT_TEXT));
        card.addView(Ui.gap(c, 6));
        overlayText = Ui.text(c, "Preparando…", 16, Ui.TEXT, true);
        card.addView(overlayText);
        card.addView(Ui.gap(c, 4));
        card.addView(Ui.sub(c, "No toques la pantalla: la app está pulsando los botones de Ajustes por ti."));
        card.addView(Ui.buttons(c, Ui.ghost(c, "Cancelar", v -> { cancel = true; overlayText.setText("Cancelando…"); })));
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(-1, -2, Gravity.CENTER);
        int m = Ui.dp(c, 20);
        lp.leftMargin = m; lp.rightMargin = m;
        f.addView(card, lp);
        WindowManager.LayoutParams wp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
                PixelFormat.TRANSLUCENT);
        try {
            ((WindowManager) getSystemService(WINDOW_SERVICE)).addView(f, wp);
            overlay = f;
        } catch (Exception e) { overlay = null; }
    }

    private void updateOverlay(Task t) {
        if (overlayText != null)
            overlayText.setText(cap(name(t.action)) + " · " + (index + 1) + " de " + tasks.size() + "\n" + t.label);
    }

    private static String cap(String s) { return Character.toUpperCase(s.charAt(0)) + s.substring(1); }

    private void hideOverlay() {
        if (overlay != null) {
            try { ((WindowManager) getSystemService(WINDOW_SERVICE)).removeView(overlay); } catch (Exception ignored) {}
            overlay = null; overlayText = null;
        }
    }
}
