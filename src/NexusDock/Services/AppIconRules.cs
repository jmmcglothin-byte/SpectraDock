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

        // Cache only the identity, never the command line (it can contain private data).
        internal static string ShortcutIdentity(string path, string target, string arguments)
        {
            if (string.IsNullOrWhiteSpace(target)) return path;
            if (string.IsNullOrWhiteSpace(arguments) || PredecessorIcon.Matches(target)) return target;
            if (string.Equals(Path.GetFileName(target), "steam.exe", StringComparison.OrdinalIgnoreCase))
            {
                var args = arguments.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                string id = args.Length >= 2 && args[0].Equals("-applaunch", StringComparison.OrdinalIgnoreCase)
                    ? args[1].Trim('"') : null;
                if (id != null && id.Length > 0 && id.All(char.IsAsciiDigit))
                    return "steam:" + id;
                if (args.Length > 0 && PredecessorIcon.IsSteamLink(args[0].Trim('"'))) return Game;
            }
            // Unknown launcher, browser profile or app ID. Keep this shortcut independent.
            return path;
        }

        internal static string Key(string path, Func<string,string> resolve)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.StartsWith("https://",StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("http://",StringComparison.OrdinalIgnoreCase)) return path;
            if (path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
                path = resolve(path) ?? path;
            return PredecessorIcon.Matches(path) ? Game : path.ToLowerInvariant();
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
