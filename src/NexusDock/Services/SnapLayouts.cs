using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace NexusDock.Services;

/// <summary>
/// SpectraDock's own snap layouts (shown when a window is dragged to the top of a screen). Zones are fractions of
/// the free area beside the dock, so a snapped window lands flush with the dock and never needs nudging.
/// </summary>
internal static class SnapLayouts
{
    /// <summary>Each layout: its zones as (x, y, width, height) fractions of a landscape area.</summary>
    internal static readonly (double X, double Y, double W, double H)[][] All =
    {
        new[] { (0d, 0d, .5d, 1d), (.5, 0d, .5, 1d) },                                        // halves
        new[] { (0d, 0d, 2 / 3d, 1d), (2 / 3d, 0d, 1 / 3d, 1d) },                             // two thirds + third
        new[] { (0d, 0d, 1 / 3d, 1d), (1 / 3d, 0d, 1 / 3d, 1d), (2 / 3d, 0d, 1 / 3d, 1d) },   // thirds
        new[] { (0d, 0d, .25, 1d), (.25, 0d, .5, 1d), (.75, 0d, .25, 1d) },                   // wide center
        new[] { (0d, 0d, .5, 1d), (.5, 0d, .5, .5), (.5, .5, .5, .5) },                       // split right: tall left, two stacked right
        new[] { (0d, 0d, .5, .5), (0d, .5, .5, .5), (.5, 0d, .5, 1d) },                       // split left: two stacked left, tall right
        new[] { (0d, 0d, .5, .5), (.5, 0d, .5, .5), (0d, .5, .5, .5), (.5, .5, .5, .5) },     // quarters
    };

    /// <summary>A zone in pixels. Portrait screens use the same layouts turned on their side (columns become rows).
    /// Edges are rounded so neighbouring zones meet exactly, with no gap or overlap.</summary>
    internal static Rectangle Zone(Rectangle area, int layout, int zone)
    {
        var f = All[layout][zone];
        bool portrait = area.Height > area.Width;
        double x = portrait ? f.Y : f.X, y = portrait ? f.X : f.Y, w = portrait ? f.H : f.W, h = portrait ? f.W : f.H;
        int left = area.Left + (int)Math.Round(area.Width * x), right = area.Left + (int)Math.Round(area.Width * (x + w));
        int top = area.Top + (int)Math.Round(area.Height * y), bottom = area.Top + (int)Math.Round(area.Height * (y + h));
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>A zone with a small gap between neighbouring windows (half on each side of a shared edge, none at the
    /// area's own edges), so window borders and shadows never overlap.</summary>
    internal static Rectangle Zone(Rectangle area, int layout, int zone, int gap)
    {
        var r = Zone(area, layout, zone);
        if (gap <= 0) return r;
        int a = gap / 2, b = gap - a;
        int left = r.Left > area.Left ? r.Left + b : r.Left, right = r.Right < area.Right ? r.Right - a : r.Right;
        int top = r.Top > area.Top ? r.Top + b : r.Top, bottom = r.Bottom < area.Bottom ? r.Bottom - a : r.Bottom;
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>Cuts floating panels that sit along an edge of the area (like bottom module bars) off it, so zones
    /// end above them instead of under them.</summary>
    internal static Rectangle AvoidPanels(Rectangle area, IEnumerable<Rectangle> panels, int gap, int reach = 120)
    {
        int left = area.Left, top = area.Top, right = area.Right, bottom = area.Bottom;
        foreach (var p in panels)
        {
            if (p.IsEmpty || !p.IntersectsWith(area)) continue;
            if (area.Bottom - p.Top <= reach && p.Top > area.Top + area.Height / 2) bottom = Math.Min(bottom, p.Top - gap);
            else if (p.Bottom - area.Top <= reach && p.Bottom < area.Top + area.Height / 2) top = Math.Max(top, p.Bottom + gap);
            else if (area.Right - p.Left <= reach && p.Left > area.Left + area.Width / 2) right = Math.Min(right, p.Left - gap);
            else if (p.Right - area.Left <= reach && p.Right < area.Left + area.Width / 2) left = Math.Max(left, p.Right + gap);
        }
        return right - left < 400 || bottom - top < 300 ? area : Rectangle.FromLTRB(left, top, right, bottom);
    }

    /// <summary>Where a window that can't shrink to its zone (a minimum size) should go: kept against the zone's
    /// edges that touch the area's edges, so it spills toward the middle rather than off screen.</summary>
    internal static Rectangle FitOversize(Rectangle zone, Rectangle area, Size actual)
    {
        int x = zone.Left, y = zone.Top;
        if (actual.Width > zone.Width && zone.Right >= area.Right) x = zone.Right - actual.Width;
        if (actual.Height > zone.Height && zone.Bottom >= area.Bottom) y = zone.Bottom - actual.Height;
        x = Math.Max(area.Left, Math.Min(x, area.Right - actual.Width));
        y = Math.Max(area.Top, Math.Min(y, area.Bottom - actual.Height));
        return new Rectangle(x, y, actual.Width, actual.Height);
    }

    /// <summary>The free area for zones: the monitor's work area with the dock's side cut off (plus the clearance),
    /// so zones sit beside the dock the way Windows' snap slots sit beside the taskbar.
    /// edge: 0 left, 1 top, 2 right, 3 bottom. An empty dock means nothing to cut (Reserved Space already did).</summary>
    internal static Rectangle FreeArea(Rectangle work, Rectangle dock, uint edge, int gap)
    {
        if (dock.IsEmpty || !dock.IntersectsWith(work)) return work;
        int left = work.Left, top = work.Top, right = work.Right, bottom = work.Bottom;
        switch (edge)
        {
            case 0: left = Math.Max(left, dock.Right + gap); break;
            case 1: top = Math.Max(top, dock.Bottom + gap); break;
            case 2: right = Math.Min(right, dock.Left - gap); break;
            default: bottom = Math.Min(bottom, dock.Top - gap); break;
        }
        return right - left < 400 || bottom - top < 300 ? work : Rectangle.FromLTRB(left, top, right, bottom);
    }
}
