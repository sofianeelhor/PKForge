using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>The pages the device's ◀ ▶ buttons turn through.</summary>
public enum WalkerPage { Walk, Radar, Dowsing, Bag, Sync, Info, Debug }

/// <summary>What the course looks like behind the walking Pokémon.</summary>
public enum WalkerScenery { Field, Forest, Rocky, Water, Town, Cave }

/// <summary>Everything the Pokéwalker screen shows at one moment.</summary>
/// <param name="Walker">The walking Pokémon in LCD tones (<see cref="WalkerLcd.Convert"/>); null when nobody walks.</param>
/// <param name="Frame">The step frame (0 or 1).</param>
/// <param name="Targets">Bushes or grass patches on the screen while a search is on (0: none).</param>
/// <param name="Target">The bush or patch the arrow is over; -1 when none.</param>
/// <param name="Rustle">The bush rustling now (-1: none), with <paramref name="Marks"/> "!" over it.</param>
/// <param name="Lcd">The screen's bottom line (what the centre button does, or news).</param>
/// <param name="Facts">Label and value pairs for the card beside the device.</param>
/// <param name="Pressed">The device button shown pressed: 0 ◀, 1 centre, 2 ▶, -1 none.</param>
public sealed record WalkerScene(
    IReadOnlyList<WalkerPage> Pages,
    int Page,
    WalkerSprite? Walker,
    int Frame,
    WalkerScenery Scenery,
    long Steps,
    int Watts,
    IReadOnlyList<string> Catches,
    IReadOnlyList<string> Items,
    int Targets,
    int Target,
    int Rustle,
    int Marks,
    string Lcd,
    string Course,
    IReadOnlyList<(string Label, string Value)> Facts,
    string Status,
    int Pressed = -1,
    string Headline = "",
    IReadOnlyList<string>? Notes = null);

/// <summary>
/// The artist's Pokéwalker: the shell and the three buttons (each normal and pressed), PNGs in
/// <c>Resources/UI/walker/</c> (see <see cref="WalkerDevice"/> for names, sizes and anchors).
/// </summary>
public sealed record WalkerDeviceArt(SKImage Shell, IReadOnlyList<SKImage> Buttons, IReadOnlyList<SKImage> Pressed);

/// <summary>
/// The device's layout, in the shell PNG's own pixels: the artist draws to these, PKForge pastes
/// the LCD into <see cref="Screen"/> and the buttons into <see cref="Buttons"/>, all scaled by the
/// same whole factor. Nothing of the device is drawn by code.
/// </summary>
public static class WalkerDevice
{
    public const int Width = 188;
    public const int Height = 200;

    /// <summary>Where the 96×64 LCD goes in the shell (the shell's window; anything under it is covered).</summary>
    public static readonly SKRectI Screen = SKRectI.Create(46, 68, WalkerLcd.Width, WalkerLcd.Height);

    /// <summary>◀, centre, ▶: where each button PNG (and its pressed twin, same size) is placed.</summary>
    public static readonly SKRectI[] Buttons = [SKRectI.Create(50, 148, 21, 22), SKRectI.Create(82, 154, 25, 26), SKRectI.Create(118, 148, 21, 22)];

    public const string Folder = "ui/walker";
    public const string ShellFile = "shell.png";
    public static readonly string[] ButtonFiles = ["button-left.png", "button-centre.png", "button-right.png"];
    public static readonly string[] PressedFiles = ["button-left-pressed.png", "button-centre-pressed.png", "button-right-pressed.png"];

    /// <summary>Whether a set of images matches the layout: the shell at its size, each button at its rect's.</summary>
    public static bool Fits(SKImage shell, IReadOnlyList<SKImage> buttons, IReadOnlyList<SKImage> pressed) =>
        shell.Width == Width && shell.Height == Height && buttons.Count == 3 && pressed.Count == 3 &&
        Enumerable.Range(0, 3).All(i => buttons[i].Width == Buttons[i].Width && buttons[i].Height == Buttons[i].Height &&
                                        pressed[i].Width == Buttons[i].Width && pressed[i].Height == Buttons[i].Height);
}

