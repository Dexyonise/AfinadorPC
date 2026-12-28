using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AfinadorPC
{
    /// <summary>
    /// Ventana de confirmación con el tema de la app (sustituye a MessageBox, que siempre sale con el
    /// aspecto de Windows). Misma firma que MessageBox.Show para cambiarlo sin tocar la lógica.
    /// </summary>
    static class Dialog
    {
        public static MessageBoxResult Show(Window owner, string text, string caption = "Afinador PC",
            MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None,
            MessageBoxResult defaultResult = MessageBoxResult.None)
        {
            if (owner == null) owner = Application.Current != null ? Application.Current.MainWindow : null;
            var result = buttons == MessageBoxButton.OK ? MessageBoxResult.OK
                       : buttons == MessageBoxButton.OKCancel || buttons == MessageBoxButton.YesNoCancel ? MessageBoxResult.Cancel
                       : MessageBoxResult.No;

            var d = new Window
            {
                Title = caption, Width = 500, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = false, Background = Theme.Background, Foreground = Theme.Text,
                FontFamily = Theme.Font, FontWeight = FontWeights.Medium, FontSize = 15.5
            };
            if (owner != null && owner.IsVisible) d.Owner = owner;
            if (owner != null) foreach (var key in owner.Resources.Keys) d.Resources[key] = owner.Resources[key];
            d.SourceInitialized += delegate { Theme.TitleBar(d); };

            // Color e icono según el tipo de aviso
            string accent, glyph;
            switch (image)
            {
                case MessageBoxImage.Error: accent = "Danger"; glyph = "✕"; break;
                case MessageBoxImage.Warning: accent = "Amber"; glyph = "!"; break;
                case MessageBoxImage.Question: accent = "Accent"; glyph = "?"; break;
                default: accent = "Green"; glyph = "i"; break;
            }
            var accentBrush = (d.TryFindResource(accent) as Brush) ?? Theme.Green;

            var card = new Border
            {
                Background = (d.TryFindResource("Card") as Brush) ?? Theme.Card,
                BorderBrush = (d.TryFindResource("CardBorder") as Brush) ?? Theme.Border,
                BorderThickness = new Thickness(1), Margin = new Thickness(14)
            };
            var outer = new DockPanel();
            var body = new DockPanel { Margin = new Thickness(22, 20, 22, 20) };
            var buttonsRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            DockPanel.SetDock(buttonsRow, Dock.Bottom);
            body.Children.Add(buttonsRow);

            var icon = new Border
            {
                Width = 36, Height = 36, BorderBrush = accentBrush, BorderThickness = new Thickness(2),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 16, 0),
                Child = new TextBlock { Text = glyph, Foreground = accentBrush, FontSize = 19, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            DockPanel.SetDock(icon, Dock.Left);
            body.Children.Add(icon);

            // Primera línea como título si el texto viene en párrafos
            string title = null, msg = text ?? "";
            int cut = msg.IndexOf("\n\n", StringComparison.Ordinal);
            if (cut > 0 && cut < 120) { title = msg.Substring(0, cut); msg = msg.Substring(cut + 2); }
            var texts = new StackPanel();
            if (title != null) texts.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = (d.TryFindResource("Text") as Brush) ?? Theme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            texts.Children.Add(new TextBlock { Text = msg, TextWrapping = TextWrapping.Wrap, Foreground = (d.TryFindResource("Text2") as Brush) ?? Theme.Text, LineHeight = 21 });
            body.Children.Add(texts);

            outer.Children.Add(body);
            card.Child = outer;
            d.Content = card;

            Action<string, MessageBoxResult, bool, bool> add = (label, res, primary, cancel) =>
            {
                var b = new Button
                {
                    Content = label, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0),
                    Style = d.TryFindResource(primary ? "Primary" : "Ghost") as Style, IsCancel = cancel,
                    IsDefault = res == defaultResult
                };
                b.Click += delegate { result = res; d.Close(); };
                buttonsRow.Children.Add(b);
                if (res == defaultResult || (defaultResult == MessageBoxResult.None && primary)) d.Loaded += delegate { b.Focus(); };
            };
            switch (buttons)
            {
                case MessageBoxButton.YesNo:
                    add("Sí", MessageBoxResult.Yes, true, false); add("No", MessageBoxResult.No, false, true); break;
                case MessageBoxButton.YesNoCancel:
                    add("Sí", MessageBoxResult.Yes, true, false); add("No", MessageBoxResult.No, false, false); add("Cancelar", MessageBoxResult.Cancel, false, true); break;
                case MessageBoxButton.OKCancel:
                    add("Aceptar", MessageBoxResult.OK, true, false); add("Cancelar", MessageBoxResult.Cancel, false, true); break;
                default:
                    add("Aceptar", MessageBoxResult.OK, true, true); break;
            }
            d.ShowDialog();
            return result;
        }

        public static MessageBoxResult Show(string text, string caption = "Afinador PC",
            MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
        { return Show((Window)null, text, caption, buttons, image); }
    }
}
