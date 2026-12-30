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
