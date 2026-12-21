using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NexusDock.Services;

internal sealed record PackageOffer(string Name, string Id, string Current, string Available)
{
    internal string Key => Id + "@" + Available;
}

internal sealed record PackageSnapshot(PackageOffer[] Items, string Problem = null)
{
    public DateTimeOffset Checked { get; } = DateTimeOffset.Now;
    public static PackageSnapshot Failed(string reason) => new(Array.Empty<PackageOffer>(), reason);
}

// The WinGet CLI ships with App Installer. Run it directly, without a shell, elevation
// or agreement switches. Only install the exact package and version the user saw.
internal static class PackageUpdates
{
    private static readonly Regex StoreId = new(@"^[A-Za-z0-9]{12,14}\z");
    private static readonly Regex Identifier = new(@"^[A-Za-z0-9][A-Za-z0-9_+\-]*(?:\.[A-Za-z0-9_+\-]+)+\z");
    private static readonly Regex Version = new(@"^[a-zA-Z0-9][a-zA-Z0-9._+\-]*\z");
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]");
    private static bool Valid(string id, string version) => Identifier.IsMatch(id) &&
        !id.EndsWith("...") && Version.IsMatch(version) && !version.EndsWith("...");

    internal static PackageSnapshot Parse(string output, int exit, bool store = false)
    {
        if (exit == unchecked((int)0x8A150014)) return new(Array.Empty<PackageOffer>());
        if (exit != 0) return PackageSnapshot.Failed($"WinGet couldn't check this source (0x{exit:X8}). Open App Installer or review its source agreements.");
        var lines = Ansi.Replace(output, "").Replace('\r','\n').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        int separator = Array.FindIndex(lines, l => Regex.IsMatch(l.Trim(), "^-{8,}$"));
        if (separator < 1)
        {
            // A successful empty list can be a message instead of a table. Never infer
            // success from blank, unknown or mixed error output.
            var messages = lines.Select(l => l.Trim().TrimStart('\uFEFF').Trim())
                .Where(l => l.Length > 0 && !Regex.IsMatch(l, @"^[-/\\|]+$")).ToArray();
            if (messages.Length > 0 && messages.All(l => l is
                "No installed package found matching input criteria." or
                "No package found matching input criteria." or
                "No available upgrade found." or
                "No applicable upgrade found." or
                "No newer package versions are available from the configured sources."))
                return new(Array.Empty<PackageOffer>());
            return PackageSnapshot.Failed("WinGet returned no readable update list. Refresh to try again.");
        }
        var offers = new List<PackageOffer>();
        bool incomplete = false;
        // Parse from the right, irrespective of localized headers, padding and multi-word names.
        foreach (string raw in lines.Skip(separator + 1))
        {
            var fields = Regex.Split(raw.Trim(), @"\s+");
            int end = fields.Length;
            if (fields[^1].Equals(store ? "msstore" : "winget", StringComparison.OrdinalIgnoreCase)) end--;
            if (end < 4) continue;
            string id = fields[end-3], current = fields[end-2], available = fields[end-1];
            if (!(store ? StoreId.IsMatch(id) && Version.IsMatch(available) : Valid(id, available)) || !Version.IsMatch(current))
            {
                if (raw.Contains('…') || raw.Contains("...") || raw.Contains("  ")) incomplete = true;
                continue;
            }
            string name = string.Join(" ", fields.Take(end-3));
            if (id.Contains("SpectraDock", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("SpectraDock", StringComparison.OrdinalIgnoreCase)) continue;
            // Keep driver and firmware installers out of application batches.
            if (!store && Regex.IsMatch(id + " " + name, @"driver|firmware|\bBIOS\b", RegexOptions.IgnoreCase))
            { incomplete = true; continue; }
            offers.Add(new(name, id, current, available));
        }
        var groups = offers.GroupBy(o => o.Id, StringComparer.OrdinalIgnoreCase).ToList();
        incomplete |= groups.Any(g => g.Count() > 1);
        return new(groups.Where(g => g.Count() == 1).Select(g => g.First()).ToArray(),
            incomplete ? "Some entries were incomplete, ambiguous or hardware-related and were left out." : null);
    }

    internal static string[] UpgradeArguments(PackageOffer offer)
    {
        if (!Valid(offer.Id, offer.Available)) throw new ArgumentException("Invalid WinGet item.");
        return new[] { "upgrade", "--source", "winget", "--id", offer.Id, "--exact",
            "--version", offer.Available, "--disable-interactivity" };
    }

    internal static PackageOffer[] Eligible(IEnumerable<PackageOffer> offers, IEnumerable<string> ignored) =>
        offers.Where(o => !ignored.Contains(o.Id, StringComparer.OrdinalIgnoreCase)).ToArray();

    private static async Task<(int Code, string Output)> Run(string[] args, bool query)
    {
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8, RedirectStandardInput = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("WinGet did not start.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource();
        if (query) timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            throw new TimeoutException("WinGet check timed out.");
        }
        await Task.WhenAll(output, errors).ConfigureAwait(false);
        return (process.ExitCode, output.Result);
    }

    internal static Task<PackageSnapshot> Check() => CheckSource(false);
    internal static Task<PackageSnapshot> CheckStore() => CheckSource(true);

    private static async Task<PackageSnapshot> CheckSource(bool store)
    {
        try
        {
            var result = await Run(new[] { "list", "--upgrade-available", "--source", store ? "msstore" : "winget", "--disable-interactivity" }, true).ConfigureAwait(false);
            return Parse(result.Output, result.Code, store);
        }
        catch (TimeoutException ex) { return PackageSnapshot.Failed(ex.Message); }
        catch (Exception ex)
        {
            Log.Error("WinGet scan", ex);
            return PackageSnapshot.Failed("WinGet is unavailable. Check App Installer and the winget.exe alias.");
        }
    }

    internal static async Task<string> Details(PackageOffer offer)
    {
        if (!Valid(offer.Id, offer.Available)) throw new ArgumentException("Invalid WinGet item.");
        var result = await Run(new[] { "show", "--source", "winget", "--id", offer.Id, "--exact",
            "--version", offer.Available, "--disable-interactivity" }, true).ConfigureAwait(false);
        if (result.Code != 0) return "WinGet couldn't load package details.";
        return Ansi.Replace(result.Output, "").Trim();
    }

    internal static async Task RunApproved(PackageOffer[] approved, Func<PackageOffer, bool> stillAllowed,
        Func<PackageOffer, Task> run)
    {
        foreach (var item in approved)
        {
            if (!stillAllowed(item)) break;
            await run(item);
        }
    }

    internal static async Task<int> Upgrade(PackageOffer offer)
    {
        var result = await Run(UpgradeArguments(offer), false).ConfigureAwait(false);
        return result.Code;
    }
}
