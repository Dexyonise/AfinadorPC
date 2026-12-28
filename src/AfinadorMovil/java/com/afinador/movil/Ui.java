package com.afinador.movil;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.LayerDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.text.TextUtils;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.CheckBox;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

/**
 * Aspecto de la app: las cinco paletas de Afinador PC, botones siempre cuadrados
 * y ningún texto cortado con «…» (todo se ajusta en varias líneas).
 */
public final class Ui {
    private Ui() {}

    /** Paleta elegible en Ajustes. Mismos identificadores y colores que en Afinador PC (Theme.cs). */
    public static final class Palette {
        final String id, name;
        final boolean dark;
        final int[] colors;
        Palette(String id, String name, boolean dark, String... hex) {
            this.id = id; this.name = name; this.dark = dark;
            colors = new int[hex.length];
            for (int i = 0; i < hex.length; i++) colors[i] = c(hex[i]);
        }
    }

    // Orden: BG, CARD, BORDER, TRACK, TEXT, TEXT2, SUB, FAINT, ACCENT, ACCENT_TEXT, ON_ACCENT, GREEN, GREEN_TEXT, DANGER, AMBER, WARN, GHOST_BORDER, CHECK_BORDER, NAV_BG, NAV_SUB, NAV_LINE
    public static final Palette[] PALETTES = {
        new Palette("oscuro", "Verde oscuro", true,
            "#212925", "#2A342F", "#404D46", "#3D4A43", "#EFF4F0", "#D5DED8", "#B4C1B9", "#9BAAA1",
            "#8CCFA8", "#9AD9B4", "#10231A", "#7CC79B", "#93D6AE", "#F4958A", "#E0B050", "#E8C06C",
            "#5B6A62", "#87968D", "#0F1613", "#98A99F", "#46554D"),
        new Palette("claro", "Claro", false,
            "#EDF0ED", "#FFFFFF", "#D0D8D3", "#DAE1DC", "#14201A", "#2A3830", "#435149", "#55635B",
            "#1B6B4C", "#17603F", "#FFFFFF", "#1B7F4B", "#17703F", "#B92C2C", "#C98A1B", "#855600",
            "#9BA9A1", "#74837A", "#17352B", "#A9C0B4", "#4A6E60"),
        new Palette("neutro", "Oscuro", true,
            "#1E1F22", "#292B2F", "#42454B", "#3D4046", "#F2F3F5", "#D8DADF", "#B7BBC3", "#9DA2AC",
            "#8AB4F8", "#A3C4FA", "#10203A", "#7CC79B", "#93D6AE", "#F4958A", "#E0B050", "#E8C06C",
            "#5F646D", "#8A8F99", "#121315", "#9EA3AC", "#4A4D54"),
        new Palette("neon", "Neón", true,
            "#0B0C16", "#141628", "#2C3158", "#2A2F54", "#F3F5FF", "#D7DCF7", "#AFB7E0", "#97A0CE",
            "#00E5FF", "#3DECFF", "#04161C", "#00F58F", "#2BFFA5", "#FF6FA3", "#FFC233", "#FFCB52",
            "#4A5290", "#7D87C4", "#06060D", "#98A1D6", "#3C4378"),
        new Palette("calido", "Claro cálido", false,
            "#F6EEE2", "#FFFBF4", "#E0D2BE", "#E9DCC8", "#2A1C14", "#403025", "#574437", "#685748",
            "#A6431C", "#933814", "#FFFFFF", "#4E7A2E", "#42691F", "#B3261E", "#C98A1B", "#855100",
            "#B59F86", "#8F7A65", "#4B2A1E", "#D3B7A4", "#855A48")
    };

    /** «paleta» guarda el identificador de una paleta o «sistema» (Neón de noche, Claro de día). */
    public static final String KEY = "paleta", SYSTEM = "sistema";

    public static boolean dark = true;
    /** Resplandor de los valores grandes y del título: solo en la paleta Neón. */
    public static boolean glow = true;

    // Paleta activa. ACCENT es para rellenos; ACCENT_TEXT, para texto. Rojo y ámbar, solo para estados.
    public static int BG, CARD, BORDER, TRACK, TEXT, TEXT2, SUB, FAINT, ACCENT, ACCENT_TEXT, ON_ACCENT, GREEN, GREEN_TEXT, DANGER, AMBER, WARN, GHOST_BORDER, CHECK_BORDER, NAV_BG, NAV_SUB, NAV_LINE, ON_DANGER;

    /** Paleta elegida. Hasta la 1.6.0 se guardaba en «tema»: su «oscuro» (azul noche y cian) equivale a Neón. */
    public static String chosen(Context ctx) {
        SharedPreferences p = Util.prefs(ctx);
        String id = p.getString(KEY, null);
        if (id != null) return id;
        String old = p.getString("tema", "oscuro");
        return old.equals("claro") || old.equals(SYSTEM) ? old : "neon";
    }

