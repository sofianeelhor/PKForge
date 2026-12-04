using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// The PKForge design tokens: the PKSM language rebuilt inside the new logo's dark
/// pixel-console world. Navy grid fields, layered cobalt panels, cyan focus light, the red
/// triangle cursor. One system:
/// - housing is the logo's dark grid field;
/// - panels and cards are layered navy with cobalt edges;
/// - the ONE accent family comes directly from the PKForge logo (navy, cobalt, cyan);
/// - red is reserved for cursors/destructive, gold only ever marks a shiny mon;
/// - per-screen worlds (storage wallpaper, summary blue, dex cyan, gift plum, bag navy)
///   stay recognizable while sharing the same dark chrome and pale ink.
/// The chrome colors read the current <see cref="ColorTheme"/>; the reserved signals, the
/// summary page accents, the gift world and the box wallpapers (indexed by stored Bank data)
/// keep their values in every theme.
/// </summary>
public static class Pksm
{
    private static ColorTheme T => ColorTheme.Current;

    // ---- Raw brand colors (the logo's opaque colors, in the current theme) ----
    public static SKColor LogoVoid => T.Void;
    public static SKColor LogoDeep => T.Deep;
    public static SKColor LogoDeck => T.Deck;
    public static SKColor LogoGrid => T.Grid;
    public static SKColor LogoBlue => T.Blue;
    public static SKColor LogoCyan => T.Cyan;

    // ---- Housing (the logo's pixel-grid field) ----
    public static SKColor Housing => T.Deck;
    public static SKColor HousingLine => T.Grid;

    // ---- Panels ----
    public static SKColor Paper => T.Deck;
    public static SKColor PaperShade => T.Deep;
    public static SKColor PaperEdge => T.Grid;
    public static SKColor PaperEdgeDeep => T.Cyan;

    // ---- The logo accent family ----
    public static SKColor HeaderBlue => T.Grid;
    public static SKColor ButtonBlue => T.Blue;
    public static SKColor ButtonBlueDeep => T.Void;

    // ---- Selection ----
    public static SKColor SelectFill => T.Grid;
    public static SKColor SelectBorder => T.Cyan;
    public static SKColor SelectInk => T.Ink;

    // ---- Ink ----
    public static SKColor Ink => T.Ink;
    public static SKColor InkSoft => T.InkSoft;

    // ---- Icon set ----
    public static SKColor IndigoLight => T.Blue;
    public static SKColor Indigo => T.Cyan;
    public static SKColor IndigoInk => T.Ink;

    // ---- Worlds (per-screen, from the games) ----
    public static SKColor SummaryBg => T.Deep;
    public static SKColor DexCyan => T.Blue;
    public static SKColor StorageMenuBlue => T.Grid;
    public static SKColor StorageMenuBlueDeep => T.Void;

    // ---- Bag (inventory navy) ----
    public static SKColor BagNavy => T.Deck;
    public static SKColor BagNavyDeep => T.Void;
    public static SKColor BagCyan => T.Blue;
    public static SKColor BagCyanEdge => T.Cyan;

    // ---- Summary page accents (XY/ORAS summary colours): each page's identity, fixed ----
    public static readonly SKColor BandInfo = new(0xB0, 0x4E, 0x5C);      // Info rose
    public static readonly SKColor BandStats = new(0x2E, 0x72, 0xC2);     // Stats blue
    public static readonly SKColor BandMoves = new(0xB8, 0x74, 0x34);     // Moves amber
    public static readonly SKColor BandOrigin = new(0x26, 0x86, 0x88);    // Origin teal
    public static readonly SKColor BandLegal = new(0x38, 0x8A, 0x58);     // Legality green
    public static readonly SKColor RibbonGold = new(0xE2, 0xB6, 0x4A);

    // ---- Events (mystery-gift pink): the gift world keeps its own colors in every theme, as a
    // pale pink world on a light theme ----
    public static SKColor GiftPink => T.Light ? new(0xF4, 0xE6, 0xEF) : new(0x45, 0x24, 0x46);
    public static SKColor GiftPinkLight => T.Light ? new(0xE3, 0xBC, 0xD3) : new(0x8E, 0x45, 0x70);
    public static readonly SKColor GiftRed = new(0xE5, 0x68, 0x86);

    // ---- Reserved signals: the same hue in every theme, a deeper shade on a light theme's
    // pale fills (at least 4.5:1 on its page and panels). A theme whose fills these shades are
    // not tuned for brings its own (ColorTheme.SignalLegal and the rest) ----
    private static readonly SKColor LegalOnDark = new(0x54, 0xD6, 0x8A);
    private static readonly SKColor LegalOnLight = new(0x17, 0x70, 0x3B);
    private static readonly SKColor IllegalOnDark = new(0xF0, 0x68, 0x68);
    private static readonly SKColor IllegalOnLight = new(0xB8, 0x24, 0x24);
    private static readonly SKColor GoldOnDark = new(0xF2, 0xC1, 0x4E);
    private static readonly SKColor GoldOnLight = new(0x84, 0x5A, 0x00);
    private static readonly SKColor BlueOnDark = new(0x42, 0xBF, 0xE8);
    private static readonly SKColor BlueOnLight = new(0x17, 0x63, 0x9A);
    private static readonly SKColor FemaleOnDark = new(0xF0, 0x7A, 0x9B);
    private static readonly SKColor FemaleOnLight = new(0xB0, 0x2E, 0x56);

