using SkiaSharp;

namespace PKForge.Chrome;

public static partial class ColorThemes
{
    /// <summary>
    /// Vice: a calm Miami dusk. Deep violet decks, plum structure, cream ink, cool cyan focus,
    /// periwinkle rims, hot pink only on the species tab's edge, and its own backdrop: muted
    /// stepped dusk bands, a pale moon low on the horizon, a faint skyline and a few palms.
    /// Every text color is at least 4.5:1 on the fills it sits
    /// on, the legality colors included (red on the selection fill: 4.1).
    /// </summary>
    private static ColorTheme Vice() => new()
    {
        Id = "vice",
        Name = "Vice",
        Backdrop = "vice",
        Void = new SKColor(0x14, 0x0A, 0x22),
        Deep = new SKColor(0x1F, 0x0F, 0x36),
        Deck = new SKColor(0x2B, 0x17, 0x47),
        Grid = new SKColor(0x45, 0x20, 0x6A),
        Blue = new SKColor(0x7E, 0x3A, 0x8E),
        Cyan = new SKColor(0x5F, 0xE1, 0xE8),
        Ink = new SKColor(0xFF, 0xF1, 0xE2),
        InkSoft = new SKColor(0xD7, 0xB9, 0xEA),
        Bright = new SKColor(0xFF, 0xF8, 0xF0),
        Well = new SKColor(0x24, 0x12, 0x3E),
        WellEdge = new SKColor(0x4A, 0x28, 0x76),
        Frame = new SKColor(0x2B, 0x17, 0x47),
        FrameEdge = new SKColor(0x7C, 0x62, 0xC8),
        BannerTop = new SKColor(0x8F, 0x7B, 0xD6),
        BannerBottom = new SKColor(0x4F, 0x3A, 0x9E),
        PoolLight = new SKColor(0x7F, 0xEA, 0xF0),
        WallpaperMid = new SKColor(0x3B, 0x1F, 0x5C),
        WallpaperLight = new SKColor(0x5C, 0x34, 0x86),
        PointerRim = new SKColor(0x17, 0x0A, 0x28),
        PointerPale = new SKColor(0xD4, 0xFA, 0xFF),
        Label = new SKColor(0xB7, 0x93, 0xE6),
        Value = new SKColor(0xFF, 0xE4, 0xEE),
        Rim = new SKColor(0x9C, 0x8C, 0xF0),
        RimFill = new SKColor(0x3A, 0x16, 0x52),
        SubInk = new SKColor(0xB3, 0x9A, 0xD8),
        ChipInk = new SKColor(0xFF, 0xF1, 0xE2),
        ChipTop = new SKColor(0x6A, 0x32, 0x96),
        ChipBottom = new SKColor(0x4A, 0x22, 0x74),
        Band = new SKColor(0x19, 0x0C, 0x2E),
        ToolFill = new SKColor(0x5A, 0x2E, 0x8E),
        ToolEdge = new SKColor(0x96, 0x82, 0xDE),
        CategoryDark = new SKColor(0x3F, 0x21, 0x70),
        PanelFill = new SKColor(0x24, 0x12, 0x3E),
        LabelColumn = new SKColor(0x1A, 0x0C, 0x2F),
        LabelInk = new SKColor(0xC3, 0xA2, 0xEE),
        ValueInk = new SKColor(0xFF, 0xD9, 0xC2),
        CardFill = new SKColor(0x1C, 0x0E, 0x33),
        CardRow = new SKColor(0x2E, 0x1A, 0x4C),
        SpeciesFill = new SKColor(0x7E, 0x3A, 0x8E),
        SpeciesEdge = new SKColor(0xFF, 0x4F, 0xA3),
        SpeciesInk = new SKColor(0xFF, 0xF1, 0xE2),
        NameFrame = new SKColor(0x2B, 0x17, 0x47),
        Shadow = new SKColor(0x0C, 0x05, 0x16),
        TabTop = new SKColor(0x4A, 0x26, 0x72),
        TabBottom = new SKColor(0x33, 0x18, 0x4F),
        TabActiveTop = new SKColor(0xB0, 0x60, 0x8A),
        TabActiveBottom = new SKColor(0x74, 0x35, 0x7E),
        TabIcon = new SKColor(0xFF, 0xF1, 0xE2),
        GlowHigh = new SKColor(0xB7, 0x9A, 0xE6),
        GlowMid = new SKColor(0x7C, 0x56, 0xB8),
        GlowLow = new SKColor(0x4A, 0x26, 0x72),
        RadarFill = new SKColor(0xB8, 0x7A, 0xC8),
        RadarInk = new SKColor(0xFF, 0xF1, 0xE2),
        DexNumber = new SKColor(0xC9, 0xA9, 0xF0),
        Silhouette = new SKColor(0x12, 0x08, 0x22),
        DexCard = new SKColor(0x1C, 0x0E, 0x33),
        PartyGridTop = new SKColor(0x10, 0x07, 0x20),
        PartyRim = new SKColor(0x5F, 0xE1, 0xE8),
        PartyRimDark = new SKColor(0x15, 0x0A, 0x26),
        PartyBody = new SKColor(0x4A, 0x26, 0x72),
        PartyBand = new SKColor(0x5C, 0x30, 0x88),
        PartySelected = new SKColor(0x6E, 0x34, 0x96),
        PartySelectedBand = new SKColor(0x7E, 0x40, 0xA6),
        PartyShadow = new SKColor(0x0E, 0x06, 0x19),
    };
}
