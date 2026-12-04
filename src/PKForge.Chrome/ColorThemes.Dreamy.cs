using SkiaSharp;

namespace PKForge.Chrome;

public static partial class ColorThemes
{
    /// <summary>
    /// Dreamy: a soft pink dusk. Deep berry decks, plum structure, blush-cream ink, cotton-candy
    /// pink rims, banners and tabs, a pale sky-blue focus, and its own backdrop: stepped
    /// berry-to-rose bands, a few pixel sparkles and a calm sea of pastel clouds along the bottom.
    /// Every text color is at least 4.5:1 on the fills it sits
    /// on, the legality colors included (red on the selection fill: 4.6).
    /// </summary>
    private static ColorTheme Dreamy() => new()
    {
        Id = "dreamy",
        Name = "Dreamy",
        Backdrop = "dreamy",
        Void = new SKColor(0x1E, 0x0A, 0x18),
        Deep = new SKColor(0x2C, 0x0F, 0x24),
        Deck = new SKColor(0x3A, 0x15, 0x30),
        Grid = new SKColor(0x4C, 0x17, 0x3D),
        Blue = new SKColor(0xA9, 0x4A, 0x7E),
        Cyan = new SKColor(0xA6, 0xE3, 0xF5),
        Ink = new SKColor(0xFF, 0xF2, 0xF6),
        InkSoft = new SKColor(0xF2, 0xBC, 0xD6),
        Bright = new SKColor(0xFF, 0xFA, 0xFC),
        Well = new SKColor(0x2E, 0x10, 0x28),
        WellEdge = new SKColor(0x6A, 0x2A, 0x58),
        Frame = new SKColor(0x3A, 0x15, 0x30),
        FrameEdge = new SKColor(0xE5, 0x8D, 0xB8),
        BannerTop = new SKColor(0xD0, 0x70, 0xA2),
        BannerBottom = new SKColor(0xA2, 0x3E, 0x74),
        PoolLight = new SKColor(0xBD, 0xEB, 0xFA),
        WallpaperMid = new SKColor(0x4A, 0x1A, 0x3E),
        WallpaperLight = new SKColor(0x6E, 0x2A, 0x5C),
        PointerRim = new SKColor(0x22, 0x09, 0x1C),
        PointerPale = new SKColor(0xFF, 0xE0, 0xEE),
        Label = new SKColor(0xE7, 0x9A, 0xC2),
        Value = new SKColor(0xFF, 0xE6, 0xF0),
        Rim = new SKColor(0xF2, 0x9C, 0xC6),
        RimFill = new SKColor(0x4E, 0x18, 0x40),
        SubInk = new SKColor(0xD9, 0xA3, 0xC4),
        ChipInk = new SKColor(0xFF, 0xF2, 0xF6),
        ChipTop = new SKColor(0x8A, 0x34, 0x70),
        ChipBottom = new SKColor(0x6A, 0x25, 0x58),
        Band = new SKColor(0x25, 0x0C, 0x20),
        ToolFill = new SKColor(0x7E, 0x2F, 0x68),
        ToolEdge = new SKColor(0xEB, 0xA0, 0xC8),
        CategoryDark = new SKColor(0x5C, 0x20, 0x50),
        PanelFill = new SKColor(0x2E, 0x10, 0x28),
        LabelColumn = new SKColor(0x23, 0x0B, 0x1E),
        LabelInk = new SKColor(0xEA, 0xA6, 0xCB),
        ValueInk = new SKColor(0xFF, 0xE0, 0xC8),
        CardFill = new SKColor(0x28, 0x0D, 0x22),
        CardRow = new SKColor(0x3E, 0x17, 0x36),
        SpeciesFill = new SKColor(0xA9, 0x4A, 0x7E),
        SpeciesEdge = new SKColor(0xFF, 0xC4, 0xE0),
        SpeciesInk = new SKColor(0xFF, 0xF2, 0xF6),
        NameFrame = new SKColor(0x3A, 0x15, 0x30),
        Shadow = new SKColor(0x14, 0x06, 0x0F),
        TabTop = new SKColor(0x5E, 0x22, 0x50),
        TabBottom = new SKColor(0x44, 0x18, 0x3A),
        TabActiveTop = new SKColor(0xC9, 0x67, 0x9B),
        TabActiveBottom = new SKColor(0x8E, 0x34, 0x70),
        TabIcon = new SKColor(0xFF, 0xF2, 0xF6),
        GlowHigh = new SKColor(0xF2, 0xA6, 0xCC),
        GlowMid = new SKColor(0xC2, 0x63, 0x9A),
        GlowLow = new SKColor(0x6E, 0x2A, 0x5C),
        RadarFill = new SKColor(0xE5, 0x8D, 0xB8),
        RadarInk = new SKColor(0xFF, 0xF2, 0xF6),
        DexNumber = new SKColor(0xEA, 0xA6, 0xCB),
        Silhouette = new SKColor(0x1A, 0x08, 0x15),
        DexCard = new SKColor(0x28, 0x0D, 0x22),
        PartyGridTop = new SKColor(0x1A, 0x08, 0x15),
        PartyRim = new SKColor(0xF5, 0xB3, 0xD3),
        PartyRimDark = new SKColor(0x22, 0x09, 0x1C),
        PartyBody = new SKColor(0x6A, 0x25, 0x58),
        PartyBand = new SKColor(0x7E, 0x2F, 0x68),
        PartySelected = new SKColor(0x8E, 0x38, 0x78),
        PartySelectedBand = new SKColor(0xA0, 0x44, 0x86),
        PartyShadow = new SKColor(0x12, 0x05, 0x0D),
    };
}
