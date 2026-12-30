using System.Windows.Media;

namespace NexusDock.Models
{
    /// <summary>
    /// The fixed design values of the four modern surfaces. Spatial is see-through glass over the Windows acrylic
    /// backdrop; Neumorphic is one soft, opaque surface whose depth comes only from a light shadow (top left) and a
    /// dark shadow (bottom right). User sliders never change these, so each surface always looks as designed.
    /// </summary>
    internal sealed class SurfacePalette
    {
        public bool Soft { get; private init; }
        public bool LightMode { get; private init; }

        /// <summary>The surface color. The dock paints it at <see cref="DockAlpha"/> over the acrylic backdrop.</summary>
        public Color Base { get; private init; }
        public byte DockAlpha { get; private init; }
        /// <summary>Pop-outs have no system blur behind them, so glass needs more body there to stay readable.</summary>
        public byte PopupAlpha { get; private init; }
        public Color PopupTop { get; private init; }
        public Color PopupBottom { get; private init; }

        public Color Head { get; private init; }
        public Color Text { get; private init; }
        public Color Mute { get; private init; }

        public Color CardTop { get; private init; }
        public Color CardBottom { get; private init; }
        public Color CardEdge { get; private init; }
        public Color Hover { get; private init; }
        public Color Selected { get; private init; }
        public Color Line { get; private init; }
        /// <summary>The 1px rim around the dock, panels and pop-outs.</summary>
        public Color Rim { get; private init; }

        public Color ShadowDark { get; private init; }
        public Color ShadowLight { get; private init; }

        public Color GaugeCore { get; private init; }
        public Color GaugeTrack { get; private init; }
        public Color GaugeText { get; private init; }

        private static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

        public static SurfacePalette For(string style) => style switch
        {
            "Spatial Light" => new SurfacePalette
            {
                LightMode = true,
                Base = C(0xFFF3F6FB), DockAlpha = 0x8C, PopupAlpha = 0xD8,
                PopupTop = C(0xFFF8FAFD), PopupBottom = C(0xFFE9EEF6),
                Head = C(0xFF121A2B), Text = C(0xFF28334A), Mute = C(0xFF48546B),
                CardTop = C(0x0F1B2436), CardBottom = C(0x1C1B2436), CardEdge = C(0x2E1B2436), // a faint gray wash and fine line: white cards vanished on white glass
                Hover = C(0xF2FFFFFF), Selected = C(0x332763DE), Line = C(0x1F1B2436), Rim = C(0xD9FFFFFF),
                GaugeCore = C(0xFFF4F7FB), GaugeTrack = C(0x331B2436), GaugeText = C(0xFF121A2B)
            },
            "Neumorphic Dark" => new SurfacePalette
            {
                Soft = true,
                Base = C(0xFF262C39), DockAlpha = 0xFF, PopupAlpha = 0xFF,
                PopupTop = C(0xFF2A303E), PopupBottom = C(0xFF222835),
                Head = C(0xFFF3F6FC), Text = C(0xFFD8DEEA), Mute = C(0xFFA3AFC5),
                CardTop = C(0xFF2F3746), CardBottom = C(0xFF252B38), CardEdge = C(0x0AFFFFFF),
                Hover = C(0xFF343D4F), Selected = C(0xFF222835), Line = C(0xFF384155), Rim = C(0x0FFFFFFF),
                ShadowDark = C(0xFF151922), ShadowLight = C(0xFF384153),
                GaugeCore = C(0xFF2A313F), GaugeTrack = C(0xFF384155), GaugeText = C(0xFFF3F6FC)
            },
            "Neumorphic Light" => new SurfacePalette
            {
                Soft = true, LightMode = true,
                Base = C(0xFFE1EAF7), DockAlpha = 0xFF, PopupAlpha = 0xFF,
                PopupTop = C(0xFFE8F0FC), PopupBottom = C(0xFFD9E5F7),
                Head = C(0xFF16223F), Text = C(0xFF2A3858), Mute = C(0xFF51617F),
                CardTop = C(0xFFEFF5FE), CardBottom = C(0xFFDFE9F8), CardEdge = C(0xB0FFFFFF),
                Hover = C(0xFFEEF4FD), Selected = C(0xFFD3DFF1), Line = C(0xFFCBD9EE), Rim = C(0xB0FFFFFF),
                ShadowDark = C(0xFFADC0DE), ShadowLight = C(0xFFFFFFFF),
                GaugeCore = C(0xFFE7EFFB), GaugeTrack = C(0xFFCBD9EE), GaugeText = C(0xFF16223F)
            },
            _ => new SurfacePalette // Spatial Dark
            {
                Base = C(0xFF0C1019), DockAlpha = 0x70, PopupAlpha = 0xDC,
                PopupTop = C(0xFF1A2232), PopupBottom = C(0xFF0C1019),
                Head = C(0xFFFFFFFF), Text = C(0xFFE6EAF2), Mute = C(0xFFBEC7D6),
                CardTop = C(0x24FFFFFF), CardBottom = C(0x10FFFFFF), CardEdge = C(0x2EFFFFFF),
                Hover = C(0x33FFFFFF), Selected = C(0x403D7BF0), Line = C(0x1CFFFFFF), Rim = C(0x33FFFFFF),
                GaugeCore = C(0xCC1A1F2A), GaugeTrack = C(0x38FFFFFF), GaugeText = C(0xFFFFFFFF)
            }
        };
    }
}
