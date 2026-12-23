using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Page = Lotse.Core.Page;

namespace Lotse
{
    class Entry
    {
        public string Url, Title;
        public Page Page;
        public string Scroll = "0";
    }

    /// <summary>One open page with its history. The page view only exists while the tab is in use.</summary>
    class Tab
    {
        readonly Browser browser;
        public WebView View { get; private set; }
        public readonly List<Entry> Entries = new List<Entry>();
        public int Index = -1;
        public bool Loading { get; private set; }
        public DateTime LastUse = DateTime.Now;
        string wantedScroll;
        int turn, attempt;
        bool awaiting; // a page of ours is on its way into the view

        public Tab(Browser browser) { this.browser = browser; }

        public Entry Current { get { return Index >= 0 && Index < Entries.Count ? Entries[Index] : null; } }
        public string Url { get { return Current == null ? "" : Current.Url; } }
        public string Title { get { return Current == null ? "Neuer Tab" : string.IsNullOrEmpty(Current.Title) ? Current.Url : Current.Title; } }

        public void Wake()
        {
            LastUse = DateTime.Now;
            if (View != null) return;
            View = new WebView { Visibility = Visibility.Collapsed };
            View.NavigationStarting += Starting;
            View.FrameNavigationStarting += (s, e) => { if (e.Uri != null && Mode(Url) != "o" && !browser.Transport.IsLocal(e.Uri) && e.Uri.Scheme != "about") e.Cancel = true; };
            View.DOMContentLoaded += (s, e) => { if (Current != null && Current.Page != null && !Current.Page.Delivered) return; Loading = false; browser.Changed(this); };
            View.NavigationCompleted += Completed;
            browser.Views.Children.Add(View);
            if (Current != null) Show(Current);
        }

        /// <summary>Gives the memory of the page back; the tab loads again when it is opened.</summary>
        public void Sleep()
        {
            if (View == null) return;
            browser.Views.Children.Remove(View);
            View.NavigateToString("");
            View = null;
        }

        public string Mode(string url)
        {
            string mode;
            return browser.Store.Modes.TryGetValue(Urls.Site(Urls.Host(url)), out mode) ? mode : DefaultMode(url);
        }

        public string DefaultMode(string url)
        {
            string mode = browser.Store.Get("mode", "m");
            return mode == "m" && LiteSites.WorksWithoutScripts(url) ? "f" : mode;
        }

        void Starting(WebView sender, WebViewNavigationStartingEventArgs e)
        {
            var uri = e.Uri;
            if (uri == null || browser.Transport.IsLocal(uri) || uri.Scheme == "about") return;
            if (uri.Scheme == "http" || uri.Scheme == "https")
            {
                if (Mode(uri.AbsoluteUri) == "o" && Current != null)
                {
                    if (Current.Url != uri.AbsoluteUri) Add(new Entry { Url = uri.AbsoluteUri, Title = uri.Host });
                    Loading = true;
                    browser.Changed(this);
                    return;
                }
                e.Cancel = true;
                Go(uri.AbsoluteUri);
                return;
            }
            e.Cancel = true;
            if (uri.Scheme == "lotse") browser.Command(this, uri.AbsoluteUri);
            else { var ignored = Windows.System.Launcher.LaunchUriAsync(uri); }
        }

        async void Completed(WebView sender, WebViewNavigationCompletedEventArgs e)
        {
            var shown = Current;
            // Also comes for pages that were stopped or replaced meanwhile.
            bool own = awaiting && View == sender && shown != null && shown.Page != null && (e.Uri == null || e.Uri.AbsolutePath == shown.Page.LocalPath);
            if (own && !shown.Page.Delivered)
            {
                browser.Device.Log("Seite nicht angekommen (" + e.WebErrorStatus + "): " + Urls.Host(shown.Url));
                if (await browser.Repair(attempt++) && Current == shown && View == sender) { browser.Transport.Navigate(View, shown.Page.LocalPath); return; }
            }
            else if (own)
            {
                awaiting = false;
                attempt = 0;
                browser.Device.Log(browser.Transport.Name + ", " + (e.IsSuccess ? "ok" : e.WebErrorStatus.ToString()) + ", " + Urls.Host(shown.Url) + ", " +
                    await Eval("document.readyState+' '+window.innerWidth+'x'+window.innerHeight+', Inhalt '+(document.body?document.body.scrollHeight+' hoch, '+document.body.innerText.length+' Zeichen':'fehlt')"));
                if (Current != shown) return;
            }
            Loading = false;
            if (Current != null && Mode(Current.Url) == "o" && Current.Page == null && e.IsSuccess) Current.Title = View == null ? Current.Title : View.DocumentTitle;
            browser.Changed(this);
            if (wantedScroll != null && wantedScroll != "0") { string y = wantedScroll; wantedScroll = null; await Eval("window.scrollTo(0," + y + ")"); }
        }