    public static SKColor Legal => T.SignalLegal ?? (T.Light ? LegalOnLight : LegalOnDark);
    public static SKColor Illegal => T.SignalIllegal ?? (T.Light ? IllegalOnLight : IllegalOnDark);
    public static SKColor ShinyGold => T.SignalGold ?? (T.Light ? GoldOnLight : GoldOnDark);     // ONLY the shiny mark
    public static SKColor CursorRed => Illegal;                                  // pointer + destructive
    public static SKColor CursorGreen => Legal;                                  // multi-select pointer (the games' green hand)
    public static SKColor SignalBlue => T.SignalMale ?? (T.Light ? BlueOnLight : BlueOnDark);    // fixed blue: the male glyph, the blue marking, four IV stars
    public static SKColor Female => T.SignalFemale ?? (T.Light ? FemaleOnLight : FemaleOnDark);  // the female glyph
    public static SKColor FocusBlue => T.Cyan;

    // ---- Light themes (ColorTheme.Light); in a dark theme each of these is the dark look ----

    /// <summary>
    /// Ink for text and glyphs on a fill every theme keeps dark (the void title bar, pager keys
    /// and count plates, type plates): <paramref name="ink"/>, or the pale page in a light theme.
    /// </summary>
    public static SKColor OnDark(SKColor ink) => T.Light ? T.Deck : ink;

    /// <summary>Ink on the accent (the key discs): the void, or the pale page where the accent is dark.</summary>
    public static SKColor AccentInk => T.Light ? T.Deck : T.Void;

    /// <summary>
    /// The drop under a text: <paramref name="shadow"/>, except that dark ink in a light theme
    /// wears the theme's pale shadow (a dark drop would only smear it).
    /// </summary>
    public static SKColor TextShadow(SKColor ink, SKColor shadow) =>
        T.Light && shadow.Alpha > 0 && ink.Red * 0.299f + ink.Green * 0.587f + ink.Blue * 0.114f < 128
            ? T.Shadow.WithAlpha(shadow.Alpha)
            : shadow;

    /// <summary>
    /// A fixed signal colour tuned for dark panels, or its deep shade on a light theme's pale
    /// ones, deepened further where the theme's page needs it (<see cref="Legible"/>).
    /// </summary>
    public static SKColor Signal(SKColor onDark, SKColor onLight) => T.Light ? Legible(onLight) : onDark;

    /// <summary>
    /// The shiny gold on <paramref name="ground"/>: the theme's gold, or the bright one where the
    /// ground stays dark in every theme (the games' box wallpapers), whichever reads better.
    /// </summary>
    public static SKColor ShinyGoldOn(SKColor ground) =>
        Contrast(GoldOnDark, ground) >= Contrast(ShinyGold, ground) ? GoldOnDark : ShinyGold;

    /// <summary>
    /// A colour that carries meaning used as text (a learn source, a tag): itself, or on a
    /// light theme the same hue deepened until it reads at 4.5:1 on the page.
    /// </summary>
    public static SKColor Legible(SKColor color)
    {
        if (!T.Light) return color;
        for (var i = 0; i < 20 && Contrast(color, T.Deck) < 4.5; i++)
            color = new SKColor((byte)(color.Red * 0.9f), (byte)(color.Green * 0.9f), (byte)(color.Blue * 0.9f), color.Alpha);
        return color;
    }

    private static double Contrast(SKColor a, SKColor b)
    {
        static double Lum(SKColor c)
        {
            static double Channel(byte v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(c.Red) + 0.7152 * Channel(c.Green) + 0.0722 * Channel(c.Blue);
        }
        var (la, lb) = (Lum(a), Lum(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>White chrome drawn on the theme's panels (pale icons, hairlines): white, or ink in a light
    /// theme, or the theme's own icon ink (<see cref="ColorTheme.IconInk"/>).</summary>
    public static SKColor PanelWhite => T.IconInk ?? (T.Light ? T.Ink : SKColors.White);

    /// <summary>Per-box wallpapers in the storage world: dark tinted worlds, cycling.</summary>
    public static readonly SKColor[] BoxWallpapers =
    [
        new(0x1B, 0x31, 0x46), // jade navy
        new(0x1B, 0x2E, 0x58), // cobalt navy
        new(0x3B, 0x32, 0x38), // amber dusk
        new(0x42, 0x28, 0x3C), // coral dusk
        new(0x31, 0x29, 0x55), // violet navy
        new(0x18, 0x3A, 0x4A), // aqua navy
        new(0x40, 0x28, 0x4D), // rose navy
        new(0x2A, 0x3B, 0x38), // leaf navy
    ];

    public static SKColor WallpaperShade(SKColor c)
    {
        var r = Math.Min(255, (int)(c.Red * 1.24f));
        var g = Math.Min(255, (int)(c.Green * 1.24f));
        var b = Math.Min(255, (int)(c.Blue * 1.24f));
        return new SKColor((byte)r, (byte)g, (byte)b);
    }

    /// <summary>Dark readable ink over a wallpaper (edge labels on colored worlds).</summary>
    public static SKColor InkOver(SKColor wallpaper)
    {
        var lum = (0.299f * wallpaper.Red + 0.587f * wallpaper.Green + 0.114f * wallpaper.Blue) / 255f;
        return lum >= 0.62f ? LogoVoid : Ink;
    }
}
