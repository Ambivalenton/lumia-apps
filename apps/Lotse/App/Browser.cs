using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Phone.UI.Input;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Windows.UI.Popups;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Page = Lotse.Core.Page;
using Work = Lotse.Core.Background; // Background alone is the colour of the window here

namespace Lotse
{
    /// <summary>The window: address bar, page area, menu and the browser's own screens.</summary>
    class Browser : Grid
    {
        public const string Repository = "Ambivalenton/lumia-apps";

        public readonly Device Device;
        public readonly Engine Engine;
        public readonly Store Store;
        public ITransport Transport { get; private set; }
        public readonly Grid Views = new Grid();
        public readonly Downloads Downloads;
        readonly ChatView chat;
        readonly SearchView search;

        readonly LoopbackTransport loopback;
        readonly StreamTransport stream;
        readonly List<Tab> tabs = new List<Tab>();
        Tab active;
        readonly TextBox address = new TextBox { RequestedTheme = ElementTheme.Dark, FontSize = 16, InputScope = new InputScope(), VerticalAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), IsSpellCheckEnabled = false, IsTextPredictionEnabled = false };
        readonly ProgressBar progress = new ProgressBar { IsIndeterminate = false, Height = 4, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom, Foreground = Ui.Accent, Background = Ui.None };
        readonly TextBlock tabCount = Ui.Text("1", 16), status = Ui.Text("", 13, Ui.Fore, false);
        readonly Border statusBox;
        readonly Grid screen = new Grid { Background = Ui.Back, Visibility = Visibility.Collapsed };
        readonly Grid home = new Grid { Background = Ui.Back };
        readonly List<Action> screens = new List<Action>(); // for the Back key: how to show the previous screen
        readonly HashSet<string> probed = new HashSet<string>();
        // Takes the focus when a screen closes. Otherwise it would move to the address bar, whose keyboard covers the page.
        readonly ContentControl rest = new ContentControl { IsTabStop = true, Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        bool typing;
        int probes;
        Action offer;

        /// <summary>The search engine for the address bar, the search field and the search key.</summary>
        public SearchEngine Searcher { get { return SearchEngine.For(Store.Get("search", "ddg")); } }

        public Browser(StorageFolder folder, StorageFolder downloads)
        {
            Device = new Device(folder);
            Store = new Store(Device);
            var roots = new RootStore();
            roots.AddPem(Device.ReadText("roots.pem"));
            var bounds = Window.Current.Bounds;
            var version = Package.Current.Id.Version;
            Engine = new Engine(Device, roots)
            {
                Lite = new LiteSites(Device.ReadText("lite.txt")), UseLite = Store.On("lite", true), BlockAds = Store.On("ads", true),
                ViewportWidth = bounds.Width, ViewportHeight = bounds.Height - 80, AssetVersion = version.Major + "." + version.Minor + "." + version.Build
            };
            // Up to 1.0.63 the search key always led to Google, which showed no results on the Lumia.
            if (!Store.On("search-reset", false)) { Store.Set("search", SearchEngine.All[0].Id); Store.Set("search-reset", true); }
            foreach (var site in Store.Get("allowed", "").Split(' ')) if (site != "") Engine.Allowed.Add(site);
            Engine.Http.BlockThirdPartyCookies = Store.On("cookies3", true);
            Downloads = new Downloads(this, downloads);
            chat = new ChatView(this);
            search = new SearchView(this, chat);
            loopback = new LoopbackTransport(Engine);
            stream = new StreamTransport(Engine);
            Engine.Probed += way => { lock (probed) probed.Add(way); };
            Engine.NavigationRequested += (page, url, body, type) => OnUi(() => { var t = tabs.FirstOrDefault(x => x.Shows(page)); if (t != null) t.Go(url, body, type); });
            Engine.AddressChanged += (page, url, added) => OnUi(() => { foreach (var t in tabs) t.AddressChanged(page, url); });

            Background = Ui.Back;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            RowDefinitions.Add(new RowDefinition());

            var bar = new Grid { Background = Ui.Panel };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 2; i++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.Children.Add(Ui.Symbol("\uE10F", "Startseite", ShowHome));
            address.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.Url));
            address.PlaceholderText = "Suchen oder Adresse";
            address.GotFocus += (s, e) => { typing = true; if (active != null && home.Visibility == Visibility.Collapsed) address.Text = active.Url; address.SelectAll(); };
            address.LostFocus += (s, e) => { typing = false; Refresh(); };
            address.KeyDown += (s, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                string url = Urls.FromInput(address.Text, Searcher.Prefix);
                typing = false;
                active.Wake();
                Focus(active.View);
                if (url != null) Open(url);
            };
            Grid.SetColumn(address, 1);
            bar.Children.Add(address);
            tabCount.HorizontalAlignment = HorizontalAlignment.Center;
            tabCount.VerticalAlignment = VerticalAlignment.Center;
            var count = Ui.Tap(new Border { BorderBrush = Ui.Fore, BorderThickness = new Thickness(2), Width = 26, Height = 26, Child = tabCount }, () => Push(ShowTabs), null, 11);
            Grid.SetColumn(count, 2);
            bar.Children.Add(count);
            var menu = Ui.Symbol("\uE10C", "Menü", () => Push(ShowMenu));
            Grid.SetColumn(menu, 3);
            bar.Children.Add(menu);
            Grid.SetColumnSpan(progress, 4);
            bar.Children.Add(progress);
            Children.Add(bar);

