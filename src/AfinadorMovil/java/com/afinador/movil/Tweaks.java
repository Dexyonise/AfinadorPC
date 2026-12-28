package com.afinador.movil;

import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.provider.Settings;

import java.util.ArrayList;
import java.util.List;
import java.util.Set;

/**
 * Ajustes de Android (como «Ajustes de Windows» en el PC). Se cambian directamente en Settings.Global,
 * lo que exige el permiso WRITE_SECURE_SETTINGS: Android no deja pedirlo en pantalla, se concede una vez
 * desde el PC con «adb shell pm grant com.afinador.movil android.permission.WRITE_SECURE_SETTINGS»
 * (se retira con «pm revoke» o al desinstalar la app). Sin él, cada ajuste abre su pantalla de Ajustes.
 * Lo aplicado entra en «ajustes.mantener» y el vigilante lo vuelve a poner si algo lo deshace.
 * Los valores de antes se guardan en «ajuste.orig.<clave>» para revertir exactamente.
 */
final class Tweaks {
    private Tweaks() {}

    static final class Def {
        final String id, title, why, effect;
        final String[] keys;
        final String on;
        final boolean tele;
        final String screen;
        Def(String id, String title, String why, String effect, String[] keys, String on, boolean tele, String screen) {
            this.id = id; this.title = title; this.why = why; this.effect = effect; this.keys = keys; this.on = on; this.tele = tele; this.screen = screen;
        }
    }

    private static final String SCAN = "android.settings.LOCATION_SCANNING_SETTINGS";
    private static final String DEV = Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS;
    private static final String WIFI = "android.settings.WIFI_IP_SETTINGS";

    static final Def[] ALL = {
            new Def("wifi_scan", "Búsqueda de Wi‑Fi para la ubicación",
                    "Con el Wi‑Fi apagado, el teléfono sigue buscando redes y se las pasa a Google para ubicarte.",
                    "La ubicación puede ser algo menos precisa en interiores. El Wi‑Fi funciona igual.",
                    new String[]{"wifi_scan_always_enabled"}, "0", true, SCAN),
            new Def("ble_scan", "Búsqueda de Bluetooth para la ubicación",
                    "Con el Bluetooth apagado, el teléfono sigue buscando dispositivos cercanos para la ubicación.",
                    "Nada que notes: el Bluetooth funciona igual.",
                    new String[]{"ble_scan_always_enabled"}, "0", true, SCAN),
            new Def("app_error", "Botón «Enviar informe» de fallos",
                    "Cuando una app se cierra de golpe, Android ofrece enviar el informe a Google.",
                    "Ya no aparece ese botón. Las apps funcionan igual.",
                    new String[]{"send_action_app_error"}, "0", true, null),
            new Def("mobile_always", "Datos móviles siempre activos",
                    "Mantiene la conexión de datos encendida aunque estés en Wi‑Fi, para cambiar de red más rápido. Gasta batería.",
                    "Ahorra batería. Al salir del Wi‑Fi, los datos tardan un segundo más en conectarse.",
                    new String[]{"mobile_data_always_on"}, "0", false, DEV),
            new Def("wifi_wakeup", "Activar el Wi‑Fi automáticamente",
                    "Enciende el Wi‑Fi solo cerca de redes guardadas, usando la búsqueda de ubicación.",
                    "El Wi‑Fi solo se enciende cuando tú lo enciendes.",
                    new String[]{"wifi_wakeup_enabled"}, "0", false, WIFI),
            new Def("open_net", "Aviso de redes Wi‑Fi abiertas",
                    "Notificación cuando hay una red pública cerca.",
                    "Deja de avisar. Las redes se pueden buscar igual.",
                    new String[]{"wifi_networks_available_notification_on"}, "0", false, WIFI),
            new Def("anim", "Animaciones más rápidas",
                    "Reduce a la mitad la duración de las animaciones al abrir apps y menús (0,5×).",
                    "El teléfono se siente más ágil. Nada deja de funcionar.",
                    new String[]{"window_animation_scale", "transition_animation_scale", "animator_duration_scale"}, "0.5", false, DEV),
    };

    static final String KEEP = "ajustes.mantener";
    private static final String NULL = "\u0000";

