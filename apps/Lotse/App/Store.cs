using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Lotse.Core;
using Windows.Storage;

namespace Lotse
{
    class Bookmark { public string Title, Url; }

    /// <summary>Settings and lists the user makes. Lists are text files, one tab-separated entry per line.</summary>
    class Store
    {
        readonly IPlatform files;
        readonly ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;
        public readonly List<Bookmark> Bookmarks, History;
        /// <summary>How to show a site: "m" modern, "f" fast, "o" original engine.</summary>
        public readonly Dictionary<string, string> Modes = new Dictionary<string, string>();
        bool historyChanged;

        public Store(IPlatform files)
        {
            this.files = files;
            Bookmarks = Read("bookmarks.txt");
            History = Read("history.txt");
            foreach (var m in Read("modes.txt")) Modes[m.Url] = m.Title;
        }

        List<Bookmark> Read(string name)
        {
            var data = files.ReadFile(name);
            if (data == null) return new List<Bookmark>();
            return Encoding.UTF8.GetString(data, 0, data.Length).Split('\n').Select(l => l.Split('\t')).Where(p => p.Length == 2).Select(p => new Bookmark { Url = p[0], Title = p[1] }).ToList();
        }

        void Write(string name, IEnumerable<Bookmark> list)
        {
            string text = string.Join("\n", list.Select(b => Clean(b.Url) + "\t" + Clean(b.Title)));
            Background.Run(() => { files.WriteFile(name, Encoding.UTF8.GetBytes(text)); return 0; });
        }

        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }

        public void SaveBookmarks() { Write("bookmarks.txt", Bookmarks.ToList()); }

        public void SetMode(string site, string mode)
        {
            if (mode == null) Modes.Remove(site); else Modes[site] = mode;
            Write("modes.txt", Modes.Select(m => new Bookmark { Url = m.Key, Title = m.Value }).ToList());
        }

        public void Visited(string url, string title)
        {
            History.RemoveAll(h => h.Url == url);
            History.Insert(0, new Bookmark { Url = url, Title = title });
            if (History.Count > 500) History.RemoveRange(500, History.Count - 500);
            historyChanged = true;
        }

        public void SaveHistory() { if (historyChanged) { historyChanged = false; Write("history.txt", History.ToList()); } }
        public void ClearHistory() { History.Clear(); historyChanged = true; SaveHistory(); Set("searches", ""); }

        /// <summary>The last words searched for, newest first.</summary>
        public List<string> Searches { get { return Get("searches", "").Split('\n').Where(s => s != "").ToList(); } }
        public void Searched(string words) { words = Clean(words); if (words.Length <= 200) Set("searches", string.Join("\n", new[] { words }.Concat(Searches.Where(s => s != words)).Take(8))); }

        public string Get(string key, string otherwise) { return settings.Values[key] as string ?? otherwise; }
        public void Set(string key, string value) { settings.Values[key] = value; }
        public bool On(string key, bool otherwise) { return Get(key, otherwise ? "1" : "0") == "1"; }
        public void Set(string key, bool value) { Set(key, value ? "1" : "0"); }
    }
}
