using PKForge.Domain.Achievements;
using SkiaSharp;

namespace PKForge.Chrome;

public static partial class ColorThemes
{
    /// <summary>
    /// Gengar, by Mistery: a Gengar grinning out of the dark behind the home screen, the boxes
    /// and the Bank, and its palette for the whole UI. Deep purple panels on the scene's night
    /// (#342749), purple rims, lilac ink and icons, pink-magenta secondary text, the eyes' red on
    /// the species tab's edge. Unlocked by having a Gengar.
    /// Where the design's colours could not keep text at 4.5:1, they moved (the
    /// selection fill a step deeper than its #6939B3 so the pink lines read on it, the pink a step
    /// paler than its #E865F1 for the same reason, the void a step darker than its title bar so
    /// outlines and drops still show). Every text colour is at least 4.5:1 on the fills it sits on,
    /// the legality colours included.
    /// </summary>
    private static ColorTheme Gengar() => new()
    {
        Id = "gengar",
        Name = "Gengar",
        Backdrop = "gengar",
        BackdropSky = new SKColor(0x34, 0x27, 0x49),
        RewardKey = AchievementRewards.Theme("gengar"),
        // The shared red and pink, a step paler: 4.5:1 on the selection fill too.
        SignalIllegal = new SKColor(0xF4, 0x92, 0x92),
        SignalFemale = new SKColor(0xF3, 0x91, 0xAC),
        // His icons are lilac, not white.
        IconInk = new SKColor(0xD5, 0xBC, 0xEC),
        Void = new SKColor(0x2A, 0x1E, 0x3F),
        Deep = new SKColor(0x2B, 0x1E, 0x40),
        Deck = new SKColor(0x38, 0x25, 0x55),
        Grid = new SKColor(0x50, 0x2C, 0x8A),
        Blue = new SKColor(0x59, 0x35, 0x91),
        Cyan = new SKColor(0xC7, 0xA3, 0xE5),
        Ink = new SKColor(0xE4, 0xD2, 0xF4),
        InkSoft = new SKColor(0xED, 0x87, 0xF4),
        Bright = new SKColor(0xEE, 0xE2, 0xFA),
        Well = new SKColor(0x2B, 0x1E, 0x40),
        WellEdge = new SKColor(0x69, 0x39, 0xB3),
        Frame = new SKColor(0x38, 0x25, 0x55),
        FrameEdge = new SKColor(0x69, 0x39, 0xB3),
        BannerTop = new SKColor(0x7A, 0x4A, 0xC4),
        BannerBottom = new SKColor(0x59, 0x35, 0x91),
        PoolLight = new SKColor(0xE8, 0x65, 0xF1),
        WallpaperMid = new SKColor(0x3E, 0x29, 0x62),
        WallpaperLight = new SKColor(0x59, 0x35, 0x91),
        PointerRim = new SKColor(0x2A, 0x1E, 0x3F),
        PointerPale = new SKColor(0xF6, 0xEC, 0xFF),
        Label = new SKColor(0xC7, 0xA3, 0xE5),
        Value = new SKColor(0xF7, 0xEE, 0xFF),
        Rim = new SKColor(0xB4, 0x95, 0xDC),
        RimFill = new SKColor(0x4B, 0x2D, 0x7B),
        SubInk = new SKColor(0xC7, 0xA3, 0xE5),
        ChipInk = new SKColor(0xFF, 0xFF, 0xFF),
        ChipTop = new SKColor(0x69, 0x39, 0xB3),
        ChipBottom = new SKColor(0x59, 0x35, 0x91),
        Band = new SKColor(0x30, 0x22, 0x4A),
        ToolFill = new SKColor(0x4B, 0x2D, 0x7B),
        ToolEdge = new SKColor(0xB4, 0x95, 0xDC),
        CategoryDark = new SKColor(0x4B, 0x2D, 0x7B),
        PanelFill = new SKColor(0x2B, 0x1E, 0x40),
        LabelColumn = new SKColor(0x24, 0x19, 0x36),
        LabelInk = new SKColor(0xC7, 0xA3, 0xE5),
        ValueInk = new SKColor(0xF7, 0xC8, 0xFA),
        CardFill = new SKColor(0x2B, 0x1E, 0x40),
        CardRow = new SKColor(0x3A, 0x28, 0x5A),
        SpeciesFill = new SKColor(0x59, 0x35, 0x91),
        SpeciesEdge = new SKColor(0xF3, 0x34, 0x49),
        SpeciesInk = new SKColor(0xFF, 0xFF, 0xFF),
        NameFrame = new SKColor(0x38, 0x25, 0x55),
        Shadow = new SKColor(0x14, 0x0D, 0x20),
        TabTop = new SKColor(0x4B, 0x2D, 0x7B),
        TabBottom = new SKColor(0x38, 0x25, 0x55),
        TabActiveTop = new SKColor(0x9C, 0x45, 0xB8),
        TabActiveBottom = new SKColor(0x74, 0x36, 0x9C),
        TabIcon = new SKColor(0xF7, 0xEE, 0xFF),
        GlowHigh = new SKColor(0xC7, 0xA3, 0xE5),
        GlowMid = new SKColor(0x7A, 0x4A, 0xC4),
        GlowLow = new SKColor(0x4B, 0x2D, 0x7B),
        RadarFill = new SKColor(0x69, 0x39, 0xB3),
        RadarInk = new SKColor(0xFF, 0xFF, 0xFF),
        DexNumber = new SKColor(0xED, 0x87, 0xF4),
        Silhouette = new SKColor(0x1A, 0x12, 0x28),
        DexCard = new SKColor(0x2B, 0x1E, 0x40),
        PartyGridTop = new SKColor(0x2A, 0x1E, 0x3F),
        PartyRim = new SKColor(0xB4, 0x95, 0xDC),
        PartyRimDark = new SKColor(0x1A, 0x12, 0x28),
        PartyBody = new SKColor(0x4B, 0x2D, 0x7B),
        PartyBand = new SKColor(0x59, 0x35, 0x91),
        PartySelected = new SKColor(0x69, 0x39, 0xB3),
        PartySelectedBand = new SKColor(0x7A, 0x4A, 0xC4),
        PartyShadow = new SKColor(0x14, 0x0D, 0x20),
    };

