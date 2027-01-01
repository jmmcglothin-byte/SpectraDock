using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NexusDock.Models;

namespace NexusDock.Services
{
    public enum GameVerdict { Game, NotGame, Unknown }

    /// <summary>
    /// Decides whether a full-screen app is a game (which gets the performance overlay and the game lighting scene).
    /// Order: your own choices, then apps that are never games, then games installed by a game launcher, else unknown
    /// (the dock asks once).
    /// </summary>
    public static class GameClassifier
    {
        // Full-screen apps that are not games: browsers and AI apps, video players, creative and office tools,
        // chat apps, game launchers themselves, and Windows' own prompts.
        private static readonly HashSet<string> NeverGames = new(StringComparer.OrdinalIgnoreCase)
        {
            "claude", "chatgpt", "codex", "copilot", "perplexity", "gemini",
            "opera", "chrome", "msedge", "firefox", "brave", "vivaldi", "arc", "thorium", "librewolf", "zen", "msedgewebview2",
            "snippingtool", "screenclippinghost", "screensketch", "sharex", "greenshot",
            "mpv", "vlc", "potplayer", "potplayermini", "potplayermini64", "mpc-hc", "mpc-hc64", "mpc-be64", "wmplayer", "video.ui",
            "microsoft.media.player", "plex", "plexamp", "netflix", "kodi", "stremio", "spotify", "applemusic", "itunes",
            "photos", "microsoft.photos", "photosapp", "photoshop", "illustrator", "afterfx", "premiere pro", "lightroom", "davinci resolve",
            "resolve", "blender", "obs64", "obs", "streamlabs", "comfy desktop", "comfyui", "inkwell studio", "kanali",
            "code", "cursor", "devenv", "rider64", "idea64", "pycharm64", "windowsterminal", "wt", "powershell", "pwsh", "cmd", "notepad", "notepad++",
            "winword", "excel", "powerpnt", "outlook", "onenote", "olk", "msaccess", "acrobat", "acrord32", "sumatrapdf",
            "teams", "ms-teams", "slack", "discord", "zoom", "telegram", "whatsapp", "signal", "skype",
            "steam", "steamwebhelper", "epicgameslauncher", "battle.net", "galaxyclient", "eadesktop", "origin", "upc",
            "ubisoftconnect", "xboxpcapp", "gamebar", "riotclientux", "riotclientservices", "playnite.desktopapp", "playnite.fullscreenapp",
            "credentialuibroker", "pickerhost", "applicationframehost", "consent", "lockapp", "logonui", "systemsettings",
            "mstsc", "vmconnect", "vmware", "virtualbox", "parsecd", "moonlight", "anydesk", "teamviewer",
        };

        // Folders where game launchers install games.
        private static readonly string[] GameFolders =
        {
            @"\steamapps\common\", @"\epic games\", @"\gog games\", @"\gog galaxy\games\", @"\ea games\", @"\origin games\",
            @"\ubisoft game launcher\games\", @"\xboxgames\", @"\riot games\", @"\rockstar games\", @"\grinding gear games\",
            @"\itch\apps\", @"\amazon games\library\", @"\battlestate games\", @"\wargaming.net\games\",
        };

        // Launchers that live in a game folder but are not games themselves.
        private static readonly string[] LauncherNames = { "launcher", "bootstrap", "crashreport", "unitycrashhandler", "setup" };

        public static string Key(string processName) => (processName ?? "").Trim().ToLowerInvariant().Replace(".exe", "");

        public static GameVerdict Judge(string processName, string exePath, Settings s, out string why)
        {
            string key = Key(processName);
            if (s.GameApps.Contains(key, StringComparer.OrdinalIgnoreCase)) { why = "you marked it as a game"; return GameVerdict.Game; }
            if (s.NotGameApps.Contains(key, StringComparer.OrdinalIgnoreCase)) { why = "you marked it as not a game"; return GameVerdict.NotGame; }
            if (NeverGames.Contains(key)) { why = "known app, not a game"; return GameVerdict.NotGame; }
            string path = (exePath ?? "").Replace('/', '\\').ToLowerInvariant();
            if (path.Length > 0 && GameFolders.Any(f => path.Contains(f)) && !LauncherNames.Any(n => key.Contains(n)))
            { why = "installed by a game launcher"; return GameVerdict.Game; }
            why = "not known yet";
            return GameVerdict.Unknown;
        }

        /// <summary>A friendly name for the app (its file description, else the process name).</summary>
        public static string DisplayName(string processName, string exePath)
        {
            try
            {
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    var d = FileVersionInfo.GetVersionInfo(exePath).FileDescription?.Trim();
                    if (!string.IsNullOrEmpty(d) && d.Length <= 40) return d;
                }
            }
            catch { }
            return processName ?? "This app";
        }

        /// <summary>Records your choice for an app (and clears the opposite one).</summary>
        public static void Mark(Settings s, string processName, bool game)
        {
            string key = Key(processName);
            if (key.Length == 0) return;
            s.GameApps.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            s.NotGameApps.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            (game ? s.GameApps : s.NotGameApps).Add(key);
        }

        public static void Forget(Settings s, string processName)
        {
            string key = Key(processName);
            s.GameApps.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            s.NotGameApps.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        }
    }
}
