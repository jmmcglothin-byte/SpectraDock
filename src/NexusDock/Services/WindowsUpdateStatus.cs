using System;
using System.Linq;

namespace NexusDock.Services;

internal sealed record WindowsPatch(string Id, string Title, string Description, bool Downloaded, bool IsDriver = false);

internal sealed record WindowsUpdateStatus(WindowsPatch[] Items, bool Restart, bool Online,
    DateTimeOffset Checked, bool Incomplete = false)
{
    internal WindowsUpdateStatus Category(bool drivers, bool includeRestart) =>
        this with { Items = Items.Where(i => i.IsDriver == drivers).ToArray(), Restart = Restart && includeRestart };

    public bool Pending => Restart || Items.Length > 0;
    public string Summary => Restart ? "Restart required" :
        Items.Length == 1 ? "1 update available" :
        Items.Length > 1 ? $"{Items.Length} updates available" :
        Incomplete ? "Update status unavailable" :
        Online ? "No pending updates found" : "No pending updates in local records";

    public string Badge => Restart ? "!" : Items.Length > 99 ? "99+" :
        Items.Length > 0 ? Items.Length.ToString() : Incomplete ? "?" : "";
    public string Signature => (Restart ? "restart|" : "") +
        string.Join("|", Items.Select(i => i.Id).OrderBy(id => id, StringComparer.Ordinal));

    public bool ShouldNotify(bool enabled, bool gaming, DateTimeOffset now,
        DateTimeOffset? reminder, string lastNotice) =>
        enabled && !gaming && Pending && (reminder.HasValue ? now >= reminder.Value : Signature != lastNotice);

    public bool HideIcon(bool onlyPending, bool editing, bool open, bool grouped) =>
        onlyPending && !Pending && !Incomplete && !editing && !open && grouped;
}
