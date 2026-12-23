using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Text;
using Microsoft.Win32;

namespace Suchtaste
{
    /// <summary>Switches on and off against the registry and the files of the build machine, which has none of these paths itself.</summary>
    static class Test
    {
        const string Machine = @"SYSTEM\SearchMaps\Configuration", Providers = @"Software\Microsoft\Internet Explorer\SearchProviders";
        const string Data = @"C:\Data\SharedData", Folder = Data + @"\BingConfiguration";
        const string File81 = "\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Locale name=\"de-DE\">\r\n<SearchEnabled type=\"bool\" value=\"true\" />\r\n<BingMapSearchEnabled value=\"true\" type=\"bool\" />\r\n<A value=\"Säfte\" /></Locale>";
        static int failed;

        static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + what); if (!ok) failed++; }

        static string State()
        {
            var text = new StringBuilder();
            Action<RegistryKey> dump = null;
            dump = key =>
            {
                if (key == null) return;
                foreach (var name in key.GetValueNames().OrderBy(n => n)) text.AppendLine(key.Name + "|" + name + "|" + key.GetValueKind(name) + "|" + key.GetValue(name));
                foreach (var name in key.GetSubKeyNames()) { text.AppendLine(key.Name + "\\" + name); using (var sub = key.OpenSubKey(name)) dump(sub); }
            };
            using (var key = Registry.LocalMachine.OpenSubKey(Machine)) dump(key);
            using (var key = Registry.CurrentUser.OpenSubKey(Providers)) dump(key);
            foreach (var dir in new[] { Data, Switcher.SystemFolder })
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f)) text.AppendLine(file + "|" + Convert.ToBase64String(File.ReadAllBytes(file)));
            return text.ToString();
        }

        static void Clean()
        {
            Registry.LocalMachine.DeleteSubKeyTree(@"SYSTEM\SearchMaps", false);
            Registry.CurrentUser.DeleteSubKeyTree(Providers, false);
            foreach (var dir in new[] { @"C:\Data", Path.GetDirectoryName(Switcher.SystemFolder) }) if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        /// <param name="used">Like a phone that has already changed the search provider and kept region files.</param>
        /// <param name="update">Name of the last update from Bing, or null.</param>
        static void Phone(bool used, string update = null)
        {
            Clean();
            Directory.CreateDirectory(Switcher.SystemFolder);
            Directory.CreateDirectory(Data);
            foreach (var name in new[] { "de-DE", "hsb-DE", "de-AT", "en-US" }) File.WriteAllText(Switcher.SystemFolder + "\\BingConfiguration_" + name + ".xml", File81, new UTF8Encoding(false));
            using (var key = Registry.LocalMachine.CreateSubKey(Machine))
            {
                key.SetValue("BingConfigurationStorageFolder", Folder);
                key.SetValue("SafeSearch", 1);
                key.SetValue("DefaultConfigurationVersion", 1011);
                if (update != null) key.SetValue("UpdateVersion", update);
                if (used) key.SetValue("IfConfigurationStorageBaseBuilt", 1);
            }
            if (!used) return;
            string kept = update == null ? Folder : Folder + "\\" + update;
            Directory.CreateDirectory(kept);
            File.WriteAllText(kept + "\\BingConfiguration_de-DE.xml", File81.Replace("Säfte", "Neuer"), new UTF8Encoding(false));
            using (var key = Registry.CurrentUser.CreateSubKey(Providers)) key.SetValue("DefaultProvider", "");
        }

        static void Round(bool used, string update = null)
        {
            Console.WriteLine(update != null ? "-- updated phone" : used ? "-- used phone" : "-- fresh phone");
            string kept = update == null ? Folder : Folder + "\\" + update;
            Phone(used, update);
            string before = State();
            var s = new Switcher("DE");
            Check(s.Problems().Count == 0, "no problems: " + string.Join("; ", s.Problems()));
            s.Report();
            Check(!s.IsOn && !Switcher.HasBackup && State() == before, "looking changes nothing");

            s.SwitchOn();
            Check(s.IsOn && Switcher.HasBackup, "on");
            using (var key = Registry.LocalMachine.OpenSubKey(Machine))
            {
                Check((string)key.GetValue("BingConfigurationStorageFolder") == Folder && (int)key.GetValue("IfConfigurationStorageBaseBuilt") == 1, "folder set");
                Check(key.GetValueKind("IfConfigurationStorageBaseBuilt") == RegistryValueKind.DWord, "number stored as number");
            }
            using (var key = Registry.CurrentUser.OpenSubKey(Providers)) Check((string)key.GetValue("DefaultProvider") == "Lotse", "provider set");
            using (var key = Registry.CurrentUser.OpenSubKey(Providers + "\\Lotse")) Check((string)key.GetValue("Url") == Switcher.Page, "address set");
            string expected = (used ? File81.Replace("Säfte", "Neuer") : File81).Replace("<SearchEnabled type=\"bool\" value=\"true\"", "<SearchEnabled type=\"bool\" value=\"false\"");
            Check(File.ReadAllBytes(kept + "\\BingConfiguration_de-DE.xml").SequenceEqual(new UTF8Encoding(false).GetBytes(expected)), "only SearchEnabled changed, newest file used");
            Check(File.ReadAllText(Folder + "\\BingConfiguration_hsb-DE.xml").Contains("<SearchEnabled type=\"bool\" value=\"false\""), "other language of the region changed too");
            Check(Directory.GetFiles(Folder, "*.xml").Concat(Directory.GetFiles(kept, "*.xml")).Distinct().Count() == 2, "only files of the region");

            using (var key = Registry.CurrentUser.OpenSubKey(Providers + "\\Lotse", true)) key.SetValue("AppUri", "app://x/App");
            Check(!s.IsOn, "notices the address of an earlier version");
            s.SwitchOn();
            using (var key = Registry.CurrentUser.OpenSubKey(Providers + "\\Lotse")) Check(s.IsOn && key.GetValue("AppUri") == null, "replaces it");
            File.WriteAllText(kept + "\\BingConfiguration_de-DE.xml", "damaged");
            Check(!s.IsOn && Switcher.HasBackup, "notices a damaged file");
            s.SwitchOn();
            Check(File.ReadAllBytes(kept + "\\BingConfiguration_de-DE.xml").SequenceEqual(new UTF8Encoding(false).GetBytes(expected)), "repairs it from the original");
            if (used)
            {
                File.WriteAllText(kept + "\\BingConfiguration_de-DE.xml", File81.Replace("Säfte", "Neuer"), new UTF8Encoding(false));
                Check(!s.IsOn && Switcher.HasBackup, "notices that Windows replaced the file");
                s.SwitchOn();
                Check(s.IsOn, "on again");
            }

            s.SwitchOff();
            string after = State();
            // An empty key stays behind on a phone that had none, everything else is as before.
            Check(after == before, "off restores everything" + (after == before ? "" : "\n" + before + "\n=>\n" + after));
            Check(!Switcher.HasBackup && !Directory.Exists(Folder + "\\Suchtaste-Original"), "nothing left");
        }

        /// <summary>A phone that version 1.0.53 has switched, with files of its own that Windows' search ignored.</summary>
        static void Former()
        {
            Console.WriteLine("-- switched by an earlier version");
            Phone(true);
            string before = State(), former = Folder + "\\Suchtaste";
            Directory.CreateDirectory(former);
            File.WriteAllText(former + "\\BingConfiguration_de-DE.xml", File81.Replace("true", "false"));
            using (var key = Registry.LocalMachine.OpenSubKey(Machine, true)) key.SetValue("BingConfigurationStorageFolder", former);
            using (var key = Registry.CurrentUser.CreateSubKey(Providers + "\\Lotse"))
            {
                key.SetValue("Alt.BingConfigurationStorageFolder", Folder);
                key.SetValue("Alt.IfConfigurationStorageBaseBuilt", 1);
                key.SetValue("Alt.DefaultProvider", "");
                key.SetValue("Gesichert", 1);
                key.SetValue("Url", Switcher.Page);
            }
            using (var key = Registry.CurrentUser.CreateSubKey(Providers)) key.SetValue("DefaultProvider", "Lotse");
            var s = new Switcher("DE");
            string report = s.Report();
            Check(report.Contains("\nBingConfiguration_de-DE.xml = Bing an, D:") && report.Contains("\nSuchtaste\\BingConfiguration_de-DE.xml = Bing aus, D:"), "report shows the rights of both files\n" + report);
            Check(!s.IsOn && Switcher.HasBackup && s.Problems().Count == 0, "is not on yet, can be switched");
            s.SwitchOn();
            using (var key = Registry.LocalMachine.OpenSubKey(Machine)) Check(s.IsOn && (string)key.GetValue("BingConfigurationStorageFolder") == Folder && !Directory.Exists(former), "uses Windows' own files now");
            s.SwitchOff();
            Check(State() == before, "off restores the state before both versions");
        }

        static void Failure()
        {
            Console.WriteLine("-- failures");
            Phone(true);
            Check(new Switcher("XX").Problems().Count > 0, "unknown region is reported");
            using (var key = Registry.LocalMachine.OpenSubKey(Machine, true)) key.DeleteValue("DefaultConfigurationVersion");
            Check(new Switcher("DE").Problems().Any(p => p.Contains("DefaultConfigurationVersion")), "a phone that would ignore the switch is reported");
            Phone(true);
            // A file in place of the folder makes the first step after the backup fail.
            File.WriteAllText(Folder + "\\Suchtaste-Original", "x");
            string before = State();
            string message = null;
            try { new Switcher("DE").SwitchOn(); } catch (Exception e) { message = e.Message; }
            Check(message != null && message.Contains("zurückgesetzt"), "failure is reported: " + message);
            Check(State() == before && !Switcher.HasBackup, "a failed switch leaves nothing behind");
            Phone(true);
            Deny(true);
            before = State();
            var problems = new Switcher("DE").Problems();
            Check(problems.Count == 1 && problems[0].Contains("Fehler 5"), "missing rights are reported: " + string.Join("; ", problems));
            message = null;
            try { new Switcher("DE").SwitchOn(); } catch (Exception e) { message = e.Message; }
            Check(message != null && State() == before, "without rights nothing is touched");
            Deny(false); // or the cleanup could not delete the key
        }

        static void Deny(bool on)
        {
            var rule = new RegistryAccessRule("Everyone", RegistryRights.SetValue, AccessControlType.Deny);
            using (var key = Registry.LocalMachine.OpenSubKey(Machine, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadPermissions | RegistryRights.ChangePermissions))
            {
                var rules = key.GetAccessControl();
                if (on) rules.AddAccessRule(rule); else rules.RemoveAccessRule(rule);
                key.SetAccessControl(rules);
            }
        }

        static int Main()
        {
            if (Environment.GetEnvironmentVariable("CI") != "true") { Console.WriteLine("Changes the registry, runs on the build machine only."); return 2; }
            try { Round(false); Round(true); Round(true, "7.2"); Former(); Failure(); } finally { Clean(); }
            Console.WriteLine(failed == 0 ? "All passed" : failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
