using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace Lotse
{
    public sealed class App : Application
    {
        Browser browser;

        static void Main() { Application.Start(p => new App()); }

        public App()
        {
            Suspending += async (s, e) =>
            {
                var wait = e.SuspendingOperation.GetDeferral();
                try { if (browser != null) await browser.Suspend(); } catch (Exception) { }
                wait.Complete();
            };
            Resuming += async (s, e) => { if (browser != null) await browser.Resume(); };
            UnhandledException += (s, e) => { if (browser != null) { e.Handled = true; browser.Device.Log("Fehler: " + e.Message); browser.Status("Fehler: " + e.Message); } };
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs e) { await Show(e.Arguments); }

        protected override async void OnActivated(IActivatedEventArgs e)
        {
            var saved = e as FileSavePickerContinuationEventArgs;
            var link = e as ProtocolActivatedEventArgs;
            await Show(link == null ? null : link.Uri.OriginalString);
            if (saved != null && browser != null) Files.Saved(browser, saved);
        }

        /// <param name="command">What the start from outside asks for, or null.</param>
        async Task Show(string command)
        {
            if (browser == null)
            {
                try
                {
                    var data = ApplicationData.Current.LocalFolder;
                    var folder = await data.CreateFolderAsync("daten", CreationCollisionOption.OpenIfExists);
                    var downloads = await data.CreateFolderAsync("Downloads", CreationCollisionOption.OpenIfExists);
                    browser = new Browser(folder, downloads);
                    Window.Current.Content = browser;
                    Window.Current.Activate();
                    await StatusBar.GetForCurrentView().HideAsync();
                    var start = browser.Start();
                    // The search field must not wait for the rest of the start.
                    if (!string.IsNullOrEmpty(command)) browser.Command(command);
                    await start;
                }
                catch (Exception x)
                {
                    // Without this the app would just close and nobody would know why.
                    var text = Ui.Text("Lotse konnte nicht starten.\n\n" + x, 14);
                    text.IsTextSelectionEnabled = true;
                    Window.Current.Content = new ScrollViewer { Content = text, Background = Ui.Back };
                    browser = null;
                }
            }
            else if (!string.IsNullOrEmpty(command)) browser.Command(command);
            Window.Current.Activate();
        }
    }
}