    /** Aplica la paleta elegida. */
    public static void apply(Context ctx) {
        String id = chosen(ctx);
        if (id.equals(SYSTEM)) {
            int night = ctx.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK;
            id = night == Configuration.UI_MODE_NIGHT_YES ? "neon" : "claro";
        }
        Palette p = PALETTES[3];
        for (Palette x : PALETTES) if (x.id.equals(id)) p = x;
        dark = p.dark;
        glow = p.id.equals("neon");
        int[] k = p.colors;
        BG = k[0]; CARD = k[1]; BORDER = k[2]; TRACK = k[3]; TEXT = k[4];
        TEXT2 = k[5]; SUB = k[6]; FAINT = k[7]; ACCENT = k[8]; ACCENT_TEXT = k[9];
        ON_ACCENT = k[10]; GREEN = k[11]; GREEN_TEXT = k[12]; DANGER = k[13]; AMBER = k[14];
        WARN = k[15]; GHOST_BORDER = k[16]; CHECK_BORDER = k[17]; NAV_BG = k[18]; NAV_SUB = k[19];
        NAV_LINE = k[20];
        ON_DANGER = dark ? BG : Color.WHITE;
    }

    /** Muestra de una paleta: menú, tarjeta y acento, como en Afinador PC. */
    public static Drawable swatch(Context ctx, Palette p) {
        int w = dp(ctx, 12), h = dp(ctx, 18), line = Math.max(1, dp(ctx, 1));
        int[] cols = {p.colors[18], p.colors[1], p.colors[8]};
        Drawable[] ds = new Drawable[4];
        ds[0] = rect(GHOST_BORDER, 0, 0);
        for (int i = 0; i < 3; i++) ds[i + 1] = rect(cols[i], 0, 0);
        LayerDrawable ld = new LayerDrawable(ds);
        for (int i = 0; i < 3; i++) ld.setLayerInset(i + 1, line + i * w, line, line + (2 - i) * w, line);
        ld.setBounds(0, 0, 3 * w + 2 * line, h);
        return ld;
    }

    public static int c(String hex) { return Color.parseColor(hex); }

