using System;
using System.IO;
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
            "https://www.google.com/robots.txt",
            // Redirects to GitHub's download server, like every app update will.
            "https://github.com/Ambivalenton/lumia-apps/releases/latest/download/HalloLumia.xap"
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
            HttpWebRequest request = WebRequest.CreateHttp(url + "?" + DateTime.Now.Ticks); // avoids the phone's cache
            request.BeginGetResponse(result =>
            {
                string outcome;
                try
                {
                    using (var response = (HttpWebResponse)request.EndGetResponse(result))
                    using (Stream content = response.GetResponseStream())
                    {
                        var buffer = new byte[8192];
                        long size = 0;
                        int read;
                        while ((read = content.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            size += read;
                        }
                        outcome = string.Format("OK ({0}), {1} Bytes von {2}",
                            (int)response.StatusCode, size, response.ResponseUri.Host);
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
