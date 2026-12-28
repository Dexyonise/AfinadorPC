package com.afinador.movil;

import android.content.BroadcastReceiver;
import android.content.ComponentName;
import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Build;
import android.provider.Settings;
import android.text.TextUtils;

import java.util.ArrayList;
import java.util.List;

/**
 * Que la app sobreviva a las actualizaciones (de la propia app o de Android/Sony).
 * Se ejecuta al actualizarse la app (MY_PACKAGE_REPLACED) y al encender el teléfono (BOOT_COMPLETED);
 * una actualización del sistema se detecta porque cambia Build.FINGERPRINT.
 *  - Servicio de accesibilidad (donde viven el vigilante y las tareas): Android a veces lo quita al actualizar.
 *    Si el usuario lo tenía activo y la app tiene WRITE_SECURE_SETTINGS, se vuelve a añadir a la lista,
 *    conservando los demás servicios. Si lo apagó el usuario, no se toca (ver MainActivity.onResume).
 *  - Ajustes de Android aplicados desde la app: se vuelven a poner (no necesitan el servicio).
 *  - Limpieza automática: se vuelve a programar solo si se perdió (reprogramarla reiniciaría su plazo).
 * Lo que la app no puede rehacer sola (apps de fábrica que vuelven) lo vigila el vigilante y avisa.
 */
public class Revive extends BroadcastReceiver {
    static final String WANTED = "acc.deseado";
    private static final String PRINT = "sistema.huella";

    @Override
    public void onReceive(Context c, Intent i) {
        String act = i.getAction();
        boolean replaced = Intent.ACTION_MY_PACKAGE_REPLACED.equals(act);
        if (!replaced && !Intent.ACTION_BOOT_COMPLETED.equals(act)) return;
        SharedPreferences p = Util.prefs(c);
        String old = p.getString(PRINT, null);
        boolean system = old != null && !old.equals(Build.FINGERPRINT);
        p.edit().putString(PRINT, Build.FINGERPRINT).apply();

        List<String> done = new ArrayList<>();
        if ((replaced || system) && p.getBoolean(WANTED, false) && !Util.hasAccessibility(c) && enableAccessibility(c))
            done.add("servicio de accesibilidad (vigilante y tareas)");
        if (Vigilante.enabled(c)) {
            try { done.addAll(Tweaks.guard(c)); } catch (Exception e) { Util.log(c, "Revive (ajustes): " + e); }
        }
        if (p.getBoolean("auto.activa", false) && !AutoCleanJob.scheduled(c)) { AutoCleanJob.schedule(c); done.add("limpieza automática"); }

        String why = replaced ? "Afinador Móvil se actualizó" : system ? "Android se actualizó (" + Build.DISPLAY + ")" : null;
        if (!done.isEmpty()) Vigilante.record(c, (why != null ? why : "Al encender") + ": se volvió a poner " + TextUtils.join(", ", done) + ".");
        else if (why != null) Util.log(c, why + ": no hacía falta rehacer nada.");
    }

    /** Añade el servicio de la app a los de accesibilidad activos (sin quitar los demás). Necesita WRITE_SECURE_SETTINGS. */
    static boolean enableAccessibility(Context c) {
        if (Util.hasAccessibility(c)) return true;
        if (Util.protegido(c)) return false;   // la bloqueó el usuario con la Protección Avanzada: se respeta
        if (!Tweaks.canWrite(c)) return false;
        try {
            ContentResolver cr = c.getContentResolver();
            String me = new ComponentName(c, Automator.class).flattenToString();
            String cur = Settings.Secure.getString(cr, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
            Settings.Secure.putString(cr, Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES, TextUtils.isEmpty(cur) ? me : cur + ":" + me);
            Settings.Secure.putInt(cr, Settings.Secure.ACCESSIBILITY_ENABLED, 1);
            Util.prefs(c).edit().putBoolean(WANTED, true).apply();
            Util.log(c, "Accesibilidad reactivada (antes: " + cur + ")");
            return true;
        } catch (Exception e) {
            Util.log(c, "No se pudo reactivar la accesibilidad: " + e);
            return false;
        }
    }
}
