using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Suchtaste
{
    /// <summary>
    /// Points the search key at Lotse. The key always starts the Bing app, which hands over to another search provider in regions
    /// without Bing. So this names Lotse as that provider and switches Bing off for the phone's region, in the region files
    /// that Windows keeps on the data partition. The search may read those. Files of our own next to them were ignored on a Lumia 1020,
    /// and the emulator does the same when the search has no right to read them.
    /// </summary>
    sealed class Switcher
    {
        public const string SystemFolder = @"C:\Windows\System32\SearchMaps\BingConfiguration";
        const string DefaultFolder = @"C:\Data\SharedData\BingConfiguration", Originals = "Suchtaste-Original", Provider = "Lotse";
        /// <summary>Where versions up to 1.0.55 put changed files, and pointed Windows to.</summary>
        const string FormerFolder = "Suchtaste";
        // Names of the values in the Windows registry.
        const string DefaultProvider = "DefaultProvider", Folder = "BingConfigurationStorageFolder", FolderInUse = "IfConfigurationStorageBaseBuilt",
            BuiltFor = "DefaultConfigurationVersion", Update = "UpdateVersion";
        // Copies of the old values. They live next to the provider, so that they outlast this app being uninstalled.
        const string Old = "Alt.", Saved = "Gesichert";
        /// <summary>
        /// A page that opens Lotse, from Web/suche.svg. The provider could name an app instead (AppUri), but Windows then fails to start it
        /// and shows www.bing.com. That holds for its own apps too, seen in the emulator.
        /// The address names a commit, so that the browser keeps the page for a year. After changing the page, put its new commit here.
        /// </summary>
        public const string Page = "https://cdn.jsdelivr.net/gh/Ambivalenton/lumia-apps@fe24ade441d66af264e9c71e8b5292252dc93f13/apps/Suchtaste/Web/suche.svg?q={searchTerms}";

        static readonly Native.Key machine = new Native.Key(Native.Key.Machine, @"SYSTEM\SearchMaps\Configuration");
        const string ProvidersPath = @"Software\Microsoft\Internet Explorer\SearchProviders";
        static readonly Native.Key providers = new Native.Key(Native.Key.User, ProvidersPath), own = new Native.Key(Native.Key.User, ProvidersPath + "\\" + Provider);

        readonly string region;
        /// <param name="region">Two letters, for example DE.</param>
        public Switcher(string region) { this.region = region; }

        public static bool HasBackup { get { return own.Read(Saved) != null; } }

        /// <summary>True if every value and file is in place. Windows may have undone parts of it.</summary>
        public bool IsOn
        {
            get
            {
                if (!HasBackup || Text(providers, DefaultProvider) != Provider || Text(own, "Url") != Page || own.Read("AppUri") != null || Number(machine, FolderInUse) == 0) return false;
                if (Text(machine, Folder).TrimEnd('\\') != BaseFolder()) return false;
                var files = RegionFiles();
                foreach (var name in files)
                {
                    var data = Native.ReadAll(InUse(name));
                    if (data == null || !BingOff(data)) return false;
                }
                return files.Count > 0;
            }
        }

        /// <summary>What stands in the way of switching. Only opens and reads, changes nothing. Empty means ready.</summary>
        public List<string> Problems()
        {
            var problems = new List<string>();
            Action<string> add = text => { if (text != null) problems.Add(text); };
            add(machine.WriteError());
            add(providers.WriteError());
            try
            {
                add(Native.FolderWriteError(BaseFolder()));
                foreach (var name in RegionFiles()) if (Native.ReadAll(InUse(name)) != null) add(Native.FileWriteError(InUse(name)));
                if (RegionFiles().Count == 0) add("Für die Region " + region + " gibt es keine Länderdatei.");
                Prepare();
                // Without this number, or with a wrong one, Windows ignores the folder. It writes the number when it first builds the folder.
                if (machine.Read(BuiltFor) == null) add("Windows hat seinen Ordner für Suchdaten noch nicht angelegt (" + BuiltFor + " fehlt). Umstellen hätte so keine Wirkung.");
            }
            catch (Exception e) { add(e.Message); }
            return problems;
        }

        public string Report()
        {
            var text = new StringBuilder();
            Action<string, Func<object>> line = (name, read) =>
            {
                string value;
                try { value = Convert.ToString(read() ?? "fehlt"); } catch (Exception e) { value = e.Message; }
                text.Append(name).Append(" = ").Append(value).Append('\n');
            };
            line("Region", () => region);
            line("Länderdateien", () => string.Join(", ", RegionFiles()));
            line(Folder, () => machine.Read(Folder));
            line(FolderInUse, () => machine.Read(FolderInUse));
            line(BuiltFor, () => machine.Read(BuiltFor));
            line(Update, () => machine.Read(Update));
            line(DefaultProvider, () => providers.Read(DefaultProvider));
            line("Url", () => own.Read("Url"));
            line("Sicherung", () => HasBackup ? "ja" : "nein");
            line("Rechte am Ordner", () => Native.Rights(BaseFolder()));
            foreach (var file in FilesToExplain()) line(file.Substring(BaseFolder().Length + 1), () => (BingOff(Native.ReadAll(file)) ? "Bing aus, " : "Bing an, ") + Native.Rights(file));
            return text.ToString();
        }

        public void SwitchOn()
        {
            var problems = Problems();
            if (problems.Count > 0) throw new Exception(string.Join("\n", problems));
            var files = Prepare();
            if (!HasBackup)
            {
                own.DeleteAll();
                Save(machine, Folder);
                Save(machine, FolderInUse);
                Save(providers, DefaultProvider);
                own.Write(Saved, Native.Value.Number(1)); // last, so that a half-made backup never counts
            }
            try
            {
                Native.CreateFolder(BaseFolder());
                Native.CreateFolder(BaseFolder() + "\\" + Originals);
                foreach (var file in files) TurnOff(file.Key, file.Value);
                own.Write("DisplayName", Native.Value.Text(Provider));
                own.Delete("AppUri"); // from earlier versions of this app
                own.Write("Url", Native.Value.Text(Page));
                machine.Write(Folder, Native.Value.Text(BaseFolder()));
                machine.Write(FolderInUse, Native.Value.Number(1));
                providers.Write(DefaultProvider, Native.Value.Text(Provider));
                RemoveFolder(FormerFolder);
                if (!IsOn) throw new Exception("Windows hat die Änderungen nicht übernommen.");
            }
            catch (Exception e)
            {
                try { SwitchOff(); }
                catch (Exception undo) { throw new Exception(e.Message + "\nAuch das Zurücksetzen ist gescheitert: " + undo.Message); }
                throw new Exception(e.Message + "\nAlles wurde wieder zurückgesetzt.");
            }
        }

        public void SwitchOff()
        {
            if (!HasBackup) throw new Exception("Es gibt keine Sicherung, also auch nichts zurückzusetzen.");
            foreach (var name in RegionFiles())
            {
                string file = InUse(name);
                var data = Native.ReadAll(file);
                var original = Native.ReadAll(Original(name));
                // Without a backup there was no such file before. And a file that switches Bing on again is a newer one from Windows.
                if (original != null) { if (data == null || !BingOn(data)) Native.WriteAll(file, original); }
                else if (data != null && BingOff(data)) Native.DeleteFile(file);
            }
            Restore(providers, DefaultProvider);
            Restore(machine, FolderInUse);
            Restore(machine, Folder);
            RemoveFolder(Originals);
            RemoveFolder(FormerFolder);
            own.DeleteAll(); // last, because it holds the backup
        }

        static void Save(Native.Key key, string name)
        {
            var value = key.Read(name);
            if (value != null) own.Write(Old + name, value);
        }

        static void Restore(Native.Key key, string name)
        {
            var value = own.Read(Old + name);
            if (value == null) key.Delete(name); else key.Write(name, value);
        }

        static string Text(Native.Key key, string name) { return Convert.ToString(key.Read(name)) ?? ""; }
        static int Number(Native.Key key, string name) { var value = key.Read(name); return value == null ? 0 : value.AsNumber; }

        /// <summary>The folder Windows keeps its region files in when nothing is switched.</summary>
        static string BaseFolder()
        {
            string folder = HasBackup ? Text(own, Old + Folder) : Text(machine, Folder);
            return folder == "" ? DefaultFolder : folder.TrimEnd('\\');
        }

        /// <summary>The region file that Windows reads: once it has fetched an update, the one in a subfolder named after that, if there is one.</summary>
        static string InUse(string name)
        {
            string update = Text(machine, Update), updated = BaseFolder() + "\\" + update + "\\" + name;
            return update != "" && Native.ReadAll(updated) != null ? updated : BaseFolder() + "\\" + name;
        }

        /// <summary>Where the unchanged region file is kept.</summary>
        static string Original(string name) { return BaseFolder() + "\\" + Originals + "\\" + name; }

        static void TurnOff(string name, byte[] changed)
        {
            string file = InUse(name);
            var data = Native.ReadAll(file);
            // Kept and checked first, so that the original outlasts an interrupted change.
            if (data != null && BingOn(data))
            {
                Native.WriteAll(Original(name), data);
                if (!(Native.ReadAll(Original(name)) ?? new byte[0]).SequenceEqual(data)) throw new Exception("Die Sicherung von " + name + " ist unvollständig.");
            }
            Native.WriteAll(file, changed);
        }

        static void RemoveFolder(string name)
        {
            string folder = BaseFolder() + "\\" + name;
            foreach (var sub in Native.List(folder, "*", true))
            {
                foreach (var file in Native.List(folder + "\\" + sub, "*.xml")) Native.DeleteFile(folder + "\\" + sub + "\\" + file);
                Native.DeleteEmptyFolder(folder + "\\" + sub);
            }
            foreach (var file in Native.List(folder, "*.xml")) Native.DeleteFile(folder + "\\" + file);
            Native.DeleteEmptyFolder(folder);
        }

        /// <summary>The region files on this phone, and those of an earlier version of this app. Their rights differ if the search ignored the latter for that.</summary>
        List<string> FilesToExplain()
        {
            var files = new List<string>();
            try
            {
                foreach (var name in RegionFiles().Take(1))
                    foreach (var file in new[] { InUse(name), BaseFolder() + "\\" + FormerFolder + "\\" + name }) if (Native.ReadAll(file) != null) files.Add(file);
            }
            catch (Exception) { } // the lines above name the reason
            return files;
        }

        /// <summary>All languages of the region, because Windows picks one of them by the display language.</summary>
        List<string> RegionFiles()
        {
            var match = new Regex("^BingConfiguration_[A-Za-z-]+-" + Regex.Escape(region) + "([_-].*)?\\.xml$", RegexOptions.IgnoreCase);
            return Native.List(SystemFolder, "BingConfiguration_*.xml").Where(name => match.IsMatch(name)).ToList();
        }

        /// <summary>The changed region files, made from the newest version on the phone.</summary>
        Dictionary<string, byte[]> Prepare()
        {
            var files = new Dictionary<string, byte[]>();
            foreach (var name in RegionFiles())
            {
                var data = Native.ReadAll(InUse(name));
                // Changed before, or damaged by an interrupted change: start from the original.
                if (data == null || !BingOn(data)) data = Native.ReadAll(Original(name)) ?? Native.ReadAll(SystemFolder + "\\" + name);
                files[name] = TurnBingOff(data, name);
            }
            return files;
        }

        static readonly Regex search = new Regex("(<SearchEnabled\\b[^>]*\\bvalue\\s*=\\s*\")(true|false)(\")", RegexOptions.IgnoreCase);

        static bool BingOff(byte[] file) { return Bing(file) == "false"; }
        static bool BingOn(byte[] file) { return Bing(file) == "true"; }
        static string Bing(byte[] file)
        {
            var match = search.Match(Encoding.UTF8.GetString(file, 0, file.Length));
            return match.Success ? match.Groups[2].Value.ToLowerInvariant() : null;
        }

        static byte[] TurnBingOff(byte[] file, string name)
        {
            // The byte order mark stays, GetString keeps it as a character.
            string text = Encoding.UTF8.GetString(file, 0, file.Length);
            if (!search.IsMatch(text)) throw new Exception(name + " hat keinen Eintrag SearchEnabled.");
            return Encoding.UTF8.GetBytes(search.Replace(text, "${1}false${3}"));
        }
    }
}