/// <summary>
/// The Pokéwalker held in the hand: the artist's shell and buttons (<see cref="WalkerDeviceArt"/>)
/// scaled up by a whole factor with no filtering, its grey-green four-tone LCD (96×64, the device's
/// own size) pasted into the shell's window, showing the course, the walking Pokémon's real sprite in
/// two-bit tones, the steps, and the pages ◀ ▶ turn through. Without the art the LCD stands alone in
/// a plain panel, with ordinary ◀ ● ▶ chips under it, so the feature still works. Design pixels of a
/// 1872 wide screen for the banner and the card; the device itself in canvas pixels.
/// </summary>
public static class WalkerPaint
{
    /// <summary>The LCD's four tones, light to dark: the device's grey-green.</summary>
    public static readonly SKColor[] LcdTones = [new(0xC6, 0xD0, 0xA2), new(0x93, 0xA0, 0x6F), new(0x58, 0x64, 0x47), new(0x23, 0x29, 0x1F)];

    public static WalkerScenery SceneryFor(int course) => course switch
    {
        1 or 11 or 15 => WalkerScenery.Forest,
        2 or 10 or 14 => WalkerScenery.Rocky,
        3 or 6 or 9 or 16 or 17 or 18 => WalkerScenery.Water,
        4 or 7 => WalkerScenery.Town,
        5 or 12 or 19 => WalkerScenery.Cave,
        _ => WalkerScenery.Field,
    };

    // ---- The device -------------------------------------------------------------------------

    // ---- The screen ---------------------------------------------------------------------------

    /// <summary>Draws the scene's page into <paramref name="lcd"/>, as the device shows it (the park and the home-screen widget use it);
    /// returns the bushes or patches to pick from, in LCD pixels.</summary>
    public static IReadOnlyList<SKRectI> ComposeLcd(WalkerLcd lcd, WalkerScene scene) => Compose(lcd, scene);

    /// <summary>Draws the page into the LCD; returns the targets (bushes, patches) in LCD pixels.</summary>
    private static List<SKRectI> Compose(WalkerLcd lcd, WalkerScene scene)
    {
        lcd.Clear();
        var page = scene.Pages.Count == 0 ? WalkerPage.Walk : scene.Pages[Math.Clamp(scene.Page, 0, scene.Pages.Count - 1)];
        var targets = new List<SKRectI>();
        if (page == WalkerPage.Walk)
        {
            WalkPage(lcd, scene);
            return targets;
        }

        PageBar(lcd, scene, page);
        switch (page)
        {
            case WalkerPage.Radar:
            {
                (int X, int Y)[] spots = [(10, 20), (64, 20), (10, 41), (64, 41)];
                for (var i = 0; i < spots.Length; i++)
                {
                    var (x, y) = spots[i];
                    var shake = i == scene.Rustle ? (scene.Frame == 0 ? -1 : 1) : 0;
                    lcd.Pattern(WalkerArt.Bush, x + shake, y);
                    targets.Add(SKRectI.Create(x - 4, y - 8, 30, 19));
                    if (i == scene.Rustle)
                        for (var m = 0; m < scene.Marks; m++)
                        {
                            var mx = x + 11 + (m - (scene.Marks - 1) / 2f) * 4;
                            lcd.Fill((int)mx, y - 7, 1, 3, 3);
                            lcd.Dot((int)mx, y - 3, 3);
                        }
                    if (i == scene.Target && scene.Targets > 0 && scene.Rustle < 0) lcd.Pattern(WalkerArt.Cursor, x + 9, y - 5);
                }
                break;
            }
            case WalkerPage.Dowsing:
            {
                for (var i = 0; i < 6; i++)
                {
                    var x = 2 + i * 16;
                    Tuft(lcd, x, 36);
                    targets.Add(SKRectI.Create(x - 2, 22, 16, 24));
                    if (i == scene.Target && scene.Targets > 0) lcd.Pattern(WalkerArt.Cursor, x + 4, 27);
                }
                Center(lcd, scene.Targets > 0 ? "WHERE IS IT?" : $"{scene.Watts}W", 15);
                break;
            }
            case WalkerPage.Bag:
                for (var i = 0; i < 3; i++)
                {
                    var caught = i < scene.Catches.Count;
                    lcd.Pattern(WalkerArt.Ball, 1, 12 + i * 10, only: caught ? null : 1);
                    lcd.Text(caught ? WalkerLcd.Cut(scene.Catches[i], 36) : "-", 10, 13 + i * 10, 3);
                    var found = i < scene.Items.Count;
                    lcd.Pattern(WalkerArt.Bag, 49, 12 + i * 10, only: found ? null : 1);
                    lcd.Text(found ? WalkerLcd.Cut(scene.Items[i], 36) : "-", 58, 13 + i * 10, 3);
                }
                break;
            case WalkerPage.Sync:
                Big(lcd, WalkerArt.Sync, 41, 13);
                break;
            case WalkerPage.Info:
            {
                var notes = scene.Notes ?? [];
                for (var i = 0; i < Math.Min(4, notes.Count); i++) lcd.Text(WalkerLcd.Cut(notes[i], 94), 1, 13 + i * 9, 3);
                break;
            }
            case WalkerPage.Debug:
                Big(lcd, WalkerArt.Plus, 41, 13);
                break;
        }
        Bottom(lcd, scene.Lcd);
        return targets;
    }

