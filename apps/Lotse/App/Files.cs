using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Lotse.Core;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace Lotse
{
    /// <summary>Loads files in the background and lists them.</summary>
    class Downloads
    {
        class Item { public string Name, Url, State; public bool Running, Stop; public long Done, Total; }

        readonly Browser browser;
        public readonly StorageFolder Folder;
        readonly List<Item> items = new List<Item>();
        TextBlock[] labels = new TextBlock[0];

        public Downloads(Browser browser, StorageFolder folder) { this.browser = browser; Folder = folder; }

        public async void Start(string url, string name, string referrer)
        {
            var item = new Item { Name = name, Url = url, Running = true, State = "startet" };
            items.Insert(0, item);
            StorageFile file = null;
            try
            {
                file = await Folder.CreateFileAsync(name + ".teil", CreationCollisionOption.GenerateUniqueName);
                using (var target = await file.OpenStreamForWriteAsync())
                {
                    DateTime shown = DateTime.MinValue;
                    var response = await Background.Run(() => browser.Engine.Http.Send(new HttpRequest
                    {
                        Url = url, Referrer = referrer, Sink = target, UseCache = false, Cancelled = () => item.Stop,
                        Progress = (done, total) =>
                        {
                            item.Done = done;
                            item.Total = total;
                            if ((DateTime.UtcNow - shown).TotalMilliseconds < 400) return;
                            shown = DateTime.UtcNow;
                            browser.OnUi(Refresh);
                        }
                    }));
                    if (!response.Ok) throw new IOException("Der Server antwortet mit " + response.Status + ".");
                }
                await file.RenameAsync(name, NameCollisionOption.GenerateUniqueName);
                item.Name = file.Name;
                item.State = "fertig, " + Ui.Size(item.Done);
                browser.Status(file.Name + " ist geladen.");
            }
            catch (Exception e)
            {
                item.State = item.Stop ? "abgebrochen" : "Fehler: " + e.GetBaseException().Message;
                browser.Status(name + ": " + item.State);
            }
            item.Running = false;
            if (!item.State.StartsWith("fertig") && file != null) try { await file.DeleteAsync(); } catch (Exception) { }
            if (labels.Length > 0 && labels[0].Parent != null) Refresh();
        }

        static string Describe(Item i) { return i.Name + ": " + (i.Running ? Ui.Size(i.Done) + (i.Total > 0 ? " von " + Ui.Size(i.Total) : "") : i.State); }

        void Refresh() { for (int i = 0; i < labels.Length && i < items.Count; i++) labels[i].Text = Describe(items[i]); }

        public async void Show()
        {
            var s = browser.NewScreen("Downloads");
            labels = items.Select(i => Ui.Text(Describe(i), 15)).ToArray();
            for (int n = 0; n < labels.Length; n++)
            {
                var item = items[n];
                s.Children.Add(Ui.Tap(labels[n], () => { if (item.Running) item.Stop = true; }, Ui.Panel, 10));
            }
            if (items.Any(i => i.Running)) s.Children.Add(Ui.Text("Zum Abbrechen antippen.", 13, Ui.Dim));
            s.Children.Add(Ui.Heading("Geladene Dateien"));
            await new Files(browser).List(s, Folder, Show);
        }

        public async Task SaveText(string name, string text)
        {
            var file = await Folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, text);
        }
    }

    /// <summary>A simple file manager for everything this app may see.</summary>
    class Files
    {
        // The save dialog leaves the app, so the file has to wait for its return.
        static StorageFile pending;
        static StorageFile clipboard;
        static bool move;
        readonly Browser browser;

        public Files(Browser browser) { this.browser = browser; }

        public async void ShowRoots()
        {
            var s = browser.NewScreen("Dateien");
            Action<string, StorageFolder> add = (name, folder) => s.Children.Add(Ui.Row(name, null, () => browser.Push(() => ShowFolder(name, folder))));
            add("Downloads von Lotse", browser.Downloads.Folder);
            add("Bilder", KnownFolders.PicturesLibrary);
            add("Musik", KnownFolders.MusicLibrary);
            add("Videos", KnownFolders.VideosLibrary);
            // Only phones with full access rights allow these.
            foreach (var path in new[] { @"C:\Data\Users\Public\Downloads", @"C:\Data\Users\Public\Documents", @"C:\Data\Users\Public", @"C:\" })
                try { add(path, await StorageFolder.GetFolderFromPathAsync(path)); } catch (Exception) { }
        }

        async void ShowFolder(string title, StorageFolder folder)
        {
            var s = browser.NewScreen(title);
            Action again = () => ShowFolder(title, folder);
            if (clipboard != null)
                s.Children.Add(Ui.Row("Hier einfügen", clipboard.Name, async () =>
                {
                    await Try(async () => { if (move) await clipboard.MoveAsync(folder, clipboard.Name, NameCollisionOption.GenerateUniqueName); else await clipboard.CopyAsync(folder, clipboard.Name, NameCollisionOption.GenerateUniqueName); });
                    clipboard = null;
                    again();
                }));
            s.Children.Add(Ui.Row("+  Neuer Ordner", null, () => browser.Push(() => Ask("Neuer Ordner", "", async name => await folder.CreateFolderAsync(name)))));
            await List(s, folder, again);
        }

        public async Task List(StackPanel s, StorageFolder folder, Action again)
        {
            try
            {
                foreach (var sub in await folder.GetFoldersAsync())
                {
                    var f = sub;
                    s.Children.Add(Ui.Row("\uD83D\uDCC1  " + f.DisplayName, null, () => browser.Push(() => ShowFolder(f.DisplayName, f))));
                }
                var files = (await folder.GetFilesAsync()).OrderByDescending(f => f.DateCreated).ToList();
                foreach (var item in files.Take(200))
                {
                    var f = item;
                    s.Children.Add(Ui.Row(f.Name, f.DateCreated.ToString("dd.MM.yyyy HH:mm"), () => browser.Push(() => ShowFile(f))));
                }
                if (files.Count > 200) s.Children.Add(Ui.Text("… und " + (files.Count - 200) + " ältere Dateien", 14, Ui.Dim));
                if (files.Count == 0) s.Children.Add(Ui.Text("Keine Dateien.", 15, Ui.Dim));
            }
            catch (Exception e) { s.Children.Add(Ui.Text("Kein Zugriff: " + e.Message, 15, Ui.Dim)); }
        }

        async void ShowFile(StorageFile file)
        {
            var s = browser.NewScreen(file.Name);
            string type = file.FileType.ToLowerInvariant();
            bool image = type == ".jpg" || type == ".jpeg" || type == ".png" || type == ".gif" || type == ".bmp", app = type == ".xap" || type == ".appx" || type == ".appxbundle";
            long size = 0;
            try { size = (long)(await file.GetBasicPropertiesAsync()).Size; } catch (Exception) { }
            s.Children.Add(Ui.Text(Ui.Size(size) + ", " + file.DateCreated.ToString("dd.MM.yyyy HH:mm"), 14, Ui.Dim));
            if (image)
                try
                {
                    var bitmap = new BitmapImage { DecodePixelWidth = 720 };
                    using (var stream = await file.OpenReadAsync()) await bitmap.SetSourceAsync(stream);
                    s.Children.Add(new Image { Source = bitmap, Margin = new Thickness(0, 10, 0, 10) });
                }
                catch (Exception e) { s.Children.Add(Ui.Text(e.Message, 14, Ui.Dim)); }
            s.Children.Add(Ui.Row(app ? "Installieren" : "Öffnen", app ? "Wenn das Handy es erlaubt, sonst über „Speichern unter“ und CMD Injector" : null, async () =>
            {
                bool ok = false;
                await Try(async () => ok = await Launcher.LaunchFileAsync(file));
                if (!ok) browser.Status(app ? "Das Handy startet die Installation nicht von hier. Nutze „Speichern unter“." : "Keine App kann diese Datei öffnen.");
            }));
            if (image) s.Children.Add(Ui.Row("In die Fotos kopieren", null, async () => { await Try(async () => await file.CopyAsync(KnownFolders.SavedPictures, file.Name, NameCollisionOption.GenerateUniqueName)); browser.Status("Kopiert."); }));
            s.Children.Add(Ui.Row("Speichern unter …", "Zum Beispiel in den Download-Ordner des Handys", () =>
            {
                pending = file;
                var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(file.Name) };
                picker.FileTypeChoices.Add("Datei", new List<string> { type == "" ? ".bin" : type });
                try { picker.PickSaveFileAndContinue(); } catch (Exception e) { browser.Status(e.Message); }
            }));
            s.Children.Add(Ui.Row("Kopieren", null, () => { clipboard = file; move = false; browser.Status("Öffne jetzt den Zielordner."); }));
            s.Children.Add(Ui.Row("Verschieben", null, () => { clipboard = file; move = true; browser.Status("Öffne jetzt den Zielordner."); }));
            s.Children.Add(Ui.Row("Umbenennen", null, () => browser.Push(() => Ask("Umbenennen", file.Name, async name => await file.RenameAsync(name)))));
            s.Children.Add(Ui.Row("Löschen", null, async () =>
            {
                var ask = new MessageDialog(file.Name + " endgültig löschen?");
                bool yes = false;
                ask.Commands.Add(new UICommand("Löschen", c => yes = true));
                ask.Commands.Add(new UICommand("Behalten"));
                await ask.ShowAsync();
                if (!yes) return;
                await Try(async () => { await file.DeleteAsync(); browser.Status("Gelöscht."); });
                browser.Pop();
            }));
        }

        void Ask(string title, string text, Func<string, Task> done)
        {
            var s = browser.NewScreen(title);
            var box = new TextBox { Text = text, RequestedTheme = ElementTheme.Dark };
            s.Children.Add(box);
            s.Children.Add(Ui.Tap(Ui.Text("Fertig"), async () => { if (box.Text.Trim() == "") return; await Try(() => done(box.Text.Trim())); browser.Pop(); }, Ui.Accent));
        }

        async Task Try(Func<Task> action) { string error = null; try { await action(); } catch (Exception e) { error = e.Message; } if (error != null) browser.Status(error); }

        public static async void Saved(Browser browser, FileSavePickerContinuationEventArgs e)
        {
            if (e.File == null || pending == null) return;
            try { await pending.CopyAndReplaceAsync(e.File); browser.Status("Gespeichert: " + e.File.Name); }
            catch (Exception x) { browser.Status(x.Message); }
            pending = null;
        }
    }
}
