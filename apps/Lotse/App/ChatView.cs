using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.Security.Credentials;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Input;

namespace Lotse
{
    /// <summary>The built-in chat with Gemini, and orders to Claude Code.</summary>
    class ChatView
    {
        readonly Browser browser;
        readonly ChatService service = new ChatService();
        readonly List<ChatMessage> talk = new List<ChatMessage>(); // kept while the app runs
        bool busy, stop;

        public ChatView(Browser browser)
        {
            this.browser = browser;
            // Up to 1.0.46 Lotse offered these too. Their keys can no longer be seen or deleted by the user.
            if (browser.Store.On("old-keys-removed", false)) return;
            foreach (var id in new[] { "claude", "openai", "mistral" }) SetKey(id, null);
            browser.Store.Set("old-keys-removed", true);
        }

        // ---- keys, kept in the safe of the phone ----

        public static string Key(string id)
        {
            try { var c = new PasswordVault().Retrieve("Lotse", id); c.RetrievePassword(); return c.Password; }
            catch (Exception) { return null; } // the vault reports "not found" as an error
        }

        static void SetKey(string id, string value)
        {
            var vault = new PasswordVault();
            try { vault.Remove(vault.Retrieve("Lotse", id)); } catch (Exception) { }
            if (!string.IsNullOrWhiteSpace(value)) vault.Add(new PasswordCredential("Lotse", id, value.Trim()));
        }

        string Model { get { return browser.Store.Get("model-gemini", ChatService.DefaultModel); } }

        public void Open() { browser.Push(Show); }

        void Show()
        {
            if (Key("gemini") == null) { Setup(); return; }
            var s = browser.NewScreen(ChatService.Name);
            s.Children.Add(Ui.Row(Model, "Modell, Schlüssel und neues Gespräch", () => browser.Push(Settings)));
            var list = new StackPanel();
            s.Children.Add(list);
            foreach (var m in talk) list.Children.Add(Bubble(m.Text, m.FromUser));
            var box = Box("Nachricht", true);
            s.Children.Add(box);
            var label = Ui.Text(busy ? "Abbrechen" : "Senden");
            s.Children.Add(Ui.Tap(label, async () =>
            {
                if (busy) { stop = true; return; }
                string text = box.Text.Trim();
                if (text == "") return;
                box.Text = "";
                await Send(text, list, label, box);
            }, Ui.Accent));
        }

        async Task Send(string text, StackPanel list, TextBlock label, TextBox box)
        {
            string model = Model, key = Key("gemini");
            var question = new ChatMessage { FromUser = true, Text = text };
            talk.Add(question);
            list.Children.Add(Bubble(text, true));
            var bubble = Bubble("…", false);
            list.Children.Add(bubble);
            var output = (TextBlock)bubble.Child;
            busy = true;
            stop = false;
            label.Text = "Abbrechen";
            var sofar = new StringBuilder();
            DateTime shown = DateTime.MinValue;
            var messages = talk.ToList();
            try
            {
                string answer = await Background.Run(() => service.Ask(browser.Engine.Http, key, model, messages, part =>
                {
                    sofar.Append(part);
                    if ((DateTime.UtcNow - shown).TotalMilliseconds < 250) return; // laying out text is slow on the phone
                    shown = DateTime.UtcNow;
                    string now = sofar.ToString();
                    browser.OnUi(() => { if (busy) output.Text = now; });
                }, () => stop));
                busy = false;
                output.Text = answer;
                talk.Add(new ChatMessage { Text = answer });
            }
            catch (Exception e)
            {
                busy = false;
                output.Text = stop ? sofar + " [abgebrochen]" : e.GetBaseException().Message;
                // The question can be sent again as it was.
                talk.Remove(question);
                box.Text = text;
            }
            label.Text = "Senden";
        }

        static Border Bubble(string text, bool user)
        {
            var t = Ui.Text(text, 17);
            t.IsTextSelectionEnabled = true;
            return new Border { Child = t, Background = user ? Ui.Accent : Ui.Panel, Padding = new Thickness(12), Margin = new Thickness(user ? 40 : 0, 0, user ? 0 : 24, 8) };
        }

        static TextBox Box(string hint, bool lines)
        {
            var b = new TextBox { PlaceholderText = hint, RequestedTheme = ElementTheme.Dark, AcceptsReturn = lines, TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap, IsSpellCheckEnabled = lines, Margin = new Thickness(0, 8, 0, 8) };
            if (lines) { b.MinHeight = 72; b.MaxHeight = 220; }
            return b;
        }

