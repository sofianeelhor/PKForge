using SkiaSharp;

namespace PKForge.Chrome;

public static partial class ColorThemes
{
    /// <summary>
    /// Blaze: the flame-decal handhelds and skate gear of the early 2000s. A black-red shell,
    /// oxblood structure, warm cream ink, flame-orange focus and flame-yellow edges, and its own
    /// backdrop: hot-rod flame tongues licking up from the floor and a tribal curl in each upper
    /// corner, tooled a step above the shell. Every text color
    /// is at least 4.5:1 on the fills it sits on, the legality colors included (red on the
    /// selection fill: 4.7). Focus stays orange, never the shiny mark's gold.
    /// </summary>
    private static ColorTheme Blaze() => new()
    {
        Id = "blaze",
        Name = "Blaze",
        Backdrop = "blaze",
        Void = new SKColor(0x12, 0x09, 0x09),
        Deep = new SKColor(0x1A, 0x0E, 0x0D),
        Deck = new SKColor(0x23, 0x12, 0x11),
        Grid = new SKColor(0x4A, 0x1C, 0x19),
        Blue = new SKColor(0x9C, 0x2A, 0x1C),
        Cyan = new SKColor(0xFF, 0x9A, 0x2E),
        Ink = new SKColor(0xFF, 0xF1, 0xDE),
        InkSoft = new SKColor(0xE6, 0xBC, 0x9C),
        Bright = new SKColor(0xFF, 0xF8, 0xEC),
        Well = new SKColor(0x1D, 0x0F, 0x0E),
        WellEdge = new SKColor(0x54, 0x22, 0x20),
        Frame = new SKColor(0x23, 0x12, 0x11),
        FrameEdge = new SKColor(0xD8, 0x68, 0x2C),
        BannerTop = new SKColor(0xC9, 0x62, 0x1F),
        BannerBottom = new SKColor(0x8A, 0x24, 0x16),
        PoolLight = new SKColor(0xFF, 0xC2, 0x5C),
        WallpaperMid = new SKColor(0x3A, 0x19, 0x16),
        WallpaperLight = new SKColor(0x5C, 0x26, 0x20),
        PointerRim = new SKColor(0x16, 0x0A, 0x09),
        PointerPale = new SKColor(0xFF, 0xE9, 0xC8),
        Label = new SKColor(0xF2, 0xA4, 0x72),
        Value = new SKColor(0xFF, 0xE6, 0xCC),
        Rim = new SKColor(0xF0, 0x8C, 0x3A),
        RimFill = new SKColor(0x4A, 0x16, 0x12),
        SubInk = new SKColor(0xDC, 0xA8, 0x8A),
        ChipInk = new SKColor(0xFF, 0xF1, 0xDE),
        ChipTop = new SKColor(0xA8, 0x36, 0x1C),
        ChipBottom = new SKColor(0x7A, 0x22, 0x14),
        Band = new SKColor(0x17, 0x0B, 0x0A),
        ToolFill = new SKColor(0x6E, 0x22, 0x16),
        ToolEdge = new SKColor(0xE2, 0x7C, 0x3A),
        CategoryDark = new SKColor(0x4A, 0x1A, 0x14),
        PanelFill = new SKColor(0x1D, 0x0F, 0x0E),
        LabelColumn = new SKColor(0x15, 0x0A, 0x09),
        LabelInk = new SKColor(0xF0, 0xAA, 0x7C),
        ValueInk = new SKColor(0xFF, 0xE2, 0xC2),
        CardFill = new SKColor(0x19, 0x0C, 0x0B),
        CardRow = new SKColor(0x2E, 0x15, 0x13),
        SpeciesFill = new SKColor(0x8E, 0x24, 0x16),
        SpeciesEdge = new SKColor(0xFF, 0xB4, 0x3C),
        SpeciesInk = new SKColor(0xFF, 0xF1, 0xDE),
        NameFrame = new SKColor(0x23, 0x12, 0x11),
        Shadow = new SKColor(0x0A, 0x05, 0x05),
        TabTop = new SKColor(0x40, 0x1A, 0x16),
        TabBottom = new SKColor(0x2C, 0x12, 0x10),
        TabActiveTop = new SKColor(0xB8, 0x48, 0x1E),
        TabActiveBottom = new SKColor(0x86, 0x28, 0x16),
        TabIcon = new SKColor(0xFF, 0xF1, 0xDE),
        GlowHigh = new SKColor(0xFF, 0xB2, 0x5A),
        GlowMid = new SKColor(0xD2, 0x62, 0x2A),
        GlowLow = new SKColor(0x6E, 0x22, 0x16),
        RadarFill = new SKColor(0xE0, 0x7A, 0x34),
        RadarInk = new SKColor(0xFF, 0xF1, 0xDE),
        DexNumber = new SKColor(0xF2, 0xB4, 0x8A),
        Silhouette = new SKColor(0x0E, 0x07, 0x06),
        DexCard = new SKColor(0x19, 0x0C, 0x0B),
        PartyGridTop = new SKColor(0x0E, 0x07, 0x06),
        PartyRim = new SKColor(0xFF, 0x9A, 0x2E),
        PartyRimDark = new SKColor(0x14, 0x08, 0x08),
        PartyBody = new SKColor(0x34, 0x14, 0x11),
        PartyBand = new SKColor(0x44, 0x19, 0x1A),
        PartySelected = new SKColor(0x4F, 0x1C, 0x17),
        PartySelectedBand = new SKColor(0x64, 0x26, 0x1C),
        PartyShadow = new SKColor(0x0A, 0x05, 0x05),
    };
}
