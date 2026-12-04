using SkiaSharp;

namespace PKForge.Chrome;

public static partial class ColorThemes
{
    /// <summary>
    /// LCD: the 1989 handheld's pea-soup LCD, on its own four-shade ladder. Lightest
    /// #9BBC0F for panels, wells and cards; light #8BAC0F for the page, selection, banners,
    /// buttons, tabs and recessed rows; dark #306230 for shadows, glow and the radar fill;
    /// darkest #0F380F for ink, the title bar, rims, focus and key discs. Two in-betweens only
    /// where text needs them: #163E16 for labels and secondary text, #1E471E for chips under
    /// lightest captions.
    /// The A/B buttons' maroon only on the species tab. Flat (each gradient pair is one color),
    /// nothing lighter than the lightest shade. Its backdrop is an overworld drawn in exactly the
    /// four shades under the screen's ghosting dot matrix. A light theme (dark ink on lit cells).
    /// Every themed text color is at least 4.5:1 on the fills
    /// it sits on (lowest 4.61). The shared light signal shades are tuned for white and fall
    /// under 3:1 on these mid greens, so it brings its own: the same hues taken almost to black,
    /// at least 4.5:1 on the page #8BAC0F (lowest 4.52) and 5.4:1 on the panels #9BBC0F for the
    /// legality text and the gender signs; a deep bluish emerald for legal, so it never passes for
    /// the green ink. The shiny gold stops at 3.45:1 (4.13 on the panels): any deeper reads as
    /// black, and gold text built on it (Pksm.Signal) is deepened to 4.5 anyway.
    /// </summary>
    private static ColorTheme Lcd() => new()
    {
        Id = "lcd",
        Name = "LCD",
        Light = true,
        Backdrop = "lcd",
        Void = new SKColor(0x0F, 0x38, 0x0F),
        Deep = new SKColor(0x8B, 0xAC, 0x0F),
        Deck = new SKColor(0x8B, 0xAC, 0x0F),
        Grid = new SKColor(0x8B, 0xAC, 0x0F),
        Blue = new SKColor(0x8B, 0xAC, 0x0F),
        Cyan = new SKColor(0x0F, 0x38, 0x0F),
        Ink = new SKColor(0x0F, 0x38, 0x0F),
        InkSoft = new SKColor(0x16, 0x3E, 0x16),
        Bright = new SKColor(0x0F, 0x38, 0x0F),
        Well = new SKColor(0x9B, 0xBC, 0x0F),
        WellEdge = new SKColor(0x0F, 0x38, 0x0F),
        Frame = new SKColor(0x9B, 0xBC, 0x0F),
        FrameEdge = new SKColor(0x0F, 0x38, 0x0F),
        BannerTop = new SKColor(0x8B, 0xAC, 0x0F),
        BannerBottom = new SKColor(0x8B, 0xAC, 0x0F),
        PoolLight = new SKColor(0x9B, 0xBC, 0x0F),
        WallpaperMid = new SKColor(0x8B, 0xAC, 0x0F),
        WallpaperLight = new SKColor(0x9B, 0xBC, 0x0F),
        PointerRim = new SKColor(0x0F, 0x38, 0x0F),
        PointerPale = new SKColor(0x9B, 0xBC, 0x0F),
        Label = new SKColor(0x16, 0x3E, 0x16),
        Value = new SKColor(0x0F, 0x38, 0x0F),
        Rim = new SKColor(0x0F, 0x38, 0x0F),
        RimFill = new SKColor(0x8B, 0xAC, 0x0F),
        SubInk = new SKColor(0x16, 0x3E, 0x16),
        ChipInk = new SKColor(0x9B, 0xBC, 0x0F),
        ChipTop = new SKColor(0x1E, 0x47, 0x1E),
        ChipBottom = new SKColor(0x1E, 0x47, 0x1E),
        Band = new SKColor(0x8B, 0xAC, 0x0F),
        ToolFill = new SKColor(0x8B, 0xAC, 0x0F),
        ToolEdge = new SKColor(0x0F, 0x38, 0x0F),
        CategoryDark = new SKColor(0x1E, 0x47, 0x1E),
        PanelFill = new SKColor(0x9B, 0xBC, 0x0F),
        LabelColumn = new SKColor(0x8B, 0xAC, 0x0F),
        LabelInk = new SKColor(0x16, 0x3E, 0x16),
        ValueInk = new SKColor(0x0F, 0x38, 0x0F),
        CardFill = new SKColor(0x9B, 0xBC, 0x0F),
        CardRow = new SKColor(0x8B, 0xAC, 0x0F),
        SpeciesFill = new SKColor(0x6A, 0x1E, 0x46),
        SpeciesEdge = new SKColor(0x0F, 0x38, 0x0F),
        SpeciesInk = new SKColor(0x9B, 0xBC, 0x0F),
        NameFrame = new SKColor(0x9B, 0xBC, 0x0F),
        Shadow = new SKColor(0x30, 0x62, 0x30),
        TabTop = new SKColor(0x8B, 0xAC, 0x0F),
        TabBottom = new SKColor(0x8B, 0xAC, 0x0F),
        TabActiveTop = new SKColor(0x9B, 0xBC, 0x0F),
        TabActiveBottom = new SKColor(0x9B, 0xBC, 0x0F),
        TabIcon = new SKColor(0x0F, 0x38, 0x0F),
        GlowHigh = new SKColor(0x0F, 0x38, 0x0F),
        GlowMid = new SKColor(0x30, 0x62, 0x30),
        GlowLow = new SKColor(0x8B, 0xAC, 0x0F),
        RadarFill = new SKColor(0x30, 0x62, 0x30),
        RadarInk = new SKColor(0x0F, 0x38, 0x0F),
        DexNumber = new SKColor(0x16, 0x3E, 0x16),
        Silhouette = new SKColor(0x0F, 0x38, 0x0F),
        DexCard = new SKColor(0x9B, 0xBC, 0x0F),
        PartyGridTop = new SKColor(0x30, 0x62, 0x30),
        PartyRim = new SKColor(0x0F, 0x38, 0x0F),
        PartyRimDark = new SKColor(0x0F, 0x38, 0x0F),
        PartyBody = new SKColor(0x9B, 0xBC, 0x0F),
        PartyBand = new SKColor(0x8B, 0xAC, 0x0F),
        PartySelected = new SKColor(0x8B, 0xAC, 0x0F),
        PartySelectedBand = new SKColor(0x9B, 0xBC, 0x0F),
        PartyShadow = new SKColor(0x30, 0x62, 0x30),
        SignalLegal = new SKColor(0x00, 0x3D, 0x2A),   // 4.71 on the page, 5.64 on the panels
        SignalIllegal = new SKColor(0x74, 0x00, 0x00), // 4.59, 5.51
        SignalGold = new SKColor(0x64, 0x42, 0x00),    // 3.45, 4.13: the star, kept gold rather than black
        SignalFemale = new SKColor(0x68, 0x00, 0x60),  // 4.56, 5.46
        SignalMale = new SKColor(0x00, 0x20, 0xA8),    // 4.52, 5.41
    };
}
