using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusDock.Services;

internal sealed record UpdateSummary(int Count, bool Restart, bool Incomplete, string Signature)
{
    internal static UpdateSummary From(IEnumerable<string> ids, bool restart, bool incomplete)
    {
        var keys = ids.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        return new(keys.Length, restart, incomplete, (restart ? "restart|" : "") + string.Join("|", keys));
    }

    internal bool Pending => Count > 0 || Restart;
    internal string Badge => Restart ? "!" : Count > 99 ? "99+" : Count > 0 ? Count.ToString() : "";
    internal string DockBadge(int unread) => Pending ? Badge : unread > 0 ? "•" : "";
    internal string Label => Restart ? "Restart required" : Count == 1 ? "1 update available" :
        Count > 0 ? $"{Count} updates available" : Incomplete ? "Some checks unavailable" : "No pending updates reported";
    internal bool ShouldNotify(bool enabled, bool gaming, DateTimeOffset now, DateTimeOffset? reminder, string last) =>
        enabled && !gaming && Pending && (reminder.HasValue ? now >= reminder.Value : last != Signature);
    internal static int Hours(int hours) => hours is 6 or 12 or 24 ? hours : 6;
}
