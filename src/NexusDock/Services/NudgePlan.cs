using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace NexusDock.Services;

internal static class NudgePlan
{
    // A nearest valid translation touches an obstacle edge on each displaced axis.
    // Physical screen coordinates can be negative on secondary monitors.
    internal static Rectangle Place(Rectangle original, Rectangle work, IReadOnlyList<Rectangle> obstacles)
    {
        if (!obstacles.Any(original.IntersectsWith)) return original;
        var xs = new HashSet<int> { original.X };
        var ys = new HashSet<int> { original.Y };
        foreach (var r in obstacles)
        {
            xs.Add(r.Left - original.Width);
            xs.Add(r.Right);
            ys.Add(r.Top - original.Height);
            ys.Add(r.Bottom);
        }
        var best = original;
        long distance = long.MaxValue;
        foreach (int x in xs)
        foreach (int y in ys)
        {
            long dx = x - original.X, dy = y - original.Y;
            long d = dx * dx + dy * dy;
            if (d >= distance) continue;
            var candidate = new Rectangle(x, y, original.Width, original.Height);
            if (!work.Contains(candidate) || obstacles.Any(candidate.IntersectsWith)) continue;
            best = candidate;
            distance = d;
        }
        return best;
    }

    /// <summary>
    /// The smallest change that clears every obstacle: slide the window (Place), or trim the edges that overlap,
    /// whichever moves less. A window barely touching a panel gets a few pixels trimmed instead of being thrown
    /// across the screen; a window snapped to a screen edge is trimmed rather than pushed off its snap.
    /// </summary>
    internal static Rectangle Resolve(Rectangle original, Rectangle work, IReadOnlyList<Rectangle> obstacles)
    {
        if (!obstacles.Any(original.IntersectsWith)) return original;
        var moved = Place(original, work, obstacles);
        double moveCost = moved == original || obstacles.Any(moved.IntersectsWith)
            ? double.MaxValue
            : Math.Sqrt(Math.Pow(moved.X - original.X, 2) + Math.Pow(moved.Y - original.Y, 2));
        var trimmed = Trim(original, obstacles, out double trimCost);
        bool snapped = original.Left - work.Left <= 2 || work.Right - original.Right <= 2 ||
                       original.Top - work.Top <= 2 || work.Bottom - original.Bottom <= 2;
        if (trimCost < moveCost || (snapped && trimCost <= moveCost)) return trimmed;
        return moveCost == double.MaxValue ? original : moved;
    }

    private const int MinWidth = 240, MinHeight = 160;

    /// <summary>Cuts each overlapping obstacle off the window's nearest side. trimCost is MaxValue if it can't.</summary>
    internal static Rectangle Trim(Rectangle original, IReadOnlyList<Rectangle> obstacles, out double trimCost)
    {
        var r = original;
        trimCost = 0;
        for (int pass = 0; pass < obstacles.Count * 2 + 2; pass++)
        {
            var hit = obstacles.FirstOrDefault(r.IntersectsWith);
            if (hit.IsEmpty) return r;
            Rectangle best = Rectangle.Empty;
            int bestCut = int.MaxValue;
            void Try(Rectangle c, int cut)
            {
                if (cut > 0 && cut < bestCut && c.Width >= MinWidth && c.Height >= MinHeight) { best = c; bestCut = cut; }
            }
            Try(Rectangle.FromLTRB(hit.Right, r.Top, r.Right, r.Bottom), hit.Right - r.Left);   // cut the left side
            Try(Rectangle.FromLTRB(r.Left, r.Top, hit.Left, r.Bottom), r.Right - hit.Left);     // cut the right side
            Try(Rectangle.FromLTRB(r.Left, hit.Bottom, r.Right, r.Bottom), hit.Bottom - r.Top); // cut the top
            Try(Rectangle.FromLTRB(r.Left, r.Top, r.Right, hit.Top), r.Bottom - hit.Top);       // cut the bottom
            if (bestCut == int.MaxValue) break;
            r = best;
            trimCost += bestCut;
        }
        trimCost = double.MaxValue;
        return original;
    }

    internal static bool Excluded(string names, string process) =>
        (names ?? "").Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(n => n.Equals(process, StringComparison.OrdinalIgnoreCase) ||
                      n.Equals(process + ".exe", StringComparison.OrdinalIgnoreCase));
}