    public static int dp(Context ctx, float v) {
        return (int) TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, ctx.getResources().getDisplayMetrics());
    }

    public static int alpha(int color, int a) { return (color & 0x00FFFFFF) | (a << 24); }

    // ---------- Texto ----------

    public static TextView text(Context ctx, CharSequence s, float sp, int color, boolean bold) {
        TextView t = new TextView(ctx);
        t.setText(s);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.create("sans-serif", Typeface.BOLD));
        t.setEllipsize(null);
        t.setSingleLine(false);
        return t;
    }

    public static TextView body(Context ctx, CharSequence s) { return text(ctx, s, 14, TEXT, false); }
    public static TextView sub(Context ctx, CharSequence s) { return text(ctx, s, 12.5f, SUB, false); }

    /** Etiqueta en mayúsculas con espaciado, como los títulos de tarjeta de la skill. */
    public static TextView label(Context ctx, String s, int color) {
        TextView t = text(ctx, s.toUpperCase(), 11, color, true);
        t.setLetterSpacing(0.08f);
        return t;
    }

    /** Valor KPI grande del color de acento. */
    public static TextView kpi(Context ctx, String s, int color) {
        TextView t = text(ctx, s, 24, color, true);
        if (glow) t.setShadowLayer(18, 0, 0, alpha(color, 0x66));
        return t;
    }

    // ---------- Superficies ----------

    /** Tarjeta: fondo, borde fino y línea superior de acento (3 dp en claro, luminosa en oscuro). */
    public static LinearLayout card(Context ctx, int accent) {
        LinearLayout l = new LinearLayout(ctx);
        l.setOrientation(LinearLayout.VERTICAL);
        int r = dp(ctx, dark ? 16 : 10);
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(CARD);
        bg.setCornerRadius(r);
        bg.setStroke(Math.max(1, dp(ctx, dark ? 1 : 0.5f)), BORDER);
        if (accent != 0) {
            GradientDrawable top = new GradientDrawable();
            top.setColor(dark ? alpha(accent, 0xCC) : accent);
            top.setCornerRadii(new float[]{r, r, r, r, 0, 0, 0, 0});
            LayerDrawable ld = new LayerDrawable(new android.graphics.drawable.Drawable[]{bg, top});
            ld.setLayerHeight(1, dp(ctx, dark ? 2 : 3));
            ld.setLayerGravity(1, Gravity.TOP);
            l.setBackground(ld);
        } else {
            l.setBackground(bg);
        }
        int p = dp(ctx, dark ? 16 : 14);
        l.setPadding(p, dp(ctx, 14), p, dp(ctx, 14));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.bottomMargin = dp(ctx, 10);
        l.setLayoutParams(lp);
        return l;
    }

    public static LinearLayout row(Context ctx) {
        LinearLayout l = new LinearLayout(ctx);
        l.setOrientation(LinearLayout.HORIZONTAL);
        l.setGravity(Gravity.CENTER_VERTICAL);
        return l;
    }

    public static LinearLayout col(Context ctx) {
        LinearLayout l = new LinearLayout(ctx);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    public static LinearLayout.LayoutParams weight(float w) {
        return new LinearLayout.LayoutParams(0, -2, w);
    }

    /** Peso para tarjetas en fila: conserva el margen inferior de la tarjeta. */
    public static LinearLayout.LayoutParams cardWeight(Context ctx) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.bottomMargin = dp(ctx, 10);
        return lp;
    }

    public static View gap(Context ctx, int h) {
        View v = new View(ctx);
        v.setLayoutParams(new LinearLayout.LayoutParams(1, dp(ctx, h)));
        return v;
    }

    public static View hgap(Context ctx, int w) {
        View v = new View(ctx);
        v.setLayoutParams(new LinearLayout.LayoutParams(dp(ctx, w), 1));
        return v;
    }

    public static View divider(Context ctx) {
        View v = new View(ctx);
        v.setBackgroundColor(BORDER);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, Math.max(1, dp(ctx, 0.5f)));
        lp.topMargin = dp(ctx, 8); lp.bottomMargin = dp(ctx, 8);
        v.setLayoutParams(lp);
        return v;
    }

    /** Barra de datos: pista + relleno del color indicado (0..1). */
    public static View bar(Context ctx, double frac, int color) {
        FrameLayout f = new FrameLayout(ctx);
        GradientDrawable track = new GradientDrawable();
        track.setColor(TRACK); track.setCornerRadius(dp(ctx, 3));
        f.setBackground(track);
        View fill = new View(ctx);
        GradientDrawable fd = new GradientDrawable();
        fd.setColor(color); fd.setCornerRadius(dp(ctx, 3));
        fill.setBackground(fd);
        f.addView(fill, new FrameLayout.LayoutParams(0, -1));
        final double fr = Math.max(0, Math.min(1, frac));
        f.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> {
            int w = (int) ((r - l) * fr);
            ViewGroup.LayoutParams p = fill.getLayoutParams();
            if (p.width != w) { p.width = w; fill.setLayoutParams(p); }
        });
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, dp(ctx, dark ? 5 : 4));
        lp.topMargin = dp(ctx, 6); lp.bottomMargin = dp(ctx, 2);
        f.setLayoutParams(lp);
        return f;
    }

    // ---------- Botones (siempre cuadrados) ----------

    private static GradientDrawable rect(int fill, int stroke, int strokeW) {
        GradientDrawable d = new GradientDrawable();
        d.setShape(GradientDrawable.RECTANGLE);
        d.setCornerRadius(0);
        d.setColor(fill);
        if (stroke != 0) d.setStroke(strokeW, stroke);
        return d;
    }

    /** Botón principal: relleno del color de acento, esquinas rectas. */
    public static TextView primary(Context ctx, String s, View.OnClickListener on) {
        return button(ctx, s, on, ACCENT, ON_ACCENT, 0);
    }

    /** Botón de peligro (borrar, desinstalar). */
    public static TextView danger(Context ctx, String s, View.OnClickListener on) {
        return button(ctx, s, on, DANGER, ON_DANGER, 0);
    }

    /** Botón secundario: contorno. */
    public static TextView ghost(Context ctx, String s, View.OnClickListener on) {
        return button(ctx, s, on, Color.TRANSPARENT, ACCENT_TEXT, GHOST_BORDER);
    }

    private static TextView button(Context ctx, String s, View.OnClickListener on, int fill, int fg, int stroke) {
        TextView b = text(ctx, s.toUpperCase(), 12.5f, fg, true);
        b.setLetterSpacing(0.06f);
        b.setGravity(Gravity.CENTER);
        int ph = dp(ctx, 14), pv = dp(ctx, 11);
        b.setPadding(ph, pv, ph, pv);
        b.setMinHeight(dp(ctx, 44));
        StateListDrawable sl = new StateListDrawable();
        sl.addState(new int[]{-android.R.attr.state_enabled}, rect(alpha(fill == Color.TRANSPARENT ? TRACK : fill, 0x55), stroke, dp(ctx, 1)));
        sl.addState(new int[]{}, rect(fill, stroke, dp(ctx, 1)));
        b.setBackground(new RippleDrawable(ColorStateList.valueOf(alpha(fill == Color.TRANSPARENT ? ACCENT : Color.WHITE, 0x40)), sl, null));
        b.setClickable(true);
        b.setFocusable(true);
        if (on != null) b.setOnClickListener(on);
        return b;
    }

    /** Chip/pestaña seleccionable cuadrada (filtros, orden). */
    public static TextView chip(Context ctx, String s, boolean selected, View.OnClickListener on) {
        TextView b = text(ctx, s, 12.5f, selected ? ACCENT_TEXT : TEXT2, selected);
        b.setGravity(Gravity.CENTER);
        int ph = dp(ctx, 12), pv = dp(ctx, 8);
        b.setPadding(ph, pv, ph, pv);
        b.setBackground(rect(selected ? alpha(ACCENT, 0x22) : Color.TRANSPARENT, selected ? alpha(ACCENT, 0x99) : BORDER, dp(ctx, 1)));
        b.setClickable(true);
        if (on != null) b.setOnClickListener(on);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-2, -2);
        lp.rightMargin = dp(ctx, 6); lp.bottomMargin = dp(ctx, 6);
        b.setLayoutParams(lp);
        return b;
    }

    public static CheckBox check(Context ctx, boolean on) {
        CheckBox cb = new CheckBox(ctx);
        cb.setChecked(on);
        cb.setButtonTintList(new ColorStateList(new int[][]{{android.R.attr.state_checked}, {}}, new int[]{ACCENT, CHECK_BORDER}));
        cb.setPadding(0, 0, 0, 0);
        return cb;
    }

    /** Badge de estado (texto pequeño sobre fondo tenue del color). */
    public static TextView badge(Context ctx, String s, int color) {
        TextView t = text(ctx, s, 11, color, true);
        int p = dp(ctx, 6);
        t.setPadding(p, dp(ctx, 2), p, dp(ctx, 2));
        t.setBackground(rect(alpha(color, 0x22), 0, 0));
        return t;
    }

    /** Fila de botones que se reparten el ancho. */
    public static LinearLayout buttons(Context ctx, View... bs) {
        LinearLayout r = row(ctx);
        for (int i = 0; i < bs.length; i++) {
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
            if (i > 0) lp.leftMargin = dp(ctx, 8);
            r.addView(bs[i], lp);
        }
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.topMargin = dp(ctx, 10);
        r.setLayoutParams(lp);
        return r;
    }

    /** Contenedor que coloca hijos en filas que saltan de línea (para chips). */
    public static FlowLayout flow(Context ctx) { return new FlowLayout(ctx); }

    public static class FlowLayout extends ViewGroup {
        public FlowLayout(Context c) { super(c); }
        @Override protected void onMeasure(int wSpec, int hSpec) {
            int maxW = MeasureSpec.getSize(wSpec);
            int x = 0, y = 0, rowH = 0;
            for (int i = 0; i < getChildCount(); i++) {
                View ch = getChildAt(i);
                measureChild(ch, MeasureSpec.makeMeasureSpec(maxW, MeasureSpec.AT_MOST), hSpec);
                MarginLayoutParams lp = (MarginLayoutParams) ch.getLayoutParams();
                int w = ch.getMeasuredWidth() + lp.rightMargin, h = ch.getMeasuredHeight() + lp.bottomMargin;
                if (x + w > maxW && x > 0) { x = 0; y += rowH; rowH = 0; }
                x += w; rowH = Math.max(rowH, h);
            }
            setMeasuredDimension(maxW, y + rowH);
        }
        @Override protected void onLayout(boolean changed, int l, int t, int r, int b) {
            int maxW = r - l, x = 0, y = 0, rowH = 0;
            for (int i = 0; i < getChildCount(); i++) {
                View ch = getChildAt(i);
                MarginLayoutParams lp = (MarginLayoutParams) ch.getLayoutParams();
                int w = ch.getMeasuredWidth(), h = ch.getMeasuredHeight();
                if (x + w + lp.rightMargin > maxW && x > 0) { x = 0; y += rowH; rowH = 0; }
                ch.layout(x, y, x + w, y + h);
                x += w + lp.rightMargin; rowH = Math.max(rowH, h + lp.bottomMargin);
            }
        }
        @Override protected LayoutParams generateDefaultLayoutParams() { return new MarginLayoutParams(-2, -2); }
        @Override public LayoutParams generateLayoutParams(android.util.AttributeSet a) { return new MarginLayoutParams(getContext(), a); }
        @Override protected LayoutParams generateLayoutParams(LayoutParams p) { return new MarginLayoutParams(p); }
        @Override protected boolean checkLayoutParams(LayoutParams p) { return p instanceof MarginLayoutParams; }
    }

    public static void noEllipsis(TextView t) { t.setEllipsize((TextUtils.TruncateAt) null); }
}
