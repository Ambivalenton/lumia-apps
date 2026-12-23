using System;
using System.Linq;
using Windows.ApplicationModel.Activation;
using Windows.UI;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace Suchtaste
{
    public sealed class App : Application
    {
        static readonly Brush back = new SolidColorBrush(Color.FromArgb(255, 18, 24, 32)), dim = new SolidColorBrush(Color.FromArgb(255, 150, 165, 182)),
            good = new SolidColorBrush(Color.FromArgb(255, 120, 200, 130)), bad = new SolidColorBrush(Color.FromArgb(255, 240, 150, 110)), white = new SolidColorBrush(Colors.White);

        static void Main(string[] args) { Start(p => new App()); }

        Switcher switcher;
        StackPanel page;

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            UnhandledException += (s, x) => { x.Handled = true; Show("Fehler: " + x.Message, bad); };
            page = new StackPanel { Margin = new Thickness(20, 40, 20, 40) };
            Window.Current.Content = new ScrollViewer { Content = page, Background = back, RequestedTheme = ElementTheme.Dark };
            Window.Current.Activate();
            switcher = new Switcher(new Windows.Globalization.GeographicRegion().CodeTwoLetter);
            Show(null, null);
        }

        /// <summary>Draws the page. Only reads, so opening the app changes nothing on the phone.</summary>
        void Show(string message, Brush color)
        {
            page.Children.Clear();
            Add("Suchtaste", 40, white).FontWeight = FontWeights.Light;
            if (message != null) Add(message, 18, color);

            bool on = false, backup = false;
            var problems = switcher.Problems();
            try { backup = Switcher.HasBackup; on = switcher.IsOn; } catch (Exception e) { problems.Add(e.Message); }

            Add(on ? "Die Suchtaste ist auf Lotse umgestellt." : backup ? "Die Umstellung ist nur noch teilweise aktiv. Stelle neu um oder setze zurück." : "Die Suchtaste ist im Originalzustand.", 22, white);
            if (problems.Count == 0) Add("Prüfung bestanden: Die App darf alles ändern, was nötig ist. Bisher hat sie nur nachgesehen.", 16, good);
            else
            {
                Add("Umstellen geht noch nicht. Es wurde nichts verändert.", 16, bad);
                Add(string.Join("\n", problems.Distinct()), 14, bad);
                Add("Bei „Fehler 5“ fehlt die Entsperrung (Root Access aus WPinternals oder Interop Unlock).", 14, dim);
            }
            Add("Lotse muss installiert sein, sonst öffnet die Taste den Internet Explorer.", 14, dim);

            Button(backup ? "Neu umstellen" : "Auf Lotse umstellen", problems.Count == 0, () => { switcher.SwitchOn(switcher.Task); return "Umgestellt. Starte das Lumia neu und drücke dann die Suchtaste."; });
            Button("Zurücksetzen", backup, () => { switcher.SwitchOff(); return "Zurückgesetzt. Nach einem Neustart ist alles wie vorher."; });
            if (on)
            {
                Add("Startet die Taste Lotse nicht? Dann probiere die andere Startform und starte neu. Gerade aktiv: " + Switcher.Tasks[switcher.Task], 14, dim);
                Button("Andere Startform", problems.Count == 0, () => { switcher.SwitchOn(1 - switcher.Task); return "Startform gewechselt. Starte das Lumia neu."; });
            }
            Add("Für die Fehlersuche", 18, white);
            Add(switcher.Report() + "Apps vom selben Hersteller = " + Siblings(), 13, dim).IsTextSelectionEnabled = true;
        }

        TextBlock Add(string text, double size, Brush color)
        {
            var block = new TextBlock { Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
            page.Children.Add(block);
            return block;
        }

        void Button(string text, bool enabled, Func<string> action)
        {
            var button = new Button { Content = text, IsEnabled = enabled, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) };
            button.Click += (s, e) => { try { Show(action(), good); } catch (Exception x) { Show(x.Message, bad); } };
            page.Children.Add(button);
        }

        /// <summary>Only for the report: on a Lumia 1020 this did not name Lotse although it was installed.</summary>
        static string Siblings()
        {
            try { return string.Join(", ", Windows.Phone.Management.Deployment.InstallationManager.FindPackagesForCurrentPublisher().Select(p => p.Id.Name)); }
            catch (Exception e) { return e.Message; }
        }
    }
}
