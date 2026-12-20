using NexusDock.Models;
using NexusDock.Services;

namespace NexusDock.Services
{
    // Never point the portable test runner at a user's installed profile.
    internal static class Log
    {
        internal static readonly string Folder = Directory.CreateTempSubdirectory("SpectraDock-Test-").FullName;
        public static void Info(string message) { }
        public static void Error(string message, Exception ex) { }
    }
}

internal static class ProfileChecks
{
    private static void Require(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression("ok")] string check = "")
    {
        if (!ok) throw new Exception("Profile regression: " + check);
    }

    public static void Run()
    {
        try
        {
            var s = SettingsStore.Load(out var first, out var message);
            Require(first && message == null);
            var list = s.Lists[0];
            var a = new AppEntry { Path = "A.lnk", LocalIcon = "local.png" };
            var b = new AppEntry { Path = "B.lnk", LocalIcon = "keep.png" };
            var launcher = new AppEntry { Path = "steam.exe", LocalIcon = "launcher.png" };
            list.Apps.AddRange(new[] { a, b, launcher });
            s.CreateMiniDock(b).LauncherIconPath = "mine.webp";
            s.IconChoices[b.Path] = "keep.png";
            string Resolve(string path) => AppIconRules.ShortcutIdentity(path, "steam.exe",
                path == "A.lnk" ? "-applaunch 111" : "-applaunch 222");
            string Browser(string path) => AppIconRules.ShortcutIdentity(path, "browser.exe", "--app-id=xyz");
            Require(AppIconRules.Key("A.lnk", Browser) != AppIconRules.Key("B.lnk", Browser));
            Require(AppIconRules.Key("Predecessor.lnk", Browser) != AppIconRules.Game);
            Require(AppIconRules.ShortcutIdentity("x.lnk", "steam.exe", "-applaunch 961200 -foo") == AppIconRules.Game);
            Require(AppIconRules.ShortcutIdentity("x.lnk", "steam.exe", "") == "steam.exe");
            string url = Path.Combine(Log.Folder, "Predecessor.url");
            File.WriteAllText(url, "[InternetShortcut]\nURL=steam://rungameid/222");
            Require(AppIconRules.Key(url, Resolve) != AppIconRules.Game);
            File.WriteAllText(url, "[InternetShortcut]\nURL=steam://rungameid/961200");
            Require(AppIconRules.Key(url, Resolve) == AppIconRules.Game);
            AppIconRules.Apply(s, AppIconRules.Key(a.Path, Resolve), "first.webp", Resolve);
            Require(a.LocalIcon == null && b.LocalIcon == "keep.png" && launcher.LocalIcon == "launcher.png");
            Require(b.MiniDock.LauncherIconPath == "mine.webp" && s.IconChoices[b.Path] == "keep.png");
            s.ActiveList = list.Id;
            s.ScheduledList = s.Lists[1].Id;
            s.ContextList = s.Lists[2].Id;
            s.LaunchCounts["example"] = 1;
            Require(SettingsStore.Save(s));
            Require(s.ActiveList == s.Lists[2].Id);
            var path = SettingsStore.FilePath;
            string backup = path + ".bak";
            Require(File.Exists(backup));
            string export = Path.Combine(Log.Folder, "export.json");
            SettingsStore.Export(s, export);
            Require(SettingsStore.Import(export).ActiveList == list.Id);
            var loaded = SettingsStore.Load(out first, out message);
            Require(!first && message == null && loaded.ActiveList == list.Id && loaded.LaunchCounts["example"] == 1);
            Require(loaded.GlobalIcons[AppIconRules.Key("A.lnk", Resolve)] == "first.webp");
            Require(loaded.Lists[0].Apps[1].MiniDock.LauncherIconPath == "mine.webp");
            s.ContextList = null;
            Require(s.ActiveList == s.Lists[1].Id);
            s.ContextList = s.Lists[2].Id;
            s.ActiveList = Settings.TopListId;
            Require(s.ContextList == null && s.ScheduledList == null);
            s.ContextList = list.Id;
            s.ForgetList(list.Id);
            Require(s.ActiveList == Settings.TopListId);
            Console.WriteLine("Shortcut isolation, manual selection, schedules, context and backup exports passed.");

            Require(SettingsStore.Save(s));
            Require(SettingsStore.Import(backup).ActiveList == list.Id);
            File.WriteAllText(path + ".tmp", "{");
            Require(SettingsStore.Load(out first, out message).ActiveList == Settings.TopListId && message == null);
            File.WriteAllText(path, "{broken");
            var recovered = SettingsStore.Load(out first, out message);
            Require(!first && message != null && recovered.ActiveList == list.Id);
            Require(SettingsStore.Import(path).ActiveList == list.Id && SettingsStore.Import(backup).ActiveList == list.Id);
            Require(Directory.GetFiles(Log.Folder, "settings.json.broken-*").Length == 1);
            File.Delete(path);
            Require(SettingsStore.Load(out first, out message).ActiveList == list.Id && !first);
            File.WriteAllText(path, """{"Lists":[null]}""");
            File.WriteAllText(backup, "{}");
            File.Copy(export, path + ".tmp", true);
            Require(SettingsStore.Load(out first, out message).ActiveList == list.Id && !first);
            Require(SettingsStore.Import(backup).ActiveList == list.Id);
            string original = File.ReadAllText(path);
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Require(!SettingsStore.Save(s));
                SettingsStore.Load(out first, out message);
                Require(!first && message != null);
            }
            Require(!SettingsStore.Save(s) && File.ReadAllText(path) == original);
            Require(SettingsStore.Load(out first, out message).ActiveList == list.Id && message == null);
            Require(SettingsStore.Save(s));
            File.WriteAllText(path, "null");
            File.WriteAllText(backup, "bad");
            Require(SettingsStore.Load(out first, out message).Lists.Count > 0 && !first && message != null);
            Require(!File.Exists(path) && !File.Exists(backup));
            Console.WriteLine("Atomic replacement, interrupted save, recovery, corrupt files and locked profile checks passed.");
        }
        finally { Directory.Delete(Log.Folder, true); }
    }
}
