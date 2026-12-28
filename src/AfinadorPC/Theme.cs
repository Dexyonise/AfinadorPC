using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace AfinadorPC
{
    /// <summary>
    /// Cinco paletas (Palettes). Un acento por paleta; rojo y ámbar solo para estados. El menú es oscuro en todas.
    /// La interfaz usa DynamicResource, así que cambiar de tema es sustituir los recursos de la
    /// ventana. Los pinceles que se asignan desde código (estados, impacto…) son instancias
    /// compartidas a las que se les cambia el color, para que se actualicen solas.
    /// </summary>
    static class Theme
    {
        public const string SettingKey = "tema";

        // ---- Letra: Noto Sans (la de Hapi), incrustada en el .exe ----
        static readonly string[] FontFiles = { "NotoSans-Regular.ttf", "NotoSans-Medium.ttf", "NotoSans-SemiBold.ttf", "NotoSans-Bold.ttf", "NotoSans-ExtraBold.ttf" };
        static FontFamily font;

        /// <summary>
        /// Noto Sans no viene con Windows: se extrae de los recursos a %LOCALAPPDATA%\AfinadorPCuentes
        /// (solo si falta o cambió) y se carga desde ahí, sin instalarla en el sistema.
        /// Si algo falla, se usa Segoe UI.
        /// </summary>
        public static FontFamily Font
        {
            get
            {
                if (font != null) return font;
                try
                {
                    string dir = System.IO.Path.Combine(AppPaths.DataDir, "fuentes");
                    System.IO.Directory.CreateDirectory(dir);
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    foreach (var f in FontFiles)
                        using (var s = asm.GetManifestResourceStream("AfinadorPC.Fonts." + f))
                        {
                            string dest = System.IO.Path.Combine(dir, f);
                            var fi = new System.IO.FileInfo(dest);
                            if (fi.Exists && fi.Length == s.Length) continue;
                            using (var o = System.IO.File.Create(dest)) s.CopyTo(o);
                        }
                    font = new FontFamily(new Uri(dir + "\\"), "./#Noto Sans, Segoe UI");
                }
                catch { font = new FontFamily("Segoe UI"); }
                return font;
            }
        }
        public static bool IsDark { get; private set; }

        // ---- Pinceles para el código (se recolorean al cambiar de tema) ----
        public static readonly SolidColorBrush Text = new SolidColorBrush();
        public static readonly SolidColorBrush Muted = new SolidColorBrush();
        public static readonly SolidColorBrush Background = new SolidColorBrush();
        public static readonly SolidColorBrush Card = new SolidColorBrush();
        public static readonly SolidColorBrush Border = new SolidColorBrush();
        /// <summary>Correcto / activo (versión para texto).</summary>
        public static readonly SolidColorBrush Green = new SolidColorBrush();
        /// <summary>Error / alerta / impacto alto.</summary>
        public static readonly SolidColorBrush Danger = new SolidColorBrush();
        /// <summary>Aviso / impacto medio (legible sobre el fondo del tema).</summary>
        public static readonly SolidColorBrush Warn = new SolidColorBrush();

        static readonly Dictionary<string, string> Light = new Dictionary<string, string>
        {
            // Superficies
            { "Bg", "#EDF0ED" }, { "Card", "#FFFFFF" }, { "CardBorder", "#D0D8D3" }, { "HeadLine", "#D0D8D3" },
            { "RowLine", "#E4E9E6" }, { "DetailBg", "#F4F6F4" }, { "Track", "#DAE1DC" },
            // Texto oscuro, por legibilidad (a petición del usuario)
            { "Text", "#14201A" }, { "Text2", "#2A3830" }, { "Sub", "#435149" }, { "Faint", "#55635B" },
            // Acento y estados (con su versión para texto)
            { "Accent", "#1B6B4C" }, { "AccentText", "#17603F" }, { "AccentHover", "#23805C" }, { "AccentPressed", "#124B35" }, { "OnAccent", "#FFFFFF" },
            { "Green", "#1B7F4B" }, { "GreenText", "#17703F" }, { "Danger", "#B92C2C" }, { "Amber", "#C98A1B" }, { "Warn", "#855600" },
            // Controles
            { "GhostBorder", "#9BA9A1" }, { "GhostHover", "#E3EBE6" }, { "CheckBorder", "#74837A" },
            { "SwitchOff", "#74837A" }, { "Knob", "#FFFFFF" }, { "Thumb", "#A3B0A8" }, { "Overlay", "#D9EDF0ED" },
            // Menú
            { "SideBg", "#17352B" }, { "SideText", "#E1EBE5" }, { "SideSub", "#A9C0B4" }, { "SideHover", "#23483B" }, { "SideLine", "#4A6E60" }
        };

        static readonly Dictionary<string, string> Dark = new Dictionary<string, string>
        {
            { "Bg", "#212925" }, { "Card", "#2A342F" }, { "CardBorder", "#404D46" }, { "HeadLine", "#404D46" },
            { "RowLine", "#36423C" }, { "DetailBg", "#232B27" }, { "Track", "#3D4A43" },
            { "Text", "#EFF4F0" }, { "Text2", "#D5DED8" }, { "Sub", "#B4C1B9" }, { "Faint", "#9BAAA1" },
            { "Accent", "#8CCFA8" }, { "AccentText", "#9AD9B4" }, { "AccentHover", "#A8DFBF" }, { "AccentPressed", "#72B891" }, { "OnAccent", "#10231A" },
            { "Green", "#7CC79B" }, { "GreenText", "#93D6AE" }, { "Danger", "#F4958A" }, { "Amber", "#E0B050" }, { "Warn", "#E8C06C" },
            { "GhostBorder", "#5B6A62" }, { "GhostHover", "#35423B" }, { "CheckBorder", "#87968D" },
            { "SwitchOff", "#87968D" }, { "Knob", "#10231A" }, { "Thumb", "#55645C" }, { "Overlay", "#D9212925" },
            { "SideBg", "#0F1613" }, { "SideText", "#DDE7E1" }, { "SideSub", "#98A99F" }, { "SideHover", "#19221E" }, { "SideLine", "#46554D" }
        };

        // Oscuro neutro, acento azul
        static readonly Dictionary<string, string> Neutral = new Dictionary<string, string>
        {
            { "Bg", "#1E1F22" }, { "Card", "#292B2F" }, { "CardBorder", "#42454B" }, { "HeadLine", "#42454B" }, { "RowLine", "#35383D" }, { "DetailBg", "#222427" },
            { "Track", "#3D4046" }, { "Text", "#F2F3F5" }, { "Text2", "#D8DADF" }, { "Sub", "#B7BBC3" }, { "Faint", "#9DA2AC" }, { "Accent", "#8AB4F8" },
            { "AccentText", "#A3C4FA" }, { "AccentHover", "#A6C6FA" }, { "AccentPressed", "#6D9BE6" }, { "OnAccent", "#10203A" }, { "Green", "#7CC79B" }, { "GreenText", "#93D6AE" },
            { "Danger", "#F4958A" }, { "Amber", "#E0B050" }, { "Warn", "#E8C06C" }, { "GhostBorder", "#5F646D" }, { "GhostHover", "#34373D" }, { "CheckBorder", "#8A8F99" },
            { "SwitchOff", "#8A8F99" }, { "Knob", "#10203A" }, { "Thumb", "#585C65" }, { "Overlay", "#D91E1F22" }, { "SideBg", "#121315" }, { "SideText", "#E3E5E8" },
            { "SideSub", "#9EA3AC" }, { "SideHover", "#212326" }, { "SideLine", "#4A4D54" }
        };

        // Neón: fondo casi negro, acento cian
        static readonly Dictionary<string, string> Neon = new Dictionary<string, string>
        {
            { "Bg", "#0B0C16" }, { "Card", "#141628" }, { "CardBorder", "#2C3158" }, { "HeadLine", "#2C3158" }, { "RowLine", "#20243F" }, { "DetailBg", "#0F1120" },
            { "Track", "#2A2F54" }, { "Text", "#F3F5FF" }, { "Text2", "#D7DCF7" }, { "Sub", "#AFB7E0" }, { "Faint", "#97A0CE" }, { "Accent", "#00E5FF" },
            { "AccentText", "#3DECFF" }, { "AccentHover", "#6BF1FF" }, { "AccentPressed", "#00BDD4" }, { "OnAccent", "#04161C" }, { "Green", "#00F58F" }, { "GreenText", "#2BFFA5" },
            { "Danger", "#FF6FA3" }, { "Amber", "#FFC233" }, { "Warn", "#FFCB52" }, { "GhostBorder", "#4A5290" }, { "GhostHover", "#1C2142" }, { "CheckBorder", "#7D87C4" },
            { "SwitchOff", "#7D87C4" }, { "Knob", "#04161C" }, { "Thumb", "#454D8A" }, { "Overlay", "#D90B0C16" }, { "SideBg", "#06060D" }, { "SideText", "#E6E9FF" },
            { "SideSub", "#98A1D6" }, { "SideHover", "#16192F" }, { "SideLine", "#3C4378" }
        };

        // Claro cálido: crema y terracota
        static readonly Dictionary<string, string> Warm = new Dictionary<string, string>
        {
            { "Bg", "#F6EEE2" }, { "Card", "#FFFBF4" }, { "CardBorder", "#E0D2BE" }, { "HeadLine", "#E0D2BE" }, { "RowLine", "#EFE4D4" }, { "DetailBg", "#FAF3E8" },
            { "Track", "#E9DCC8" }, { "Text", "#2A1C14" }, { "Text2", "#403025" }, { "Sub", "#574437" }, { "Faint", "#685748" }, { "Accent", "#A6431C" },
            { "AccentText", "#933814" }, { "AccentHover", "#BC5329" }, { "AccentPressed", "#7E3010" }, { "OnAccent", "#FFFFFF" }, { "Green", "#4E7A2E" }, { "GreenText", "#42691F" },
            { "Danger", "#B3261E" }, { "Amber", "#C98A1B" }, { "Warn", "#855100" }, { "GhostBorder", "#B59F86" }, { "GhostHover", "#F2E5D2" }, { "CheckBorder", "#8F7A65" },
            { "SwitchOff", "#8F7A65" }, { "Knob", "#FFFFFF" }, { "Thumb", "#BFAA91" }, { "Overlay", "#D9F6EEE2" }, { "SideBg", "#4B2A1E" }, { "SideText", "#F6E9DC" },
            { "SideSub", "#D3B7A4" }, { "SideHover", "#623A2B" }, { "SideLine", "#855A48" }
        };

        /// <summary>Paleta elegible en el menú. El identificador se guarda en ajustes.ini («oscuro» y «claro» ya existían).</summary>
        public class Palette
        {
            public string Id, Name;
            public bool Dark;
            public Dictionary<string, string> Colors;
        }

        public static readonly Palette[] Palettes =
        {
            new Palette { Id = "oscuro", Name = "Verde oscuro", Dark = true, Colors = Dark },
            new Palette { Id = "claro", Name = "Claro", Dark = false, Colors = Light },
            new Palette { Id = "neutro", Name = "Oscuro", Dark = true, Colors = Neutral },
            new Palette { Id = "neon", Name = "Neón", Dark = true, Colors = Neon },
            new Palette { Id = "calido", Name = "Claro cálido", Dark = false, Colors = Warm }
        };

        public static Palette Current { get; private set; }

        static Palette Find(string id)
        {
            foreach (var p in Palettes) if (p.Id == id) return p;
            return Palettes[1];
        }

        public static Brush Brush(Palette p, string key) { var b = new SolidColorBrush(C(p.Colors[key])); b.Freeze(); return b; }

        static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        /// <summary>Aplica el tema a la ventana (y a los pinceles usados desde código).</summary>
        public static void Apply(FrameworkElement root, Palette palette)
        {
            Current = palette;
            IsDark = palette.Dark;
            var pal = palette.Colors;
            foreach (var kv in pal)
            {
                var b = new SolidColorBrush(C(kv.Value));
                b.Freeze();
                root.Resources[kv.Key] = b;
            }
            root.Resources["AppFont"] = Font;

            Text.Color = C(pal["Text"]);
            Muted.Color = C(pal["Sub"]);
            Background.Color = C(pal["Bg"]);
            Card.Color = C(pal["Card"]);
            Border.Color = C(pal["GhostBorder"]);
            Green.Color = C(pal["GreenText"]);
            Danger.Color = C(pal["Danger"]);
            Warn.Color = C(pal["Warn"]);
            var win = root as Window;
            if (win != null) TitleBar(win);
        }

        /// <summary>Hay que llamarlo en el hilo de la interfaz antes de usar los pinceles.</summary>
        public static void Init(FrameworkElement root)
        {
            Apply(root, Find(Settings.Get(SettingKey, "claro")));
            var win = root as Window;
            if (win != null) win.SourceInitialized += delegate { TitleBar(win); };
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Barra de título de Windows oscura en modo oscuro (Windows 10 20H1+ y 11).</summary>
        public static void TitleBar(Window win)
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                if (h == IntPtr.Zero) return;
                int on = IsDark ? 1 : 0;
                DwmSetWindowAttribute(h, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
        }
    }
}
