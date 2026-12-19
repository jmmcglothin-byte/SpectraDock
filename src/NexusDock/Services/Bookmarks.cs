using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;


namespace NexusDock.Services
{
    internal static class Bookmarks
    {
        // Only the manual address box accepts a missing scheme. Never turn arbitrary
        // dropped text, command lines or local files into launch targets.
        internal static string Address(string text, bool typed = false)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 16384 || text.Any(char.IsControl)
                || text.Contains('\\') || text.Contains('"')) return null;
            if (typed && !text.Contains("://"))
            {
                if (text.Contains(' ') || text.StartsWith("/")) return null;
                text = "https://" + text;
            }
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http") ||
                uri.Host.Length == 0 || uri.UserInfo.Length != 0) return null;
            if (typed && !uri.Host.Contains('.') && !uri.IsLoopback && uri.HostNameType != UriHostNameType.IPv6)
                return null;
            return uri.AbsoluteUri;
        }

        internal static string FromText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (string line in text.TrimEnd((char)0).Split('\r', '\n'))
            {
                var value = line.Trim();
                if (value.Length == 0 || value.StartsWith("#")) continue;
                return Address(value);
            }
            return null;
        }

        internal static bool IsGameShortcut(string file)
        {
            try
            {
                if (file.StartsWith(@"\\") || new FileInfo(file).Length > 65536) return false;
                var url = File.ReadLines(file).FirstOrDefault(s => s.StartsWith("URL=", StringComparison.OrdinalIgnoreCase));
                return url != null && System.Text.RegularExpressions.Regex.IsMatch(url,
                    @"^URL=steam://(rungameid|run|launch)/[0-9]+/?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            catch (Exception) { return false; }
        }

        internal static string Shortcut(string file)
        {
            try
            {
                if (!file.EndsWith(".url", StringComparison.OrdinalIgnoreCase) ||
                    file.StartsWith(@"\\") || new FileInfo(file).Length > 65536) return null;
                bool inside = false;
                foreach (var raw in File.ReadLines(file))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("[")) inside = line.Equals("[InternetShortcut]", StringComparison.OrdinalIgnoreCase);
                    if (inside && line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                        return Address(line.Substring(4));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            return null;
        }

        internal const string Default = "Windows default", Primary = "Primary browser", Auto = "Automatic";
        // Resolve only known browsers under standard installation folders. Imported
        // browser settings are labels, never executable paths or command strings.
        private static readonly (string Name, string Relative)[] Choices =
        {
            ("Edge", @"Microsoft\Edge\Application\msedge.exe"),
            ("Chrome", @"Google\Chrome\Application\chrome.exe"),
            ("Brave", @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            ("Firefox", @"Mozilla Firefox\firefox.exe"),
            ("Opera GX", @"Opera GX\opera.exe"),
            ("Opera GX", @"Opera GX\launcher.exe"),
            ("Opera", @"Opera\opera.exe"),
            ("Opera", @"Opera\launcher.exe"),
            ("Vivaldi", @"Vivaldi\Application\vivaldi.exe")
        };

        internal static bool SupportsApp(string name) => name is "Edge" or "Chrome" or "Brave";
        internal static Dictionary<string,string> Installed()
        {
            var result = new Dictionary<string,string>();
            foreach (var (id, relative) in Choices)
            {
                if (result.ContainsKey(id)) continue;
                foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
                {
                    string root = Environment.GetFolderPath(folder);
                    if (!Path.IsPathFullyQualified(root)) continue;
                    var path = Path.Combine(root, relative);
                    if (!File.Exists(path)) continue;
                    result.Add(id, path);
                    break;
                }
            }
            return result;
        }

        internal static string Resolve(string choice, string primary, bool app, IEnumerable<string> installed)
        {
            string name = choice == Primary ? primary : choice;
            if (app && !SupportsApp(name))
                name = SupportsApp(primary) ? primary : Auto;
            if (name == Auto) return installed.FirstOrDefault(SupportsApp) ?? Default;
            return name;
        }

        internal sealed class ExitWatch
        {
            private bool seen;
            private long? absentSince;
            public bool ShouldClose(bool primaryRunning, long now)
            {
                if (primaryRunning) { seen = true; absentSince = null; return false; }
                if (!seen) return false;
                absentSince ??= now;
                return now - absentSince.Value >= 3000;
            }
        }

        internal static void Isolate(ProcessStartInfo request, string group, string address)
        {
            var key = System.Text.Encoding.UTF8.GetBytes(group + "\n" + address);
            string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(key));
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SpectraDock", "WebApps", Path.GetFileNameWithoutExtension(request.FileName), id);
            request.ArgumentList.Add("--user-data-dir=" + folder);
            request.ArgumentList.Add("--no-first-run");
            request.ArgumentList.Add("--no-default-browser-check");
            request.ArgumentList.Add("--disable-background-mode");
        }

        internal static ProcessStartInfo Request(string url, string choice, string primary, bool app,
            IReadOnlyDictionary<string,string> installed)
        {
            string address = Address(url);
            if (address == null) throw new ArgumentException("Choose a valid HTTP or HTTPS bookmark.");
            string name = Resolve(choice, primary, app, installed.Keys);
            if (name == Default && !app) return new ProcessStartInfo(address) { UseShellExecute = true };
            if (name == null || !installed.TryGetValue(name, out var path))
                throw new InvalidOperationException(app
                    ? "App windows need Edge, Chrome or Brave. Choose an installed browser or open normally."
                    : "This browser is unavailable. Right-click the bookmark and choose another browser.");
            var request = new ProcessStartInfo(path) { UseShellExecute = false };
            request.ArgumentList.Add(app ? "--app=" + address : address);
            return request;
        }
    }
}
