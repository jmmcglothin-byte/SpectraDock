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
    /// When no move clears the dock (a tall snapped window beside a side dock, say), keep the window where it is
    /// and trim it back to the dock's edge, the way the classic taskbar's work area does.
    /// edge: 0 left, 1 top, 2 right, 3 bottom (the screen edge the dock sits on).
    /// </summary>
    internal static Rectangle Fit(Rectangle original, Rectangle work, Rectangle dock, uint edge)
    {
        int left = work.Left, top = work.Top, right = work.Right, bottom = work.Bottom;
        switch (edge)
        {
            case 0: left = Math.Max(left, dock.Right); break;
            case 1: top = Math.Max(top, dock.Bottom); break;
            case 2: right = Math.Min(right, dock.Left); break;
            default: bottom = Math.Min(bottom, dock.Top); break;
        }
        int w = Math.Min(original.Width, right - left), h = Math.Min(original.Height, bottom - top);
        if (w < 200 || h < 150) return original; // the room left is too small to be useful
        int x = Math.Clamp(original.X, left, right - w), y = Math.Clamp(original.Y, top, bottom - h);
        return new Rectangle(x, y, w, h);
    }

    internal static bool Excluded(string names, string process) =>
        (names ?? "").Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(n => n.Equals(process, StringComparison.OrdinalIgnoreCase) ||
                      n.Equals(process + ".exe", StringComparison.OrdinalIgnoreCase));
}
