using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Lotse
{
    /// <summary>The search field that the search key of the phone opens. It leads to Google or to an answer by Gemini.</summary>
    class SearchView
    {
        readonly Browser browser;
        readonly ChatView chat;
        string typed = "";
        int turn;
        // The last answer, so that it is still there when the Back key returns to it.
        string asked;
        Answer answer;

        public SearchView(Browser browser, ChatView chat) { this.browser = browser; this.chat = chat; }

        /// <summary>Opens with an empty field.</summary>
        public void Open() { typed = ""; browser.Push(Show); }

        void Show()
        {
            var s = browser.NewScreen("Google-Suche");
            var scope = new InputScope();
            scope.Names.Add(new InputScopeName(InputScopeNameValue.Search));
            var box = new TextBox { Text = typed, PlaceholderText = "Was suchst du?", RequestedTheme = ElementTheme.Dark, FontSize = 20, InputScope = scope, Margin = new Thickness(0, 0, 0, 10) };
            box.KeyDown += (o, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Search("google", box.Text); } };
            // The keyboard only comes once the field is on the screen.
            box.Loaded += (o, e) => { box.Select(box.Text.Length, 0); box.Focus(FocusState.Programmatic); };
            s.Children.Add(box);
            var ways = new StackPanel();
            ways.Children.Add(Ui.Row("Mit Google suchen", null, () => Search("google", box.Text)));
            ways.Children.Add(Ui.Row("KI-Antwort", "Gemini sucht bei Google und fasst zusammen", () => Ask(box.Text)));
            s.Children.Add(ways);
            var list = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
            s.Children.Add(list);
            s.Children.Add(Ui.Row("Mit " + SearchEngine.All[0].Name + " suchen", "Leichter, falls Google hakt", () => Search(SearchEngine.All[0].Id, box.Text)));
            box.TextChanged += (o, e) => { if (box.Text != typed) { typed = box.Text; Fill(list, box); } };
            Fill(list, box);
        }

        /// <summary>Suggestions for what is typed, or the last searches while nothing is.</summary>
        async void Fill(StackPanel list, TextBox box)
        {
            int mine = ++turn;
            string text = typed.Trim();
            List<string> words;
            if (text == "") words = browser.Store.Searches;
            else
            {
                await Task.Delay(200); // wait for a pause in typing
                if (mine != turn) return;
                words = await Background.Run(() => Suggest.For(browser.Engine.Http, text, () => mine != turn));
                if (mine != turn) return;
            }
            list.Children.Clear();
            foreach (var item in words)
            {
                string word = item;
                list.Children.Add(Ui.Row(word, null, () => Search("google", word), "\uE104", () => { box.Text = word + " "; box.Select(box.Text.Length, 0); box.Focus(FocusState.Programmatic); }));
            }
        }

        void Search(string engine, string text)
        {
            text = text.Trim();
            if (text == "") return;
            turn++;
            browser.Store.Searched(text);
            browser.Open(SearchEngine.For(engine).Prefix + Uri.EscapeDataString(text));
        }

        void Ask(string text)
        {
            text = text.Trim();
            if (text == "") return;
            turn++;
            if (ChatView.Key("gemini") == null) { chat.Open("gemini"); return; } // explains how to get one
            browser.Store.Searched(text);
            asked = null;
            browser.Push(() => ShowAnswer(text));
        }

        async void ShowAnswer(string question)
        {
            var s = browser.NewScreen(question);
            var output = Ui.Text("Gemini sucht …", 17);
            output.IsTextSelectionEnabled = true;
            s.Children.Add(output);
            if (asked != question)
            {
                string key = ChatView.Key("gemini"), known = browser.Store.Get("search-model", null), model = null;
                var shown = DateTime.MinValue;
                bool done = false;
                try
                {
                    var result = await Background.Run(() => Answer.Ask(browser.Engine.Http, key, question, known, m => model = m, sofar =>
                    {
                        if ((DateTime.UtcNow - shown).TotalMilliseconds < 250) return; // laying out text is slow on the phone
                        shown = DateTime.UtcNow;
                        browser.OnUi(() => { if (!done) output.Text = sofar; });
                    }));
                    done = true;
                    if (model != null) browser.Store.Set("search-model", model);
                    asked = question;
                    answer = result;
                }
                catch (Exception e)
                {
                    done = true;
                    output.Text = e.GetBaseException().Message;
                    s.Children.Add(Ui.Row("Stattdessen mit Google suchen", null, () => Search("google", question)));
                    return;
                }
            }
            output.Text = answer.Text;
            if (!answer.Searched) s.Children.Add(Ui.Text("Diese Antwort kommt ohne Websuche und kann veraltet sein.", 14, Ui.Dim));
            if (answer.SearchLinks != null)
            {
                var links = new WebView { Height = 64, Margin = new Thickness(0, 10, 0, 0) };
                links.NavigationStarting += (o, e) => { if (e.Uri == null || !Urls.IsWeb(e.Uri.AbsoluteUri)) return; e.Cancel = true; browser.Open(e.Uri.AbsoluteUri); };
                links.NavigateToString("<!DOCTYPE html><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><body style=\"margin:0;background:#fff\">" + answer.SearchLinks);
                s.Children.Add(links);
            }
            if (answer.Sources.Count > 0) s.Children.Add(Ui.Heading("Quellen"));
            foreach (var source in answer.Sources) { string url = source.Url; s.Children.Add(Ui.Row(source.Title, null, () => browser.Open(url))); }
            s.Children.Add(Ui.Row("Alle Treffer bei Google", null, () => Search("google", question)));
        }
    }
}
