using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusDock.Services;

internal sealed record DockNotice(string Category, string Message, DateTimeOffset Time)
{
    public DateTimeOffset? SnoozedUntil { get; set; }
    public bool Seen { get; set; }
    public bool Archived { get; set; }
}

internal sealed class CenterActivity
{
    private readonly List<DockNotice> _items = new();
    internal IReadOnlyList<DockNotice> Items => _items;
    internal void Add(string category, string text, DateTimeOffset now)
    {
        if (_items.Count > 0 && _items[0].Category == category && _items[0].Message == text &&
            now - _items[0].Time < TimeSpan.FromMinutes(1)) return;
        _items.Insert(0, new(category, text, now));
        if (_items.Count > 60) _items.RemoveAt(60);
    }
    internal void Dismiss(DockNotice item) => _items.Remove(item);
    private string _acknowledged;
    internal int MessageCount => _items.Count(n => !n.Archived);
    internal void ClearMessages(UpdateSummary current)
    {
        _items.RemoveAll(n => n.SnoozedUntil == null && n.Category != "Install");
        foreach (var item in _items.Where(n => n.SnoozedUntil == null))
            item.Archived = item.Seen = true;
        _acknowledged = current.Count > 0 ? current.Signature : null;
    }
    internal string Badge(UpdateSummary current)
    {
        if (_acknowledged != current.Signature) _acknowledged = null;
        if (_acknowledged == null || current.Restart) return current.DockBadge(Unread);
        return Unread > 0 ? "•" : "";
    }
    internal void Clear() { _items.Clear(); _acknowledged = null; }
    internal DateTimeOffset? Next => _items.Min(n => n.SnoozedUntil);
    internal int Unread => _items.Count(n => !n.Seen && n.SnoozedUntil == null);
    internal int Wake(DateTimeOffset now)
    {
        int count = 0;
        foreach (var item in _items.Where(i => i.SnoozedUntil <= now))
        {
            item.SnoozedUntil = null;
            item.Seen = false;
            count++;
        }
        return count;
    }
}

// Permissions live in memory only. Importing a layout cannot authorize an installer.
internal sealed class DeferredUpdates
{
    internal readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase);
    internal readonly HashSet<string> Attempted = new(StringComparer.OrdinalIgnoreCase);
    internal PackageOffer[] Approved { get; private set; } = Array.Empty<PackageOffer>();
    internal bool AfterGame { get; private set; }
    internal DateTimeOffset? Earliest { get; private set; }
    internal void Schedule(PackageOffer[] jobs, bool afterGame)
    {
        Approved = jobs.ToArray();
        AfterGame = afterGame;
        Earliest = null;
    }
    internal void GameStarted() { if (AfterGame) Earliest = null; }
    internal void GameEnded(DateTimeOffset now) { if (AfterGame) Earliest = now.AddMinutes(2); }
    internal void Cancel() => Schedule(Array.Empty<PackageOffer>(), false);
    internal void StopRemaining(PackageOffer[] jobs, int current)
    {
        foreach (var item in jobs.Skip(current + 1)) Attempted.Add(item.Key);
    }
    internal void Reset() { Cancel(); Automatic.Clear(); Attempted.Clear(); }
    internal PackageOffer[] Ready(PackageOffer[] eligible, DateTimeOffset now, bool idle, bool gaming, bool networkAllowed)
    {
        if (gaming || !networkAllowed) return Array.Empty<PackageOffer>();
        if (Approved.Length > 0)
            return (AfterGame ? Earliest <= now : idle) ? Approved.Intersect(eligible).ToArray() : Array.Empty<PackageOffer>();
        return idle ? eligible.Where(x => Automatic.Contains(x.Id) && !Attempted.Contains(x.Key)).ToArray() : Array.Empty<PackageOffer>();
    }
}