        public async Task<string> Eval(string code)
        {
            try { return View == null ? "" : await View.InvokeScriptAsync("eval", new[] { code }); }
            catch (Exception) { return ""; } // the page is not ready or has gone
        }

        void Add(Entry entry)
        {
            if (Index + 1 < Entries.Count) Entries.RemoveRange(Index + 1, Entries.Count - Index - 1);
            Entries.Add(entry);
            if (Entries.Count > 50) Entries.RemoveAt(0);
            Index = Entries.Count - 1;
        }

        async Task Remember() { if (Current != null && View != null) { string y = await Eval("String(Math.round(window.pageYOffset))"); int n; if (int.TryParse(y, out n)) Current.Scroll = y; } }

        /// <summary>Opens an address as a new step in the history.</summary>
        public async void Go(string url, byte[] body = null, string type = null)
        {
            if (url.StartsWith("lotse:")) { browser.Command(this, url); return; }
            await Remember();
            string referrer = Current != null && Urls.IsWeb(Current.Url) ? Current.Url : null;
            if (browser.Engine.Lite != null && browser.Engine.UseLite && body == null && Mode(url) != "o") url = browser.Engine.Lite.For(url) ?? url;
            await Load(new Entry { Url = url }, true, referrer, body, type, false);
        }

        public async void Reload() { if (Current != null) await Load(new Entry { Url = Current.Url }, false, null, null, null, true); }

        async Task Load(Entry entry, bool add, string referrer, byte[] body, string type, bool reload)
        {
            Wake();
            int mine = ++turn;
            string mode = Mode(entry.Url);
            if (mode == "o" && body == null)
            {
                if (add) Add(entry); else Entries[Index] = entry;
                Loading = true;
                browser.Changed(this);
                try { View.Navigate(new Uri(entry.Url)); } catch (Exception) { Loading = false; }
                return;
            }
            Loading = true;
            browser.Changed(this);
            LoadResult result = null;
            string error = null;
            try { result = await Background.Run(() => browser.Engine.Load(entry.Url, mode == "f" ? PageMode.Fast : PageMode.Modern, referrer, body, type, reload)); }
            catch (Exception e) { error = e.GetBaseException().Message; browser.Device.Log(entry.Url + ": " + error); }
            if (mine != turn) return; // the user went elsewhere meanwhile
            if (result != null && result.DownloadUrl != null)
            {
                Loading = false;
                browser.Changed(this);
                browser.Download(result.DownloadUrl, result.DownloadName, referrer);
                return;
            }
            entry.Page = result != null ? result.Page : browser.ErrorPage(entry.Url, error);
            entry.Url = entry.Page.Url;
            entry.Title = entry.Page.Title;
            if (add || Index < 0) Add(entry); else Entries[Index] = entry;
            if (error == null) browser.Store.Visited(entry.Url, entry.Title);
            // Old pages would keep too much in memory.
            for (int i = 0; i < Entries.Count; i++) if (Math.Abs(i - Index) > 6) Entries[i].Page = null;
            Show(entry);
            browser.CheckSearch(this, entry.Url);
        }

        async void Show(Entry entry)
        {
            Wake();
            if (entry.Page == null) { await Load(new Entry { Url = entry.Url, Scroll = entry.Scroll }, false, null, null, null, false); return; }
            browser.Engine.Keep(entry.Page);
            Loading = true;
            wantedScroll = entry.Scroll;
            browser.Changed(this);
            entry.Page.Delivered = false;
            awaiting = true;
            browser.Transport.Navigate(View, entry.Page.LocalPath);
        }

        public void Stop() { turn++; awaiting = false; if (View != null) View.Stop(); Loading = false; browser.Changed(this); }

        /// <summary>False when there is nothing to go back to.</summary>
        public async Task<bool> Back()
        {
            if (Loading) { Stop(); return true; }
            if (await Eval("window.__lo&&__lo.back?__lo.back():'no'") == "yes") return true;
            if (Index <= 0) return false;
            Index--;
            Show(Current);
            return true;
        }

        public async void Forward() { if (Index + 1 >= Entries.Count) return; await Remember(); Index++; Show(Current); }
        public bool CanGoForward { get { return Index + 1 < Entries.Count; } }

        public void AddressChanged(Page page, string url)
        {
            if (Current == null || Current.Page != page) return;
            Current.Url = url;
            browser.Changed(this);
        }

        public bool Shows(Page page) { return Current != null && Current.Page == page; }
    }
}
