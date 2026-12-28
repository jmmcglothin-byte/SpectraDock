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

    internal static bool Excluded(string names, string process) =>
        (names ?? "").Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(n => n.Equals(process, StringComparison.OrdinalIgnoreCase) ||
                      n.Equals(process + ".exe", StringComparison.OrdinalIgnoreCase));
}
