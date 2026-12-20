using NexusDock.Models;
using NexusDock.Services;

internal static class UpdateCenterChecks
{
    // No actual system changes, network traffic or dependency on a runner's patches.
    internal sealed class Agent
    {
        public bool RebootRequired { get; set; }
        public bool Online { get; set; }
        public string ClientApplicationID { get; set; }
        public Agent CreateUpdateSearcher() => this;
        public int ResultCode { get; set; } = 2;
        public List<object> Updates { get; } = new();
        public Agent Search(string query)
        {
            if (query != "IsInstalled=0 and IsHidden=0") throw new Exception(query);
            return this;
        }
    }

    private static void Require(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression("value")] string test = "")
    {
        if (!value) throw new Exception("Update Center check failed: " + test);
    }

    internal static void Run()
    {
        var agent = new Agent();
        object Factory(string name) => name is "Microsoft.Update.Session" or "Microsoft.Update.SystemInfo"
            ? agent : throw new Exception(name);
        var now = DateTimeOffset.UtcNow;
        var clear = WindowsUpdateReader.Read(false, Factory);
        Require(!agent.Online && !clear.Incomplete && !clear.Pending && clear.Badge == "");
        Require(clear.HideIcon(true, false, false, true));
        Require(!clear.HideIcon(true, true, false, true) && !clear.HideIcon(true, false, true, true));
        Require(!clear.HideIcon(true, false, false, false));
        agent.Updates.Add(new { Type=1, Title="A", Description="First", Identity=new { UpdateID="a" }, IsDownloaded=true });
        agent.Updates.Add(new { Type=2, DriverManufacturer="Vendor", DriverModel="Adapter", DriverVerDate=DateTime.Today, Title="B", Description="Second", Identity=new { UpdateID="b" }, IsDownloaded=false });
        var available = WindowsUpdateReader.Read(true, Factory);
        Require(agent.Online && available.Badge == "2" && available.Items[0].Downloaded && !available.Incomplete);
        Require(available.Category(false, true).Items.Single().Title == "A");
        var driver = available.Category(true, false).Items.Single();
        Require(driver.Title == "B" && driver.Description.Contains("Adapter"));
        Require(available.ShouldNotify(true, false, now, null, null));
        Require(!available.ShouldNotify(true, true, now, null, null));
        Require(!available.ShouldNotify(false, false, now, null, null));
        Require(!available.ShouldNotify(true, false, now, now.AddHours(1), null));
        Require(available.ShouldNotify(true, false, now, now, available.Signature));
        agent.Updates.Reverse();
        Require(!WindowsUpdateReader.Read(false, Factory).ShouldNotify(true, false, now, null, available.Signature));
        agent.RebootRequired = true;
        agent.Updates.Clear();
        var reboot = WindowsUpdateReader.Read(false, Factory);
        Require(reboot.Badge == "!" && reboot.Pending && reboot.ShouldNotify(true, false, now, null, available.Signature));
        agent.ResultCode = 3;
        agent.RebootRequired = false;
        var partial = WindowsUpdateReader.Read(false, Factory);
        Require(partial.Incomplete && partial.Badge == "?" && !partial.HideIcon(true, false, false, true));
        var unavailable = WindowsUpdateReader.Read(false, _ => throw new UnauthorizedAccessException());
        Require(unavailable.Incomplete && !unavailable.Pending && !unavailable.ShouldNotify(true, false, now, null, null));

        var combined = UpdateSummary.From(new[] { "windows:a", "dock:127", "windows:a" }, false, false);
        Require(combined.Badge == "2" && combined.Pending);
        Require(!combined.ShouldNotify(true, true, now, null, null));
        Require(!combined.ShouldNotify(true, false, now, now.AddHours(1), null));
        Require(combined.ShouldNotify(true, false, now, now, combined.Signature));
        Require(UpdateSummary.From(new[] { "dock:127" }, true, false).Badge == "!");
        Require(UpdateSummary.Hours(0) == 6 && UpdateSummary.Hours(12) == 12);
        const string sample = """
            Name                    Id                         Version Available Source
            ---------------------------------------------------------------------------
            Visual Studio Code      Microsoft.VisualStudioCode 1.85.0  1.86.1    winget
            Firefox                 Mozilla.Firefox            123.0   124.0
            Truncated               Vendor.Ap…                 1       2
            SpectraDock             Vendor.SpectraDock         1       2
            4 upgrades available.
            """;
        var apps = PackageUpdates.Parse(sample, 0);
        Require(apps.Items.Length == 2 && apps.Problem != null);
        var eligible = PackageUpdates.Eligible(apps.Items, new[] { "mozilla.firefox" });
        Require(eligible.Length == 1 && eligible.Single().Name == "Visual Studio Code");
        var args = PackageUpdates.UpgradeArguments(eligible.Single());
        Require(args.SequenceEqual(new[] { "upgrade", "--source", "winget", "--id", "Microsoft.VisualStudioCode",
            "--exact", "--version", "1.86.1", "--disable-interactivity" }));
        Require(PackageUpdates.Parse("source error", 1).Problem != null);
        Require(PackageUpdates.Parse("no updates", unchecked((int)0x8A150014)).Problem == null);
        Require(PackageUpdates.Parse("unexpected format", 0).Problem != null);
        Require(PackageUpdates.Parse(sample + "\nFirefox Beta    Mozilla.Firefox   120   123", 0).Items.Length == 1);
        try
        {
            PackageUpdates.UpgradeArguments(new PackageOffer("Bad", "--all", "1", "2"));
            throw new Exception("Invalid package accepted");
        }
        catch (ArgumentException) { }
        Console.WriteLine("WinGet parsing, exclusions, scoped version arguments and ambiguity checks passed.");
        var attempts = new List<string>();
        PackageUpdates.RunApproved(apps.Items, _ => attempts.Count == 0, async offer =>
        {
            await Task.Yield();
            attempts.Add(offer.Id);
        }).GetAwaiter().GetResult();
        Require(attempts.SequenceEqual(new[] { "Microsoft.VisualStudioCode" }));
        PackageUpdates.RunApproved(apps.Items, _ => false, _ => throw new Exception("Blocked job ran")).GetAwaiter().GetResult();
        Console.WriteLine("Sequential approval queue and stop-before-next checks passed.");
        var store = PackageUpdates.Parse("Name Id Version Available Source\n----------------------------\nTest app 9WZDNCRFHVJL 1.0 2.0 msstore", 0, true);
        Require(store.Items.Single().Id == "9WZDNCRFHVJL");
        Require(PackageUpdates.Parse("Name Id Version Available\n----------------------------\nTest Driver Seller.Driver 1.2 1.3", 0).Items.Length == 0);
        Require(PackageUpdates.Parse(sample, 0, true).Items.Length == 0);
        Require(reboot.Category(true, true).Restart && !reboot.Category(true, false).Restart);
        Console.WriteLine("Store results, source isolation, driver category and metadata checks passed.");
        var settings = Settings.CreateDefault();
        SettingsStore.NormalizeLayout(settings);
        Require(settings.Panels.Single().Modules.Count(m => m == ModuleIds.Updates) == 1);
        var old = DockPreset.Capture(settings);
        old.Layout.Panels.Single().Modules.Remove(ModuleIds.Updates);
        var upgraded = DockPreset.Parse(old.Encode());
        Require(upgraded.Layout.HiddenModules.Contains(ModuleIds.Updates));
        settings.Panels.Single().Modules.Remove(ModuleIds.Updates);
        settings.Panels.Add(new PanelLayout { Modules = new() { ModuleIds.Updates } });
        settings.WindowsUpdateReminder = now;
        var preset = DockPreset.Capture(settings);
        Require(!preset.Encode().Contains("WindowsUpdateReminder"));
        Require(preset.Layout.Panels.Last().Modules.Single() == ModuleIds.Updates);
        Console.WriteLine("Windows Update Center checks passed for cached and online reads, notices, restart, errors, reminders and layout migration.");
    }
}