        void Setup()
        {
            var s = browser.NewScreen(ChatService.Name);
            s.Children.Add(Ui.Text("Der Chat nutzt die Programmierschnittstelle von " + ChatService.Name + ". Dafür brauchst du einen API-Schlüssel von " + ChatService.KeyPage + ". Den legst du am besten auf einem anderen Gerät an. " + "Er ist kostenlos: Melde dich dort mit deinem Google-Konto an und leg einen Schlüssel an, ohne eine Abrechnung einzurichten. Dann gilt das kostenlose Kontingent mit einer Obergrenze pro Tag. Google darf Fragen und Antworten daraus zum Verbessern seiner Produkte nutzen, schreib also nichts Vertrauliches.", 16));
            var box = Box("API-Schlüssel", false);
            s.Children.Add(box);
            s.Children.Add(Ui.Tap(Ui.Text("Speichern"), () => { if (box.Text.Trim() == "") return; SetKey("gemini", box.Text); Show(); }, Ui.Accent));
            s.Children.Add(Ui.Text("Der Schlüssel bleibt im Tresor dieses Handys und geht nur an " + ChatService.Name + ".", 14, Ui.Dim));
        }

        async void Settings()
        {
            var s = browser.NewScreen(ChatService.Name);
            s.Children.Add(Ui.Row("Neues Gespräch", null, () => { if (!busy) talk.Clear(); browser.Pop(); }));
            s.Children.Add(Ui.Row("Schlüssel löschen", null, () => { SetKey("gemini", null); browser.Pop(); }));
            s.Children.Add(Ui.Heading("Modell"));
            var wait = Ui.Text("Lade die Liste …", 15, Ui.Dim);
            s.Children.Add(wait);
            string key = Key("gemini");
            try
            {
                var models = await Background.Run(() => service.Models(browser.Engine.Http, key));
                wait.Text = "Oben stehen die Modelle mit \u201E" + ChatService.Prefer + "\u201C im Namen. Sie gehören meist zum kostenlosen Kontingent.";
                foreach (var id in models)
                {
                    string m = id;
                    s.Children.Add(Ui.Row((m == Model ? "\u25CF  " : "") + m, null, () => { browser.Store.Set("model-gemini", m); browser.Pop(); }));
                }
            }
            catch (Exception e) { wait.Text = e.GetBaseException().Message; }
        }

        // ---- orders ----

        /// <summary>Sends an order to a scheduled task of Claude Code, for example to change one of these apps.</summary>
        public void Order()
        {
            string address = browser.Store.Get("order-url", null), token = Key("order");
            var s = browser.NewScreen("Auftrag an Claude");
            if (address == null || token == null)
            {
                s.Children.Add(Ui.Text("So kannst du unterwegs Änderungen an deinen Apps bestellen:\n\n1. Leg am PC oder Smartphone unter claude.ai/code eine geplante Aufgabe für das Repo " + Browser.Repository + " an. Schreib in ihren Auftrag, dass sie die Anweisung im routine-fire-payload ausführen soll.\n2. Füge ihr einen API-Auslöser hinzu und erzeuge ein Token.\n3. Trag beides hier ein.", 16));
                var url = Box("Fire-URL", false);
                var secret = Box("Token", false);
                s.Children.Add(url);
                s.Children.Add(secret);
                s.Children.Add(Ui.Tap(Ui.Text("Speichern"), () =>
                {
                    if (!url.Text.Trim().StartsWith("https://api.anthropic.com/") || secret.Text.Trim() == "") { browser.Status("Die Adresse muss mit https://api.anthropic.com/ beginnen."); return; }
                    browser.Store.Set("order-url", url.Text.Trim());
                    SetKey("order", secret.Text);
                    Order();
                }, Ui.Accent));
                return;
            }
            var box = Box("Was soll geändert werden?", true);
            s.Children.Add(box);
            var result = Ui.Text("", 16);
            bool sending = false;
            s.Children.Add(Ui.Tap(Ui.Text("Abschicken"), async () =>
            {
                string text = box.Text.Trim();
                if (text == "" || sending) return;
                sending = true;
                result.Text = "Schicke …";
                try
                {
                    string session = await Background.Run(() => ChatService.Fire(browser.Engine.Http, address, token, text));
                    box.Text = "";
                    result.Text = "Claude arbeitet daran. Verfolgen kannst du es am Smartphone unter\n" + session + "\n\nNach dem Zusammenführen auf GitHub findest du die neue Version über Menü > Nach Update suchen.";
                }
                catch (Exception e) { result.Text = e.GetBaseException().Message; }
                sending = false;
            }, Ui.Accent));
            s.Children.Add(result);
            s.Children.Add(Ui.Row("Zugang ändern", null, () => { SetKey("order", null); Order(); }));
        }
    }
}
