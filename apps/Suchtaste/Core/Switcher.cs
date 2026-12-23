using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Suchtaste
{
    /// <summary>
    /// Points the search key at Lotse. The key always starts the Bing app, which hands over to another search provider in regions
    /// without Bing. So this names Lotse as that provider and switches Bing off for the phone's region, in a copy of the region file.
    /// </summary>
    sealed class Switcher
    {
        public const string SystemFolder = @"C:\Windows\System32\SearchMaps\BingConfiguration";
        const string DefaultFolder = @"C:\Data\SharedData\BingConfiguration", OwnName = "Suchtaste", Provider = "Lotse";
        // Names of the values in the Windows registry.
        const string DefaultProvider = "DefaultProvider", Folder = "BingConfigurationStorageFolder", FolderInUse = "IfConfigurationStorageBaseBuilt",
            BuiltFor = "DefaultConfigurationVersion", Update = "UpdateVersion";
        // Copies of the old values. They live next to the provider, so that they outlast this app being uninstalled.
        const string Old = "Alt.", Saved = "Gesichert";
        const string Lotse = "app://5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/";

        static readonly Native.Key machine = new Native.Key(Native.Key.Machine, @"SYSTEM\SearchMaps\Configuration");
        const string ProvidersPath = @"Software\Microsoft\Internet Explorer\SearchProviders";
        static readonly Native.Key providers = new Native.Key(Native.Key.User, ProvidersPath), own = new Native.Key(Native.Key.User, ProvidersPath + "\\" + Provider);

        /// <summary>The names Windows may have given Lotse's start page. The first one fits how Windows reads app packages.</summary>
        public static readonly string[] Tasks = { "App", "_default" };

        readonly string region;
        /// <param name="region">Two letters, for example DE.</param>
        public Switcher(string region) { this.region = region; }

        public static bool HasBackup { get { return own.Read(Saved) != null; } }

        /// <summary>True if every value and file is in place. Windows may have undone parts of it.</summary>
        public bool IsOn
        {
            get
            {
                if (!HasBackup || Text(providers, DefaultProvider) != Provider || Number(machine, FolderInUse) == 0) return false;
                string folder = Text(machine, Folder);
                if (!folder.EndsWith("\\" + OwnName)) return false;
                var files = RegionFiles();
                foreach (var name in files)
                {
                    var data = Native.ReadAll(InUse(folder) + "\\" + name);
                    if (data == null || !BingOff(data)) return false;
                }
                return files.Count > 0;
            }
        }

        /// <summary>The start page in use, as an index into Tasks.</summary>
        public int Task
        {
            get
            {
                for (int i = 0; i < Tasks.Length; i++) if (Text(own, "AppUri").StartsWith(Lotse + Tasks[i] + "?")) return i;
                return 0;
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
            line("AppUri", () => own.Read("AppUri"));
            line("Sicherung", () => HasBackup ? "ja" : "nein");
            return text.ToString();
        }

        public void SwitchOn(int task)
        {
            var problems = Problems();
            if (problems.Count > 0) throw new Exception(string.Join("\n", problems));
            string folder = BaseFolder() + "\\" + OwnName;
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
                Native.CreateFolder(folder);
                Native.CreateFolder(InUse(folder));
                foreach (var file in files) Native.WriteAll(InUse(folder) + "\\" + file.Key, file.Value);
                own.Write("DisplayName", Native.Value.Text(Provider));
                own.Write("AppUri", Native.Value.Text(Lotse + Tasks[task] + "?aktion=suche&q={searchTerms}"));
                // Used by Windows if Lotse is not installed.
                own.Write("Url", Native.Value.Text("https://www.google.com/search?q={searchTerms}"));
                machine.Write(Folder, Native.Value.Text(folder));
                machine.Write(FolderInUse, Native.Value.Number(1));
                providers.Write(DefaultProvider, Native.Value.Text(Provider));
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
            string folder = BaseFolder() + "\\" + OwnName;
            Restore(providers, DefaultProvider);
            Restore(machine, FolderInUse);
            Restore(machine, Folder);
            // Windows may have stored more region files here since.
            foreach (var sub in Native.List(folder, "*", true))
            {
                foreach (var name in Native.List(folder + "\\" + sub, "*.xml")) Native.DeleteFile(folder + "\\" + sub + "\\" + name);
                Native.DeleteEmptyFolder(folder + "\\" + sub);
            }
            foreach (var name in Native.List(folder, "*.xml")) Native.DeleteFile(folder + "\\" + name);
            Native.DeleteEmptyFolder(folder);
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

        /// <summary>Where Windows looks inside such a folder: once it has fetched an update, in a subfolder named after that.</summary>
        static string InUse(string folder)
        {
            string update = Text(machine, Update);
            return update == "" ? folder : folder + "\\" + update;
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
            bool used = HasBackup ? own.Read(Old + FolderInUse) != null && own.Read(Old + FolderInUse).AsNumber != 0 : Number(machine, FolderInUse) != 0;
            var files = new Dictionary<string, byte[]>();
            foreach (var name in RegionFiles())
            {
                var data = (used ? Native.ReadAll(InUse(BaseFolder()) + "\\" + name) : null) ?? Native.ReadAll(SystemFolder + "\\" + name);
                files[name] = TurnBingOff(data, name);
            }
            return files;
        }

        static readonly Regex search = new Regex("(<SearchEnabled\\b[^>]*\\bvalue\\s*=\\s*\")(true|false)(\")", RegexOptions.IgnoreCase);

        static bool BingOff(byte[] file)
        {
            var match = search.Match(Encoding.UTF8.GetString(file, 0, file.Length));
            return match.Success && match.Groups[2].Value.ToLowerInvariant() == "false";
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
