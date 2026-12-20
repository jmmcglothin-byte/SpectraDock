using System;
using System.IO;

namespace NexusDock.Services
{
    internal static class PredecessorIcon
    {
        // Coordinates in the 144-unit tile at 150%. Keep the silhouette as curves
        // so WPF can rasterize once at the actual monitor and dock scale.
        internal const string Emblem =
            "M72 11 C69 30 59 42 43 53 L51 52 L46 62 L65 42 L60 73 L72 87 L84 73 L79 42 L98 62 L93 52 L101 53 C85 42 75 30 72 11 Z " +
            "M72 33 L76 72 L72 78 L68 72 Z " +
            "M72 134 Q60 116 14 80 L15 70 L24 82 L30 82 L28 72 L35 77 L39 63 L45 63 L42 79 L50 76 L47 84 L57 91 L55 96 L72 109 L89 96 L87 91 L97 84 L94 76 L102 79 L99 63 L105 63 L109 77 L116 72 L114 82 L120 82 L129 70 L130 80 Q84 116 72 134 Z";

        internal static bool IsSteamLink(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "steam") return false;
            if (uri.Host != "rungameid" && uri.Host != "run" && uri.Host != "launch") return false;
            return uri.AbsolutePath == "/961200" || uri.AbsolutePath.StartsWith("/961200/", StringComparison.Ordinal);
        }

        internal static bool Matches(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.StartsWith("steam:", StringComparison.OrdinalIgnoreCase)) return IsSteamLink(path);
            var file = Path.GetFileName(path);
            if (file.Equals("Predecessor.exe", StringComparison.OrdinalIgnoreCase) ||
                file.Equals("PredecessorClient.exe", StringComparison.OrdinalIgnoreCase) ||
                file.Equals("PredecessorClient-Win64-Shipping.exe", StringComparison.OrdinalIgnoreCase) ||
                file.Equals("Predecessor.lnk", StringComparison.OrdinalIgnoreCase)) return true;
            if (!file.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\")) return false;
            try
            {
                if (new FileInfo(path).Length > 65536) return false;
                foreach (var line in File.ReadLines(path))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                        return IsSteamLink(line.Substring(4).Trim());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
            return false;
        }
    }
}