    // The home page: the course scenery, the Pokémon walking, the watts, and the steps.
    private static void WalkPage(WalkerLcd lcd, WalkerScene scene)
    {
        lcd.Pattern(WalkerArt.Note, 2, 1);
        var watts = $"{scene.Watts}W";
        lcd.Text(watts, 94 - WalkerLcd.TextWidth(watts), 2, 3);

        Scenery(lcd, scene.Scenery, scene.Frame);
        if (scene.Walker is { } sprite)
        {
            var bob = scene.Frame == 1 ? 1 : 0;
            lcd.Sprite(sprite, 64 - sprite.Width / 2, 51 - sprite.Height - bob);
        }
        else
        {
            Center(lcd, "NO POKEMON", 15);
            Center(lcd, "ON A WALK", 22);
        }

        lcd.HLine(0, 53, 96, 3);
        lcd.Pattern(WalkerArt.Ball, 1, 56);
        lcd.Text(scene.Catches.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 10, 57, 3);
        lcd.Pattern(WalkerArt.Bag, 16, 56);
        lcd.Text(scene.Items.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 25, 57, 3);
        lcd.BigNumber(scene.Steps, 94, 56, 3);
        if (scene.Lcd.Length > 0 && scene.Walker is null) Center(lcd, scene.Lcd, 31);
    }

    private static void Scenery(WalkerLcd lcd, WalkerScenery kind, int frame)
    {
        // The ground: a strip of grass whose tufts step back as the Pokémon walks.
        if (kind != WalkerScenery.Cave)
        {
            lcd.HLine(0, 51, 96, 2);
            for (var x = (frame * 3) % 8; x < 96; x += 8)
            {
                lcd.Dot(x, 50, 2);
                lcd.Dot(x + 2, 50, 2);
                lcd.Dot(x + 1, 49, 2);
            }
        }
        switch (kind)
        {
            case WalkerScenery.Field:
                lcd.Pattern(WalkerArt.Tree, 1, 39);
                lcd.Pattern(WalkerArt.Tree, 15, 37);
                lcd.Pattern(WalkerArt.Rock, 30, 45);
                break;
            case WalkerScenery.Forest:
                lcd.Pattern(WalkerArt.Pine, 0, 39);
                lcd.Pattern(WalkerArt.Pine, 11, 34);
                lcd.Pattern(WalkerArt.Pine, 23, 39);
                break;
            case WalkerScenery.Rocky:
                lcd.Pattern(WalkerArt.Rock, 2, 45);
                lcd.Pattern(WalkerArt.Rock, 9, 40);
                lcd.Pattern(WalkerArt.Rock, 18, 45);
                lcd.Pattern(WalkerArt.Pine, 28, 39);
                break;
            case WalkerScenery.Water:
                lcd.Fill(0, 44, 38, 7, 1);
                for (var row = 0; row < 2; row++)
                    for (var x = (frame * 2 + row * 3) % 6; x < 38; x += 6)
                    {
                        lcd.Dot(x, 46 + row * 3, 2);
                        lcd.Dot(x + 1, 46 + row * 3, 2);
                    }
                lcd.Pattern(WalkerArt.Tree, 6, 31);
                break;
            case WalkerScenery.Town:
                lcd.Pattern(WalkerArt.House, 1, 42);
                lcd.Pattern(WalkerArt.House, 15, 42);
                lcd.Pattern(WalkerArt.Tree, 29, 39);
                break;
            case WalkerScenery.Cave:
                // A dim cave: a light dither on the rock, stalactites, a stony floor.
                for (var y = 10; y < 51; y += 2)
                    for (var x = (y / 2) % 2; x < 40; x += 4) lcd.Dot(x, y, 1);
                for (var x = 0; x < 96; x += 12) lcd.Pattern(WalkerArt.Stalactite, x, 9);
                lcd.HLine(0, 51, 96, 2);
                for (var x = frame * 2; x < 96; x += 7) lcd.Dot(x, 50, 2);
                lcd.Pattern(WalkerArt.Rock, 4, 45);
                break;
        }
    }

