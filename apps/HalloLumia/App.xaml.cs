using System.Windows;
using System.Windows.Navigation;
using Microsoft.Phone.Controls;

namespace HalloLumia
{
    public partial class App : Application
    {
        private readonly PhoneApplicationFrame rootFrame;

        public App()
        {
            InitializeComponent();
            rootFrame = new PhoneApplicationFrame();
            rootFrame.Navigated += ShowFrame;
        }

        // The splash screen stays up until the first page is ready.
        private void ShowFrame(object sender, NavigationEventArgs e)
        {
            rootFrame.Navigated -= ShowFrame;
            RootVisual = rootFrame;
        }
    }
}