    /// <summary>
    /// Shiny Mega Gengar, by Mistery: the grey shiny Mega Gengar in white line art behind the home
    /// screen, the boxes and the Bank, and its light palette: grey panels on the scene's mid grey
    /// (#787878), pale pink rims and selection, black ink and icons, red accents. A light theme.
    /// Unlocked by having a shiny Gengar holding a Gengarite.
    /// Where the design's colours could not hold the role system's rules they moved:
    /// the title bar stays dark (a light theme's void carries pale ink, and black on its #797979
    /// would be the only dark-on-mid bar in the app), and the design's bright red text (#FF1212, 2.4:1 on
    /// the grey panels) is deepened to a dark red that reads at 4.5:1. The key discs are black
    /// like the icons and the cursor rim, where the design has them red: one role holds all three.
    /// </summary>
    private static ColorTheme GengarShinyMega() => new()
    {
        Id = "gengar-shiny-mega",
        Name = "Shiny Mega Gengar",
        Light = true,
        Backdrop = "gengar_shiny_mega",
        BackdropSky = new SKColor(0x78, 0x78, 0x78),
        RewardKey = AchievementRewards.Theme("gengar-shiny-mega"),
        // The shared light shades are tuned for white: on these greys they go a step deeper, the
        // same hues, at 4.5:1 on the panels, the wells, the bands and the pink selection.
        SignalLegal = new SKColor(0x12, 0x57, 0x2E),
        SignalIllegal = new SKColor(0x93, 0x1D, 0x1D),
        SignalGold = new SKColor(0x67, 0x46, 0x00),
        SignalMale = new SKColor(0x12, 0x4F, 0x7B),
        SignalFemale = new SKColor(0x8B, 0x24, 0x44),
        Void = new SKColor(0x2A, 0x2A, 0x2A),
        Deep = new SKColor(0xBC, 0xBC, 0xBC),
        Deck = new SKColor(0xCC, 0xCC, 0xCC),
        Grid = new SKColor(0xFF, 0xDE, 0xDE),
        Blue = new SKColor(0xF4, 0xC4, 0xC6),
        Cyan = new SKColor(0x12, 0x12, 0x12),
        Ink = new SKColor(0x0C, 0x0C, 0x0C),
        InkSoft = new SKColor(0x9C, 0x00, 0x0F),
        Bright = new SKColor(0x0C, 0x0C, 0x0C),
        Well = new SKColor(0xDA, 0xDA, 0xDA),
        WellEdge = new SKColor(0x2A, 0x2A, 0x2A),
        Frame = new SKColor(0xCC, 0xCC, 0xCC),
        FrameEdge = new SKColor(0xFF, 0xDE, 0xDE),
        BannerTop = new SKColor(0xFF, 0xDE, 0xDE),
        BannerBottom = new SKColor(0xF4, 0xC4, 0xC6),
        PoolLight = new SKColor(0xFF, 0xDE, 0xDE),
        WallpaperMid = new SKColor(0xB4, 0xB4, 0xB4),
        WallpaperLight = new SKColor(0xD2, 0xD2, 0xD2),
        PointerRim = new SKColor(0x12, 0x12, 0x12),
        PointerPale = new SKColor(0xFF, 0xFF, 0xFF),
        Label = new SKColor(0x3C, 0x3C, 0x3C),
        Value = new SKColor(0x0C, 0x0C, 0x0C),
        Rim = new SKColor(0x2A, 0x2A, 0x2A),
        RimFill = new SKColor(0xFF, 0xDE, 0xDE),
        SubInk = new SKColor(0x3C, 0x3C, 0x3C),
        ChipInk = new SKColor(0x0C, 0x0C, 0x0C),
        ChipTop = new SKColor(0xFF, 0xDE, 0xDE),
        ChipBottom = new SKColor(0xF4, 0xC4, 0xC6),
        Band = new SKColor(0xD6, 0xD6, 0xD6),
        ToolFill = new SKColor(0xD6, 0xD6, 0xD6),
        ToolEdge = new SKColor(0x2A, 0x2A, 0x2A),
        CategoryDark = new SKColor(0x3C, 0x3C, 0x3C),
        PanelFill = new SKColor(0xE2, 0xE2, 0xE2),
        LabelColumn = new SKColor(0xD2, 0xD2, 0xD2),
        LabelInk = new SKColor(0x3C, 0x3C, 0x3C),
        ValueInk = new SKColor(0x0C, 0x0C, 0x0C),
        CardFill = new SKColor(0xE2, 0xE2, 0xE2),
        CardRow = new SKColor(0xD6, 0xD6, 0xD6),
        SpeciesFill = new SKColor(0x2A, 0x2A, 0x2A),
        SpeciesEdge = new SKColor(0xF3, 0x34, 0x49),
        SpeciesInk = new SKColor(0xFF, 0xFF, 0xFF),
        NameFrame = new SKColor(0xCC, 0xCC, 0xCC),
        Shadow = new SKColor(0xF0, 0xE4, 0xE4),
        TabTop = new SKColor(0xBC, 0xBC, 0xBC),
        TabBottom = new SKColor(0xB0, 0xB0, 0xB0),
        TabActiveTop = new SKColor(0xFF, 0xDE, 0xDE),
        TabActiveBottom = new SKColor(0xF4, 0xC4, 0xC6),
        TabIcon = new SKColor(0x0C, 0x0C, 0x0C),
        GlowHigh = new SKColor(0xF4, 0x9A, 0xA2),
        GlowMid = new SKColor(0xD8, 0x5C, 0x6A),
        GlowLow = new SKColor(0xFF, 0xDE, 0xDE),
        RadarFill = new SKColor(0xF4, 0xC4, 0xC6),
        RadarInk = new SKColor(0x0C, 0x0C, 0x0C),
        DexNumber = new SKColor(0x9C, 0x00, 0x0F),
        Silhouette = new SKColor(0x2A, 0x2A, 0x2A),
        DexCard = new SKColor(0xE2, 0xE2, 0xE2),
        PartyGridTop = new SKColor(0xB4, 0xB4, 0xB4),
        PartyRim = new SKColor(0x12, 0x12, 0x12),
        PartyRimDark = new SKColor(0x9C, 0x9C, 0x9C),
        PartyBody = new SKColor(0xE2, 0xE2, 0xE2),
        PartyBand = new SKColor(0xD6, 0xD6, 0xD6),
        PartySelected = new SKColor(0xFF, 0xDE, 0xDE),
        PartySelectedBand = new SKColor(0xF4, 0xC4, 0xC6),
        PartyShadow = new SKColor(0x9C, 0x9C, 0x9C),
    };
}