    // A clump of grass for Dowsing: blades of different heights on a line of earth.
    private static void Tuft(WalkerLcd lcd, int x, int y)
    {
        lcd.HLine(x, y + 7, 12, 3);
        lcd.HLine(x + 1, y + 6, 10, 2);
        foreach (var (bx, h) in new[] { (1, 3), (3, 6), (5, 4), (7, 7), (9, 5), (10, 2) })
        {
            lcd.Fill(x + bx, y + 7 - h, 1, h, 2);
            lcd.Dot(x + bx, y + 6 - h, 3);
        }
    }

    // The menu strip: one icon a page, the current one in ink.
    private static void PageBar(WalkerLcd lcd, WalkerScene scene, WalkerPage page)
    {
        var count = scene.Pages.Count;
        var start = 48 - (count * 12 - 3) / 2;
        for (var i = 0; i < count; i++)
        {
            var x = start + i * 12;
            var current = scene.Pages[i] == page;
            if (current) lcd.Fill(x - 1, 0, 9, 9, 3);
            lcd.Pattern(Icon(scene.Pages[i]), x, 1, only: current ? 0 : null);
        }
        lcd.HLine(0, 10, 96, 2);
        // ◀ ▶ marks at the strip's ends.
        lcd.Dot(1, 4, 2); lcd.Fill(2, 3, 1, 3, 2); lcd.Fill(3, 2, 1, 5, 2);
        lcd.Dot(94, 4, 2); lcd.Fill(93, 3, 1, 3, 2); lcd.Fill(92, 2, 1, 5, 2);
    }

    private static string[] Icon(WalkerPage page) => page switch
    {
        WalkerPage.Walk => WalkerArt.Walk,
        WalkerPage.Radar => WalkerArt.Radar,
        WalkerPage.Dowsing => WalkerArt.Dowse,
        WalkerPage.Bag => WalkerArt.Bag,
        WalkerPage.Sync => WalkerArt.Sync,
        WalkerPage.Debug => WalkerArt.Plus,
        _ => WalkerArt.Info,
    };

    private static void Bottom(WalkerLcd lcd, string text)
    {
        lcd.HLine(0, 53, 96, 2);
        Center(lcd, text, 57);
    }

    private static void Center(WalkerLcd lcd, string text, int y)
    {
        var cut = WalkerLcd.Cut(text, 94);
        lcd.Text(cut, 48 - WalkerLcd.TextWidth(cut) / 2, y, 3);
    }

    // An icon at twice its size.
    private static void Big(WalkerLcd lcd, string[] icon, int x, int y)
    {
        for (var j = 0; j < icon.Length; j++)
            for (var i = 0; i < icon[j].Length; i++)
                if (icon[j][i] is >= '0' and <= '3') lcd.Fill(x + i * 2, y + j * 2, 2, 2, icon[j][i] - '0');
    }

    // ---- Beside the device --------------------------------------------------------------------
}
