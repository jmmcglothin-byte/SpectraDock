using System;
using System.IO;

namespace NexusDock.Services
{
    internal static class PredecessorIcon
    {
        // Never substitute or retrace this artwork. The original is also the
        // fallback if a user-selected replacement is missing.
        internal static bool PreserveOriginal(string path, Func<string, string> resolveTarget)
        {
            if (Matches(path)) return true;
            return path?.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true &&
                Matches(resolveTarget(path));
        }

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
                file.Equals("Predecessor.url", StringComparison.OrdinalIgnoreCase) ||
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
