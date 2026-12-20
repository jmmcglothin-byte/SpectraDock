using System;
using System.IO;
using System.Linq;
using NexusDock.Models;

namespace NexusDock.Services
{
    internal static class AppIconRules
    {
        internal const string Game = "steam:961200";
        internal const string Mist = "builtin:Predecessor-Mist.webp";
        internal static Stream OpenMist() => typeof(AppIconRules).Assembly.GetManifestResourceStream("SpectraDock.PredecessorMist")
            ?? throw new FileNotFoundException("Missing Predecessor artwork");

        internal static string Key(string path, Func<string,string> resolve)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("http://",StringComparison.OrdinalIgnoreCase)) return path;
            if (PredecessorIcon.PreserveOriginal(path,resolve)) return Game;
            if (path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
                path = resolve(path) ?? path;
            return path.ToLowerInvariant();
        }

        // Only explicit global changes replace existing picks for this same app.
        // The default shipped with the app leaves user customizations intact.
        internal static void Apply(Settings s, string key, string file, Func<string,string> resolve)
        {
            if (file == null) s.GlobalIcons.Remove(key);
            else s.GlobalIcons[key] = file;
            foreach (var path in s.IconChoices.Keys.Where(p => Key(p,resolve)==key).ToList())
                s.IconChoices.Remove(path);
            foreach (var group in s.AllGroups())
            foreach (var entry in group.Apps)
            {
                if (Key(entry.Path,resolve) != key) continue;
                entry.LocalIcon = null;
                if (entry.MiniDock != null) entry.MiniDock.LauncherIconPath = "";
            }
        }
    }
}