    static Def find(String id) { for (Def d : ALL) if (d.id.equals(id)) return d; return null; }

    static List<Def> list(boolean tele) {
        List<Def> l = new ArrayList<>();
        for (Def d : ALL) if (d.tele == tele) l.add(d);
        return l;
    }

    static boolean canWrite(Context c) {
        return c.checkSelfPermission("android.permission.WRITE_SECURE_SETTINGS") == PackageManager.PERMISSION_GRANTED;
    }

    private static boolean same(String v, String want) {
        if (v == null) return false;
        try { return Float.parseFloat(v) == Float.parseFloat(want); } catch (Exception e) { return v.equals(want); }
    }

    /** true si el ajuste está aplicado (todas sus claves con el valor del ajuste). */
    static boolean isOn(Context c, Def d) {
        ContentResolver cr = c.getContentResolver();
        for (String k : d.keys) {
            String v = Settings.Global.getString(cr, k);
            // Sin valor guardado: Android usa el de fábrica (activado en todos estos)
            if (!same(v, d.on)) return false;
        }
        return true;
    }

    /** Aplica o revierte. Devuelve false si Android no deja escribir. */
    static boolean set(Context c, Def d, boolean on) {
        if (!canWrite(c)) return false;
        ContentResolver cr = c.getContentResolver();
        SharedPreferences p = Util.prefs(c);
        SharedPreferences.Editor ed = p.edit();
        try {
            for (String k : d.keys) {
                String ok = "ajuste.orig." + k;
                if (on) {
                    if (!p.contains(ok)) { String v = Settings.Global.getString(cr, k); ed.putString(ok, v == null ? NULL : v); }
                    Settings.Global.putString(cr, k, d.on);
                } else {
                    String orig = p.getString(ok, null);
                    // Sin valor previo (o era el del ajuste): vuelve al de fábrica de Android
                    if (orig == null || orig.equals(NULL) || same(orig, d.on)) orig = d.on.equals("0") ? "1" : "1.0";
                    Settings.Global.putString(cr, k, orig);
                    ed.remove(ok);
                }
            }
        } catch (Exception e) {
            Util.log(c, "Ajuste " + d.id + ": " + e);
            return false;
        }
        ed.apply();
        Set<String> keep = Util.set(c, KEEP);
        if (on) keep.add(d.id); else keep.remove(d.id);
        Util.putSet(c, KEEP, keep);
        Util.log(c, "Ajuste " + d.id + (on ? " aplicado" : " revertido"));
        return true;
    }

    /** DNS privado sin pasar por Ajustes («» = Automático). Comprueba que quedó escrito. */
    static boolean dns(Context c, String host) {
        if (!canWrite(c)) return false;
        ContentResolver cr = c.getContentResolver();
        String mode = host.isEmpty() ? "opportunistic" : "hostname";
        try {
            if (!host.isEmpty()) Settings.Global.putString(cr, "private_dns_specifier", host);
            Settings.Global.putString(cr, "private_dns_mode", mode);
            boolean ok = mode.equals(Settings.Global.getString(cr, "private_dns_mode"))
                    && (host.isEmpty() || host.equals(Settings.Global.getString(cr, "private_dns_specifier")));
            if (ok) Util.prefs(c).edit().putString("dns.elegido", host).remove("aviso.dns").apply();
            Util.log(c, "DNS privado → " + (host.isEmpty() ? "Automático" : host) + ": " + (ok ? "hecho" : "no quedó escrito"));
            return ok;
        } catch (Exception e) { Util.log(c, "DNS privado: " + e); return false; }
    }

    /** Vigilante: vuelve a poner lo que el usuario aplicó si algo lo deshizo. Devuelve los nombres. */
    static List<String> guard(Context c) {
        List<String> fixed = new ArrayList<>();
        if (!canWrite(c)) return fixed;
        for (String id : Util.set(c, KEEP)) {
            Def d = find(id);
            if (d == null || isOn(c, d)) continue;
            if (set(c, d, true)) fixed.add(d.title);
        }
        return fixed;
    }

    static Intent screen(Def d) {
        return d.screen == null ? new Intent(Settings.ACTION_SETTINGS) : new Intent(d.screen);
    }
}