            var middle = new Grid();
            Grid.SetRow(middle, 1);
            Children.Add(middle);
            middle.Children.Add(Views);
            middle.Children.Add(home);
            statusBox = new Border { Background = Ui.Panel, Padding = new Thickness(10, 4, 10, 6), Child = status, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
            statusBox.Tapped += (s, e) => { statusBox.Visibility = Visibility.Collapsed; var go = offer; offer = null; if (go != null) go(); };
            middle.Children.Add(statusBox);
            Grid.SetRowSpan(screen, 2);
            Children.Add(screen);
            Children.Add(rest);

            HardwareButtons.BackPressed += async (s, e) =>
            {
                if (screens.Count > 0) { e.Handled = true; Pop(); return; }
                if (home.Visibility == Visibility.Visible) { if (active == null || active.Current == null) return; e.Handled = true; home.Visibility = Visibility.Collapsed; Refresh(); return; }
                e.Handled = true;
                if (!await active.Back()) ShowHome();
            };
        }

        static void Focus(Control control) { control.Focus(FocusState.Programmatic); }
        static void Focus(WebView view) { view.Focus(FocusState.Programmatic); }

        public void OnUi(Action action) { var ignored = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action()); }

        // ---- start and end ----

        public async Task Start()
        {
            for (int i = 0; ; i++)
            {
                string saved = Store.Get("tab" + i, null);
                if (saved == null) break;
                var p = saved.Split('\t');
                var tab = new Tab(this);
                tab.Entries.Add(new Entry { Url = p[0], Title = p.Length > 1 ? p[1] : p[0] });
                tab.Index = 0;
                tabs.Add(tab);
            }
            if (tabs.Count == 0) tabs.Add(new Tab(this));
            active = tabs[0];
            ShowHome();
            var ignored = Work.Run(() =>
            {
                foreach (var name in new[] { "filter-easylist.txt", "filter-german.txt", "filter-privacy.txt", "filter-cookies.txt" })
                    try { Engine.Ads.Add(Device.ReadText(name)); } catch (Exception e) { Device.Log(name + ": " + e.Message); }
                Device.Log("Adblocker: " + Engine.Ads.RuleCount + " Regeln");
                return 0;
            });
            await ChooseTransport();
        }

        /// <summary>
        /// Chooses how pages reach the view. On a Lumia 1020 "stream" passed the test at the first start, but pages stayed
        /// blank and later tests got no answer, while "loopback" answered. So loopback comes first.
        /// </summary>
        public async Task ChooseTransport()
        {
            Transport = loopback;
            try { await loopback.Start(); } catch (Exception e) { Device.Log("Lokaler Server: " + e.Message); }
            foreach (var way in new ITransport[] { loopback, loopback, stream })
                if (await Probe(way)) { Transport = way; Device.Log("Verbindungsart: " + way.Name); return; }
            Device.Log("Keine Verbindungsart hat geantwortet.");
            Status("Selbsttest fehlgeschlagen. Bitte Menü > Diagnose öffnen und das Ergebnis schicken.");
        }

        /// <summary>A page did not reach the view: starts the server again or takes the other way. False: nothing left to try.</summary>
        public async Task<bool> Repair(int attempt)
        {
            if (attempt > 1) return false;
            if (attempt == 1) Transport = Transport == loopback ? (ITransport)stream : loopback;
            if (Transport == loopback) try { await loopback.Start(); } catch (Exception e) { Device.Log("Lokaler Server: " + e.Message); }
            Device.Log("Neuer Versuch über " + Transport.Name);
            return true;
        }

        public async Task<bool> Probe(ITransport way)
        {
            // A new name each time, because the view keeps answers.
            string name = way.Name + ++probes;
            var view = new WebView { Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            Views.Children.Add(view);
            try
            {
                way.Navigate(view, "/a/" + name + "/probe.html");
                // The phone is busy with the filter lists while the app starts.
                for (int i = 0; i < 80; i++)
                {
                    await Task.Delay(100);
                    lock (probed) if (probed.Contains(name)) return true;
                }
            }
            catch (Exception e) { Device.Log("Test " + way.Name + ": " + e.Message); }
            finally { Views.Children.Remove(view); }
            return false;
        }

        public async Task Resume() { try { await loopback.Start(); } catch (Exception e) { Device.Log("Lokaler Server: " + e.Message); } }

        public Task Suspend()
        {
            int n = 0;
            foreach (var t in tabs) if (t.Current != null && Urls.IsWeb(t.Url)) Store.Set("tab" + n++, t.Url + "\t" + t.Title);
            ApplicationData.Current.LocalSettings.Values.Remove("tab" + n);
            Store.SaveHistory();
            return Work.Run(() => { Engine.Save(); return 0; });
        }

        // ---- what the tabs tell ----

        public void Changed(Tab tab) { if (tab == active) Refresh(); }

        void Refresh()
        {
            foreach (var t in tabs) if (t.View != null) t.View.Visibility = t == active && home.Visibility == Visibility.Collapsed ? Visibility.Visible : Visibility.Collapsed;
            tabCount.Text = tabs.Count.ToString();
            bool busy = active != null && active.Loading && home.Visibility == Visibility.Collapsed;
            progress.IsIndeterminate = busy;
            progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (!typing) address.Text = home.Visibility == Visibility.Visible || active == null || active.Current == null ? "" : active.Loading ? active.Url : active.Title;
            else if (status.Text.StartsWith("Übersetze")) statusBox.Visibility = Visibility.Collapsed;
        }

        /// <summary>A note at the lower edge that does something when tapped and stays until then.</summary>
        void Offer(string text, Action action)
        {
            offer = action;
            status.Text = text;
            statusBox.Visibility = Visibility.Visible;
        }

        /// <summary>Google sometimes shows a check instead of results. Then another engine is one tap away.</summary>
        public async void CheckSearch(Tab tab, string url)
        {
            var engine = SearchEngine.Of(url);
            string query = SearchEngine.Query(url);
            if (engine == null || engine.Id != "google" || query == null) return;
            if (!SearchEngine.Refused(url))
            {
                await Task.Delay(12000);
                if (tab != active || tab.Current == null || tab.Url != url || await tab.Eval("document.querySelector('#search,#rso,#main a[href*=\"http\"]')?'1':'0'") != "0") return;
            }
            if (tab == active) Offer("Google zeigt gerade keine Treffer. Hier tippen, um dasselbe mit " + SearchEngine.All[0].Name + " zu suchen.", () => Open(SearchEngine.All[0].Prefix + query));
        }

        /// <summary>Starts from outside, for example from the search key.</summary>
        public void Command(string text)
        {
            Device.Log("Start von außen: " + text);
            string query = SearchEngine.FromOutside(text);
            if (query == null) return;
            if (query != "") { Open(Searcher.Prefix + query); return; }
            CloseScreens();
            search.Open();
        }

        public async void Status(string text)
        {
            offer = null;
            status.Text = text;
            statusBox.Visibility = Visibility.Visible;
            await Task.Delay(6000);
            if (status.Text == text) statusBox.Visibility = Visibility.Collapsed;
        }

        public void Open(string url)
        {
            CloseScreens();
            home.Visibility = Visibility.Collapsed;
            if (offer != null) { offer = null; statusBox.Visibility = Visibility.Collapsed; }
            active.Go(url);
            Refresh();
        }

        void Activate(Tab tab)
        {
            active = tab;
            tab.Wake();
            foreach (var old in tabs.Where(t => t.View != null && t != tab).OrderByDescending(t => t.LastUse).Skip(2).ToList()) old.Sleep();
            home.Visibility = tab.Current == null ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        }

        void NewTab() { var t = new Tab(this); tabs.Add(t); CloseScreens(); Activate(t); ShowHome(); }

        void CloseTab(Tab tab)
        {
            tab.Sleep();
            int at = tabs.IndexOf(tab);
            tabs.Remove(tab);
            if (tabs.Count == 0) tabs.Add(new Tab(this));
            if (tab == active) Activate(tabs[Math.Max(0, at - 1)]);
            Refresh();
        }

        public Page ErrorPage(string url, string message)
        {
            string e = Html.Escape(url);
            return Engine.Own(url, "Seite nicht geladen", "<!DOCTYPE html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><body style=\"margin:0;padding:24px;background:#121820;color:#fff;font:18px 'Segoe UI WP','Segoe UI',sans-serif\">" +
                "<h1 style=\"font-weight:300\">Das hat nicht geklappt</h1><p>" + Html.Escape(message) + "</p><p style=\"color:#96a5b6;word-wrap:break-word\">" + e + "</p>" +
                "<p><a style=\"color:#4cc2e0\" href=\"lotse:reload\">Noch einmal versuchen</a></p><p><a style=\"color:#4cc2e0\" href=\"lotse:mode?o\">Mit der alten Engine des Handys öffnen</a></p>");
        }

        /// <summary>Links of our own pages.</summary>
        public void Command(Tab tab, string url)
        {
            if (url.StartsWith("lotse:reload")) tab.Reload();
            else if (url.StartsWith("lotse:mode?")) SetMode(url.Substring(11, 1));
        }

        void SetMode(string mode)
        {
            if (active.Current == null) return;
            Store.SetMode(Urls.Site(Urls.Host(active.Url)), mode == active.DefaultMode(active.Url) ? null : mode);
            CloseScreens();
            active.Reload();
        }

        public void Download(string url, string name, string referrer)
        {
            Downloads.Start(url, name, referrer);
            Status("Lade " + name + " … Menü > Downloads");
        }

        // ---- start page ----

        void ShowHome()
        {
            CloseScreens();
            home.Children.Clear();
            var stack = new StackPanel { Margin = new Thickness(16, 12, 16, 40) };
            stack.Children.Add(Ui.Heading("Lotse"));
            stack.Children.Add(Ui.Row("Suche", "Mit Vorschlägen und KI-Antwort", search.Open));
            Tiles(stack, "KI-Chat", new[] { "Gemini|chat:gemini|#4285F4", "Auftrag an Claude|chat:order|#8C4A32", "Lumia-Apps|https://github.com/" + Repository + "/releases|#444C56" });
            Tiles(stack, "Schnell und leicht", new[] { "DuckDuckGo|https://html.duckduckgo.com/html/|#DE5833", "Google|https://www.google.de/|#4285F4", "Wikipedia|https://de.wikipedia.org/|#54595D", "Tagesschau|https://www.tagesschau.de/|#003366", "heise|https://www.heise.de/|#0A5EA8", "Reddit|https://old.reddit.com/r/windowsphone/|#FF4500", "Wetter|https://wttr.in/?0&lang=de|#2D7DD2" });
            if (Store.Bookmarks.Count > 0) Tiles(stack, "Lesezeichen", Store.Bookmarks.Take(12).Select(b => b.Title.Replace('|', ' ') + "|" + b.Url.Replace("|", "%7C") + "|#29506D"));
            home.Children.Add(new ScrollViewer { Content = stack });
            home.Visibility = Visibility.Visible;
            Refresh();
        }

        void Tiles(StackPanel to, string title, IEnumerable<string> items)
        {
            to.Children.Add(Ui.Text(title, 15, Ui.Dim));
            var grid = new Grid { Margin = new Thickness(-3, 6, -3, 14) };
            for (int i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            int n = 0;
            foreach (var item in items)
            {
                var p = item.Split('|');
                if (n % 3 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(78) });
                byte r = System.Convert.ToByte(p[2].Substring(1, 2), 16), g = System.Convert.ToByte(p[2].Substring(3, 2), 16), b = System.Convert.ToByte(p[2].Substring(5, 2), 16);
                var label = Ui.Text(p[0], 15);
                label.MaxLines = 2;
                label.VerticalAlignment = VerticalAlignment.Bottom;
                string url = p[1];
                var tile = Ui.Tap(label, () => { if (url == "chat:order") Push(chat.Order); else if (url == "chat:gemini") chat.Open(); else Open(url); }, new SolidColorBrush(Windows.UI.Color.FromArgb(255, r, g, b)), 8);
                tile.Margin = new Thickness(3);
                Grid.SetColumn(tile, n % 3);
                Grid.SetRow(tile, n / 3);
                grid.Children.Add(tile);
                n++;
            }
            to.Children.Add(grid);
        }

        // ---- screens ----

        public void Push(Action show) { screens.Add(show); show(); }
        public void Pop() { Focus(rest); screens.RemoveAt(screens.Count - 1); if (screens.Count == 0) screen.Visibility = Visibility.Collapsed; else screens[screens.Count - 1](); Refresh(); }
        void CloseScreens() { if (screens.Count > 0) Focus(rest); screens.Clear(); screen.Children.Clear(); screen.Visibility = Visibility.Collapsed; }

        public StackPanel NewScreen(string title)
        {
            screen.Children.Clear();
            var stack = new StackPanel { Margin = new Thickness(16, 12, 16, 40) };
            stack.Children.Add(Ui.Heading(title));
            screen.Children.Add(new ScrollViewer { Content = stack });
            screen.Visibility = Visibility.Visible;
            return stack;
        }

        void ShowTabs()
        {
            var s = NewScreen("Tabs");
            s.Children.Add(Ui.Row("+  Neuer Tab", null, NewTab));
            foreach (var tab in tabs)
            {
                var t = tab;
                s.Children.Add(Ui.Row((t == active ? "\u25CF  " : "") + t.Title, t.Url, () => { CloseScreens(); Activate(t); }, "\uE10A", () => { CloseTab(t); ShowTabs(); }));
            }
        }

        void ShowMenu()
        {
            var s = NewScreen("Menü");
            bool page = active.Current != null && Urls.IsWeb(active.Url);
            string site = page ? Urls.Site(Urls.Host(active.Url)) : "";
            if (page)
            {
                string mode = active.Mode(active.Url);
                s.Children.Add(Ui.Choice("Darstellung von " + site, new[] { "Modern: Skripte werden übersetzt", "Schnell: ohne Skripte der Seite", "Original: alte Engine des Handys" }, mode == "f" ? 1 : mode == "o" ? 2 : 0, i => SetMode(i == 1 ? "f" : i == 2 ? "o" : "m")));
                s.Children.Add(Ui.Row("Neu laden", null, () => { CloseScreens(); active.Reload(); }));
                if (active.CanGoForward) s.Children.Add(Ui.Row("Vorwärts", null, () => { CloseScreens(); active.Forward(); }));
                var engine = SearchEngine.Of(active.Url);
                if (engine != null) s.Children.Add(Ui.Row("Mit anderer Suchmaschine suchen", null, () => Push(() => ShowEngines(engine, SearchEngine.Query(active.Url)))));
                s.Children.Add(Ui.Row("Leseansicht", "Nur der Artikel, ohne Drumherum", Read));
                s.Children.Add(Ui.Row("Auf der Seite suchen", null, () => Push(ShowFind)));
                bool marked = Store.Bookmarks.Any(b => b.Url == active.Url);
                s.Children.Add(Ui.Row(marked ? "Lesezeichen entfernen" : "Lesezeichen setzen", null, () =>
                {
                    if (marked) Store.Bookmarks.RemoveAll(b => b.Url == active.Url); else Store.Bookmarks.Add(new Bookmark { Title = active.Title, Url = active.Url });
                    Store.SaveBookmarks();
                    Pop();
                }));
                bool allowed = Engine.IsAllowed(active.Url);
                int blocked = active.Current.Page == null ? 0 : active.Current.Page.Blocked;
                s.Children.Add(Ui.Row(allowed ? "Werbung hier wieder blockieren" : "Werbung auf " + site + " erlauben", allowed ? null : blocked + " Anfragen auf dieser Seite blockiert", () =>
                {
                    lock (Engine.Allowed) { if (allowed) Engine.Allowed.Remove(site); else Engine.Allowed.Add(site); Store.Set("allowed", string.Join(" ", Engine.Allowed)); }
                    CloseScreens();
                    active.Reload();
                }));
                s.Children.Add(Ui.Text("", 8));
            }
            s.Children.Add(Ui.Row("Lesezeichen", null, () => Push(() => ShowList("Lesezeichen", Store.Bookmarks, true))));
            s.Children.Add(Ui.Row("Verlauf", null, () => Push(() => ShowList("Verlauf", Store.History, false))));
            s.Children.Add(Ui.Row("Downloads", null, () => Push(Downloads.Show)));
            s.Children.Add(Ui.Row("Dateien", "Downloads, Bilder, Musik und Videos", () => Push(() => new Files(this).ShowRoots())));
            s.Children.Add(Ui.Row("Einstellungen", null, () => Push(ShowSettings)));
            s.Children.Add(Ui.Row("Nach Update suchen", "Version " + Version, () => Update()));
            s.Children.Add(Ui.Row("Diagnose", "Testet, was auf diesem Handy funktioniert", () => Push(ShowDiagnosis)));
        }

        void ShowEngines(SearchEngine current, string query)
        {
            var s = NewScreen("Suchen mit");
            foreach (var engine in SearchEngine.All.Where(e => e != current && query != null))
            {
                string url = engine.Prefix + query;
                s.Children.Add(Ui.Row(engine.Name, null, () => Open(url)));
            }
        }

        void ShowList(string title, List<Bookmark> list, bool canDelete)
        {
            var s = NewScreen(title);
            if (list.Count == 0) s.Children.Add(Ui.Text("Noch leer.", 18, Ui.Dim));
            foreach (var item in list.Take(150))
            {
                var b = item;
                if (canDelete) s.Children.Add(Ui.Row(b.Title, b.Url, () => Open(b.Url), "\uE107", () => { list.Remove(b); Store.SaveBookmarks(); ShowList(title, list, true); }));
                else s.Children.Add(Ui.Row(b.Title, b.Url, () => Open(b.Url)));
            }
        }

        async void Read()
        {
            CloseScreens();
            string source = await Work.Run(() => Device.ReadText("reader.js"));
            await active.Eval(source);
            if (await active.Eval("window.__loReader?__loReader():'no'") != "yes") Status("Auf dieser Seite ist kein längerer Text zu finden.");
        }

        void ShowFind()
        {
            var s = NewScreen("Auf der Seite suchen");
            var box = new TextBox { RequestedTheme = ElementTheme.Dark };
            s.Children.Add(box);
            Action find = async () =>
            {
                string text = box.Text;
                CloseScreens();
                var quoted = new StringBuilder("\"");
                foreach (char c in text) quoted.Append("\\u").Append(((int)c).ToString("x4"));
                string found = await active.Eval("(function(t){var r=window.__loFind;if(!r||r.t!==t){r=document.body.createTextRange();r.t=t}else r.collapse(false);" +
                    "if(!r.findText(t)){window.__loFind=null;return 'no'}r.select();r.scrollIntoView();window.__loFind=r;return 'yes'})(" + quoted + "\")");
                if (found != "yes") Status("Nicht (mehr) gefunden: " + text);
            };
            box.KeyDown += (o, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; find(); } };
            s.Children.Add(Ui.Tap(Ui.Text("Suchen"), find, Ui.Accent));
        }

        void ShowSettings()
        {
            var s = NewScreen("Einstellungen");
            var engines = SearchEngine.All;
            s.Children.Add(Ui.Choice("Suchmaschine", engines.Select(e => e.Id == "ddg" ? e.Name + " (leichte Ausgabe)" : e.Name).ToArray(), Array.IndexOf(engines, Searcher), i => Store.Set("search", engines[i].Id)));
            var modes = new[] { "m", "f", "o" };
            s.Children.Add(Ui.Choice("Seiten normalerweise öffnen", new[] { "Modern", "Schnell (ohne Skripte)", "Original (alte Engine)" }, Math.Max(0, Array.IndexOf(modes, Store.Get("mode", "m"))), i => Store.Set("mode", modes[i])));
            s.Children.Add(Ui.Switch("Lite-Versionen bevorzugen", Engine.Lite.Count + " bekannte Seiten, zum Beispiel Wikipedia und Reddit", Engine.UseLite, on => { Engine.UseLite = on; Store.Set("lite", on); }));
            s.Children.Add(Ui.Switch("Werbung und Tracker blockieren", Engine.Ads.RuleCount + " Regeln geladen", Engine.BlockAds, on => { Engine.BlockAds = on; Store.Set("ads", on); }));
            s.Children.Add(Ui.Switch("Cookies von Drittanbietern blockieren", null, Engine.Http.BlockThirdPartyCookies, on => { Engine.Http.BlockThirdPartyCookies = on; Store.Set("cookies3", on); }));
            s.Children.Add(Ui.Row("Verlauf löschen", null, () => { Store.ClearHistory(); Status("Verlauf gelöscht."); }));
            s.Children.Add(Ui.Row("Cookies löschen", "Meldet dich überall ab", () => { var i = Work.Run(() => { Engine.Http.Cookies.Clear(); return 0; }); Status("Cookies gelöscht."); }));
            s.Children.Add(Ui.Row("Zwischenspeicher leeren", "Seiten und übersetzte Skripte", () => { var i = Work.Run(() => { Engine.Http.Cache.Clear(); Engine.Scripts.Clear(); return 0; }); Status("Zwischenspeicher geleert."); }));
            s.Children.Add(Ui.Heading("Sicherheit"));
            s.Children.Add(Ui.Text("Verbindungen nutzen TLS 1.2 und prüfen Zertifikate. Die Engine des Handys bekommt aber seit Jahren keine Sicherheitsupdates mehr. Bitte kein Online-Banking.", 15, Ui.Dim));
            s.Children.Add(Ui.Heading("Bestandteile"));
            s.Children.Add(Ui.Text("BouncyCastle (MIT), core-js (MIT), Readability (Apache 2.0), custom-elements (BSD), WebP-Decoder nach golang.org/x/image (BSD), IntersectionObserver-Polyfill (Apache 2.0/W3C), ResizeObserver-Polyfill (MIT), Streams-Polyfill (MIT), tslib (0BSD). Filterlisten: EasyList, EasyPrivacy, EasyList Germany, Fanboy (CC BY-SA 3.0 / GPLv3). Zertifikate: Mozilla (MPL 2.0).", 13, Ui.Dim));
        }

        string Version { get { var v = Package.Current.Id.Version; return v.Major + "." + v.Minor + "." + v.Build; } }

        async void Update()
        {
            CloseScreens();
            Status("Suche nach einer neuen Version …");
            try
            {
                string json = await Work.Run(() =>
                {
                    var r = Engine.Http.Send(new HttpRequest { Url = "https://api.github.com/repos/" + Repository + "/releases/latest", Accept = "application/vnd.github+json", UseCache = false, UserAgent = "Lotse", Credentials = false });
                    if (!r.Ok) throw new IOException("GitHub antwortet mit " + r.Status + ".");
                    return r.Text();
                });
                var tag = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"build-(\\d+)\"");
                var file = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+/Lotse\\.appx)\"");
                if (!tag.Success || !file.Success) { Status("Im neuesten Release liegt keine Lotse.appx."); return; }
                if (int.Parse(tag.Groups[1].Value) <= Package.Current.Id.Version.Build) { Status("Du hast schon die neueste Version."); return; }
                var ask = new MessageDialog("Build " + tag.Groups[1].Value + " ist da. Jetzt herunterladen?", "Update");
                ask.Commands.Add(new UICommand("Laden", c => { Push(Downloads.Show); Downloads.Start(file.Groups[1].Value, "Lotse-" + tag.Groups[1].Value + ".appx", null); }));
                ask.Commands.Add(new UICommand("Später"));
                await ask.ShowAsync();
            }
            catch (Exception e) { Status("Update-Suche fehlgeschlagen: " + e.GetBaseException().Message); }
        }

        // ---- diagnosis ----

        async void ShowDiagnosis()
        {
            var s = NewScreen("Diagnose");
            var text = Ui.Text("Teste …", 14);
            text.IsTextSelectionEnabled = true;
            s.Children.Add(text);
            var report = new StringBuilder("Lotse " + Version + "\nBildschirm " + Math.Round(Engine.ViewportWidth) + "x" + Math.Round(Engine.ViewportHeight) + ", Speicher " + Windows.System.MemoryManager.AppMemoryUsage / 1048576 + " von " + Windows.System.MemoryManager.AppMemoryUsageLimit / 1048576 + " MB\n");
            Action<string> add = line => { report.Append(line).Append('\n'); text.Text = report.ToString(); };
            add("Verbindungsart: " + (Transport == null ? "keine" : Transport.Name));
            foreach (var way in new ITransport[] { loopback, stream }) add("  " + way.Name + ": " + (await Probe(way) ? "ok" : "keine Antwort"));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string compiled = await Work.Run(() => Engine.Translate("const f = async ({a, ...b}) => `${a?.c ?? b.d}`;", false));
            add("Übersetzer: " + (compiled.Contains("=>") ? "nicht übersetzt" : "ok") + " in " + watch.ElapsedMilliseconds + " ms");
            add("  bisher " + Engine.Translated + " Skripte in " + Engine.TranslationTime + " ms, " + Engine.NotTranslated + " Fehler");
            foreach (var url in new[] { "https://api.github.com/", "https://de.wikipedia.org/", "https://claude.ai/", "https://letsencrypt.org/" })
            {
                watch.Restart();
                add(url + ": " + await Work.Run(() =>
                {
                    try { return Engine.Http.Send(new HttpRequest { Url = url, UseCache = false }).Status.ToString(); }
                    catch (Exception e) { return e.GetBaseException().Message; }
                }) + " in " + watch.ElapsedMilliseconds + " ms");
            }
            add("Adblocker: " + Engine.Ads.RuleCount + " Regeln");
            s.Children.Add(Ui.Row("Verbindungsart neu bestimmen", null, async () => { await ChooseTransport(); ShowDiagnosis(); }));
            s.Children.Add(Ui.Row("Als Datei speichern", "Landet in den Downloads von Lotse", async () => { await Downloads.SaveText("Lotse-Diagnose.txt", report + "\n" + Device.LogText()); Status("Gespeichert in Downloads."); }));
            s.Children.Add(Ui.Heading("Protokoll"));
            string log = Device.LogText();
            var lines = Ui.Text(log.Length > 6000 ? log.Substring(log.Length - 6000) : log, 12, Ui.Dim);
            lines.IsTextSelectionEnabled = true;
            s.Children.Add(lines);
        }
    }
}
