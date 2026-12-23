using System;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Lotse
{
    /// <summary>Small helpers, because the user interface is written in code instead of XAML.</summary>
    static class Ui
    {
        public static readonly Brush Back = new SolidColorBrush(Color.FromArgb(255, 18, 24, 32)), Panel = new SolidColorBrush(Color.FromArgb(255, 32, 41, 53)),
            Fore = new SolidColorBrush(Colors.White), Dim = new SolidColorBrush(Color.FromArgb(255, 150, 165, 182)), Accent = new SolidColorBrush(Color.FromArgb(255, 0, 153, 188)),
            None = new SolidColorBrush(Colors.Transparent);

        public static TextBlock Text(string text, double size = 18, Brush color = null, bool wrap = true)
        {
            return new TextBlock { Text = text ?? "", FontSize = size, Foreground = color ?? Fore, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis };
        }

        public static TextBlock Heading(string text) { var t = Text(text, 30); t.FontWeight = FontWeights.Light; t.Margin = new Thickness(0, 6, 0, 10); return t; }

        /// <summary>A tappable area. Border instead of Button, which brings its own margins and colours.</summary>
        public static Border Tap(UIElement content, Action action, Brush background = null, double padding = 12)
        {
            var b = new Border { Child = content, Background = background ?? None, Padding = new Thickness(padding) };
            b.PointerPressed += (s, e) => b.Opacity = .6;
            b.PointerExited += (s, e) => b.Opacity = 1;
            b.PointerCanceled += (s, e) => b.Opacity = 1;
            b.PointerCaptureLost += (s, e) => b.Opacity = 1;
            b.Tapped += (s, e) => { e.Handled = true; b.Opacity = 1; action(); };
            return b;
        }

        public static Border Symbol(string glyph, string name, Action action)
        {
            var t = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 22, Foreground = Fore, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var b = Tap(t, action, null, 0);
            b.Width = b.Height = 48;
            Windows.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
            return b;
        }

        /// <summary>A list entry with an optional second line and an optional button on the right.</summary>
        public static FrameworkElement Row(string title, string detail, Action action, string sideGlyph = null, Action side = null)
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(Text(title, 18, null, false));
            if (!string.IsNullOrEmpty(detail)) stack.Children.Add(Text(detail, 13, Dim, false));
            var grid = new Grid { MinHeight = 56, Margin = new Thickness(0, 0, 0, 2), Background = Panel };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(Tap(stack, action));
            if (side != null) { var s = Symbol(sideGlyph, "Mehr", side); s.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(s, 1); grid.Children.Add(s); }
            return grid;
        }

        public static FrameworkElement Switch(string title, string detail, bool on, Action<bool> changed)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var toggle = new ToggleSwitch { Header = title, IsOn = on, OnContent = "Ein", OffContent = "Aus", RequestedTheme = ElementTheme.Dark };
            toggle.Toggled += (s, e) => changed(toggle.IsOn);
            stack.Children.Add(toggle);
            if (detail != null) stack.Children.Add(Text(detail, 13, Dim));
            return stack;
        }

        public static FrameworkElement Choice(string title, string[] names, int selected, Action<int> changed)
        {
            var box = new ComboBox { Header = title, RequestedTheme = ElementTheme.Dark, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var n in names) box.Items.Add(n);
            box.SelectedIndex = selected;
            box.SelectionChanged += (s, e) => { if (box.SelectedIndex >= 0) changed(box.SelectedIndex); };
            return box;
        }

        public static string Size(long bytes)
        {
            return bytes < 0 ? "?" : bytes < 1024 * 1024 ? Math.Max(1, bytes / 1024) + " KB" : (bytes / 1048576.0).ToString("0.0") + " MB";
        }
    }
}
