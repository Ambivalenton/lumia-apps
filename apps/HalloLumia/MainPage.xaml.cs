using System;
using System.Net;
using System.Windows;
using Microsoft.Phone.Controls;
using Microsoft.Phone.Info;

namespace HalloLumia
{
    public partial class MainPage : PhoneApplicationPage
    {
        // Which of these the phone's own TLS stack still reaches decides
        // how the later apps have to talk to the network.
        private static readonly string[] TestUrls =
        {
            "http://example.com/",
            "https://example.com/",
            "https://github.com/robots.txt",
            "https://www.google.com/robots.txt"
        };

        public MainPage()
        {
            InitializeComponent();
            DeviceText.Text = string.Format(
                "{0} {1}\nWindows Phone {2}",
                DeviceStatus.DeviceManufacturer,
                DeviceStatus.DeviceName,
                Environment.OSVersion.Version);
        }

        private void TestConnections(object sender, RoutedEventArgs e)
        {
            ResultText.Text = string.Empty;
            foreach (string url in TestUrls)
            {
                TestConnection(url);
            }
        }

        private void TestConnection(string url)
        {
            HttpWebRequest request = WebRequest.CreateHttp(url);
            request.BeginGetResponse(result =>
            {
                string outcome;
                try
                {
                    using (var response = (HttpWebResponse)request.EndGetResponse(result))
                    {
                        outcome = "OK (" + (int)response.StatusCode + ")";
                    }
                }
                catch (WebException ex)
                {
                    outcome = "Fehler: " + ex.Status + " " + ex.Message;
                }
                Dispatcher.BeginInvoke(() => ResultText.Text += url + "\n" + outcome + "\n\n");
            }, null);
        }
    }
}
