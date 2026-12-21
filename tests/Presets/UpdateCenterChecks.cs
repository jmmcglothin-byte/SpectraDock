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
        SchedulingChecks();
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

        var uncertain = UpdateSummary.From(Array.Empty<string>(), false, true);
        Require(uncertain.Incomplete && uncertain.DockBadge(0) == "" && uncertain.DockBadge(1) == "•");
        Require(UpdateSummary.From(new[] { "app:one" }, false, true).DockBadge(2) == "1");
        Require(UpdateSummary.From(Array.Empty<string>(), true, true).DockBadge(0) == "!");
        foreach (bool storeMode in new[] { false, true })
        {
            const string emptyList = "No installed package found matching input criteria.";
            Require(PackageUpdates.Parse("\r -\r\u001b[0m" + emptyList, 0, storeMode).Problem == null);
            Require(PackageUpdates.Parse("No available upgrade found.\r\nNo newer package versions are available from the configured sources.", 0, storeMode).Problem == null);
            Require(PackageUpdates.Parse("Source failed\n" + emptyList, 0, storeMode).Problem != null);
            Require(PackageUpdates.Parse(emptyList, 1, storeMode).Problem != null);
            Require(PackageUpdates.Parse("", 0, storeMode).Problem != null);
        }
        Console.WriteLine("Incomplete source badge and empty WinGet response checks passed.");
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

    private static void SchedulingChecks()
    {
        var now = DateTimeOffset.UtcNow;
        var app = new PackageOffer("Demo", "Example.Demo", "1", "2");
        var jobs = new[] { app };
        var next = new[] { app with { Available = "3" } };
        var plans = new DeferredUpdates();
        Require(plans.Ready(jobs, now, true, false, true).Length == 0);
        plans.Schedule(jobs, false);
        Require(plans.Ready(jobs, now, false, false, true).Length == 0);
        Require(plans.Ready(jobs, now, true, false, true).Single() == app);
        Require(plans.Ready(next, now, true, false, true).Length == 0);
        Require(plans.Ready(jobs, now, true, true, true).Length == 0);
        Require(plans.Ready(jobs, now, true, false, false).Length == 0);
        plans.Schedule(jobs, true);
        Require(plans.Ready(jobs, now, true, false, true).Length == 0);
        plans.GameEnded(now);
        Require(plans.Ready(jobs, now.AddSeconds(119), false, false, true).Length == 0);
        Require(plans.Ready(jobs, now.AddMinutes(2), false, false, true).Single() == app);
        plans.GameStarted();
        Require(plans.Ready(jobs, now.AddMinutes(5), true, false, true).Length == 0);
        plans.Cancel();
        plans.Automatic.Add(app.Id);
        Require(plans.Ready(jobs, now, true, false, true).Single() == app);
        var other = new PackageOffer("Second", "Example.Second", "1", "2");
        plans.Automatic.Add(other.Id);
        plans.StopRemaining(new[] { app, other }, 0);
        Require(plans.Ready(new[] { app, other }, now, true, false, true).Single() == app);
        Require(plans.Automatic.Count == 2);
        plans.Attempted.Add(app.Key);
        Require(plans.Ready(jobs, now, true, false, true).Length == 0);
        Require(plans.Ready(next, now, true, false, true).Single() == next[0]);
        plans.Reset();
        Require(plans.Ready(next, now, true, false, true).Length == 0);
        var history = new CenterActivity();
        Require(history.Next == null);
        for (int i = 0; i < 65; i++) history.Add("Apps", i.ToString(), now);
        history.Add("Apps", "64", now);
        Require(history.Unread == 60 && history.Items.Last().Message == "5");
        history.Items[0].SnoozedUntil = now.AddHours(1);
        Require(history.Next == now.AddHours(1) && history.Unread == 59 && history.Wake(now) == 0);
        Require(history.Wake(now.AddHours(1)) == 1 && history.Next == null);
        history.Dismiss(history.Items[0]);
        Require(history.Unread == 59);
        history.Clear();
        Require(history.Unread == 0);
        var pending = UpdateSummary.From(new[] { "app:one" }, false, false);
        history.Add("Install", "Updated", now);
        history.Add("Downloads", "Later", now);
        history.Items[0].SnoozedUntil = now.AddHours(1);
        history.Add("Applications", "One available", now);
        history.ClearMessages(pending);
        Require(history.MessageCount == 1 && history.Items.Count == 2 && history.Items.Last().Archived);
        Require(history.Unread == 0 && history.Badge(pending) == "" && pending.Count == 1);
        Require(history.Wake(now.AddHours(1)) == 1 && history.Badge(pending) == "•");
        history.ClearMessages(pending);
        Require(history.Badge(UpdateSummary.From(new[] { "app:two" }, false, false)) == "1");
        var restart = UpdateSummary.From(new[] { "app:two" }, true, false);
        history.ClearMessages(restart);
        Require(history.Badge(restart) == "!");
        history.Clear();
        Require(history.Badge(pending) == "1");
        Console.WriteLine("Clear messages, badge reset, snoozes and install history checks passed.");
        Console.WriteLine("Idle, Game Mode, version consent, session permissions and notification history checks passed.");
    }
}
