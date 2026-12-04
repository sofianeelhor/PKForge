using System.Globalization;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.Chrome;

/// <summary>
/// A picture for the walk's notification: <paramref name="Width"/>×<paramref name="Height"/> device
/// pixels, packed ARGB (Android's colour ints), every LCD pixel a <paramref name="Scale"/>×<paramref name="Scale"/>
/// square so it shows crisp at 1:1 with no filtering.
/// </summary>
public sealed record WalkerNoticePicture(int Width, int Height, int Scale, int[] Argb);

/// <summary>
/// The walk's notification art, a mini Pokéwalker in the shade, painted with the device's own LCD
/// (<see cref="WalkerLcd"/>, <see cref="WalkerPaint.ComposeLcd"/>) in its four grey-green tones:
/// the folded strip (the walking Pokémon on its course, the steps in the big digits, the watts, a
/// red "!" when the Poké Radar or Dowsing is affordable) and the unfolded screen (the whole walk page,
/// today's steps, the watts, and a pixel bar to the next milestone, <see cref="WalkerGoal"/>). Each picture is as many LCD pixels as
/// fit the room it is given at one whole scale, so it stays small and needs no smoothing.
/// </summary>
public static class WalkerNoticePaint
{
    /// <summary>The Pokéwalker shell's red (the artist's shell, its lit top): the notification's accent and the "!".</summary>
    public static readonly SKColor ShellRed = new(0xDE, 0x3E, 0x36);

    private static readonly SKColor Cream = new(0xFF, 0xF8, 0xE0);

    /// <summary>LCD rows the folded strip is laid out in (more, when the scale leaves some, are shared above and below).</summary>
    public const int StripRows = 24;

    /// <summary>At most this many LCD columns for the strip; the plate round it carries on in the screen's colour.</summary>
    public const int StripMaxColumns = 220;

    /// <summary>LCD rows of the unfolded screen: the walk page (64), the milestone's label and bar.</summary>
    public const int ExpandedRows = 82;

    /// <summary>The unfolded screen wants this many columns for the walk page and its panel of facts.</summary>
    public const int ExpandedColumns = 150;

    /// <summary>At most this many LCD columns unfolded.</summary>
    public const int ExpandedMaxColumns = 200;

    // The walk page's panel of facts starts here, right of the 96-column page and its divider.
    private const int PanelLeft = 100;
    private const int PanelMin = 146;

    // The strip's scene: this many columns of the walk page's course, the Pokémon in it.
    private const int SceneColumns = 58;

    /// <summary>The red "!" (5×9): 'k' ink, 'r' shell red, 'w' cream.</summary>
    private static readonly string[] Bang = [".kkk.", "krrrk", "krwrk", "krwrk", "krwrk", "krrrk", "krwrk", "krrrk", ".kkk."];

    /// <summary>The device's Poké Ball at twice its size: stands in while the Pokémon's sprite is fetched.</summary>
    public static WalkerSprite Placeholder { get; } = MakePlaceholder();

    /// <summary>
    /// The folded strip for <paramref name="notice"/>, as big as whole LCD pixels allow in
    /// <paramref name="widthPx"/>×<paramref name="heightPx"/>: the Pokémon (<paramref name="sprite"/>,
    /// a small conversion; the Poké Ball without one) walking its course on step <paramref name="frame"/>,
    /// its name and today's steps, the walk's steps in the big digits, the watts, and the red "!".
    /// </summary>
    public static WalkerNoticePicture Strip(WalkerNotice notice, WalkerSprite? sprite, int frame, int widthPx, int heightPx)
    {
        var s = Math.Max(1, heightPx / StripRows);
        var rows = Math.Max(StripRows, heightPx / s);
        var cols = Math.Clamp(widthPx / s, SceneColumns + 40, StripMaxColumns);
        var lcd = new WalkerLcd(cols, rows);
        var marks = new List<(int X, int Y)>();
        var oy = (rows - StripRows) / 2;
        frame &= 1;

        // The course: the walk page's own scenery, its strip of ground and what stands on it.
        var page = new WalkerLcd();
        WalkerPaint.ComposeLcd(page, Scene(notice, null, frame));
        lcd.Blit(page, 0, 29, SceneColumns, StripRows, 0, oy);
        var walker = sprite ?? Placeholder;
        var bob = frame == 1 ? 1 : 0;
        lcd.Sprite(walker, 44 - walker.Width / 2, oy + 22 - walker.Height - bob);
        lcd.Fill(SceneColumns + 1, oy + 1, 1, StripRows - 2, 2);

        // The numbers at the right, as the device writes them: the steps big, the watts under.
        var right = cols - 3;
        var steps = Math.Clamp(notice.WalkSteps, 0, 9_999_999);
        var digits = Digits(steps) * 6 - 1;
        lcd.BigNumber(steps, right, oy + 2, 3);
        RightText(lcd, "STEPS", right, oy + 11, 2);
        var watts = $"{notice.Watts}W";
        var wattsWidth = WalkerLcd.TextWidth(watts);
        RightText(lcd, watts, right, oy + 17, 3);
        lcd.Pattern(WalkerArt.Watt, right - wattsWidth - 9, oy + 16);
        var block = Math.Max(digits, Math.Max(wattsWidth + 9, WalkerLcd.TextWidth("STEPS")));

        // Between them: who walks, today's steps, and what the "!" means.
        var left = SceneColumns + 5;
        var room = right - block - 4 - left;
        if (room >= 12)
        {
            lcd.Text(WalkerLcd.Cut(notice.Name, room), left, oy + 2, 3);
            if (notice.TodaySteps > 0) lcd.Text(WalkerLcd.Cut($"TODAY {Num(notice.TodaySteps)}", room), left, oy + 9, 2);
            if (notice.Alert)
            {
                marks.Add((left, oy + 14 - frame));
                lcd.Text(WalkerLcd.Cut(AlertWord(notice), room - 7), left + 7, oy + 16, 3);
            }
        }
        else if (notice.Alert) marks.Add((SceneColumns - 7, oy + 2 - frame));
        return Render(lcd, marks, s);
    }

    /// <summary>
    /// The unfolded screen for <paramref name="notice"/>, as big as whole LCD pixels allow in
    /// <paramref name="widthPx"/>×<paramref name="heightPx"/>: the device's walk page with the
    /// Pokémon (<paramref name="sprite"/>, the walk page's size) on step <paramref name="frame"/>, a
    /// panel with its name, the course, today's steps and the watts, and the pixel bar to the next
    /// milestone with its label.
    /// </summary>
    public static WalkerNoticePicture Expanded(WalkerNotice notice, WalkerSprite? sprite, int frame, int widthPx, int heightPx)
    {
        var s = Math.Max(1, Math.Min(widthPx / ExpandedColumns, heightPx / ExpandedRows));
        var cols = Math.Clamp(widthPx / s, WalkerLcd.Width, ExpandedMaxColumns);
        var lcd = new WalkerLcd(cols, ExpandedRows);
        var marks = new List<(int X, int Y)>();
        frame &= 1;

        var page = new WalkerLcd();
        WalkerPaint.ComposeLcd(page, Scene(notice, sprite ?? Placeholder, frame));
        lcd.Blit(page, 0, 0, WalkerLcd.Width, WalkerLcd.Height, 0, 0);
        var right = cols - 3;

        if (cols >= PanelMin)
        {
            var room = right - PanelLeft + 1;
            lcd.Fill(WalkerLcd.Width + 1, 1, 1, WalkerLcd.Height - 2, 2);
            lcd.Text(WalkerLcd.Cut(notice.Name, room), PanelLeft, 2, 3);
            lcd.Text(WalkerLcd.Cut(notice.Course, room), PanelLeft, 9, 2);
            lcd.Text("TODAY", PanelLeft, 18, 2);
            lcd.BigNumber(Math.Max(0, notice.TodaySteps), right, 25, 3);
            lcd.Text("WATTS", PanelLeft, 36, 2);
            lcd.Pattern(WalkerArt.Watt, PanelLeft, 43);
            lcd.BigNumber(Math.Max(0, notice.Watts), right, 43, 3);
            if (notice.Alert)
            {
                marks.Add((PanelLeft, 54 - frame));
                lcd.Text(WalkerLcd.Cut(AlertWord(notice), room - 7), PanelLeft + 7, 56, 3);
            }
        }
        else if (notice.Alert) marks.Add((WalkerLcd.Width - 7, 9 - frame));

        // The milestone: what comes next and how far, over a bar of pixel blocks.
        lcd.HLine(0, 65, cols, 2);
        if (notice.Goal is { } goal)
        {
            var leftWidth = WalkerLcd.TextWidth(goal.Left);
            RightText(lcd, goal.Left, right, 68, 2);
            lcd.Text(WalkerLcd.Cut(goal.Label, right - 2 - leftWidth - 4), 2, 68, 3);
            Bar(lcd, 1, 74, cols - 2, goal.Fraction, goal.Done > 0);
        }
        return Render(lcd, marks, s);
    }

    /// <summary>The scene the walk page is composed from.</summary>
    private static WalkerScene Scene(WalkerNotice notice, WalkerSprite? sprite, int frame) =>
        new([WalkerPage.Walk], 0, sprite, frame, WalkerPaint.SceneryFor(notice.CourseIndex), notice.WalkSteps, notice.Watts,
            [.. Enumerable.Repeat("", notice.Catches)], [.. Enumerable.Repeat("", notice.Items)],
            0, -1, -1, 0, "", notice.Course, [], "");

    /// <summary>A bar of 3-pixel blocks in an ink frame, <paramref name="fraction"/> of them dark; one at least once begun.</summary>
    private static void Bar(WalkerLcd lcd, int x, int y, int width, double fraction, bool begun)
    {
        lcd.HLine(x + 1, y, width - 2, 3);
        lcd.HLine(x + 1, y + 6, width - 2, 3);
        lcd.Fill(x, y + 1, 1, 5, 3);
        lcd.Fill(x + width - 1, y + 1, 1, 5, 3);
        var inner = width - 4;
        var blocks = Math.Max(1, (inner + 1) / 4);
        var lit = (int)Math.Floor(Math.Clamp(fraction, 0, 1) * blocks);
        if (begun && lit == 0) lit = 1;
        for (var b = 0; b < blocks; b++) lcd.Fill(x + 2 + b * 4, y + 2, 3, 3, b < lit ? 3 : 1);
    }

    private static string AlertWord(WalkerNotice notice) =>
        notice.CanRadar && notice.CanDowse ? "RADAR+DOWSE" : notice.CanRadar ? "RADAR READY" : "DOWSE READY";

    private static void RightText(WalkerLcd lcd, string text, int right, int y, int tone) =>
        lcd.Text(text, right - WalkerLcd.TextWidth(text) + 1, y, tone);

    private static int Digits(long value) => value.ToString(CultureInfo.InvariantCulture).Length;

    private static string Num(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The LCD in its tones, the red "!" marks over it, every pixel a <paramref name="s"/>×<paramref name="s"/> square.</summary>
    private static WalkerNoticePicture Render(WalkerLcd lcd, List<(int X, int Y)> marks, int s)
    {
        var cols = lcd.Columns;
        var rows = lcd.Rows;
        var colours = new int[cols * rows];
        Span<int> tones = [Argb(WalkerPaint.LcdTones[0]), Argb(WalkerPaint.LcdTones[1]), Argb(WalkerPaint.LcdTones[2]), Argb(WalkerPaint.LcdTones[3])];
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < cols; x++) colours[y * cols + x] = tones[Math.Min(3, (int)lcd[x, y])];
        foreach (var (mx, my) in marks)
            for (var j = 0; j < Bang.Length; j++)
                for (var i = 0; i < Bang[j].Length; i++)
                {
                    var (x, y) = (mx + i, my + j);
                    if ((uint)x >= cols || (uint)y >= rows) continue;
                    var colour = Bang[j][i] switch { 'k' => tones[3], 'r' => Argb(ShellRed), 'w' => Argb(Cream), _ => 0 };
                    if (colour != 0) colours[y * cols + x] = colour;
                }

        var width = cols * s;
        var argb = new int[width * rows * s];
        for (var y = 0; y < rows; y++)
        {
            var line = argb.AsSpan(y * s * width, width);
            for (var x = 0; x < cols; x++) line.Slice(x * s, s).Fill(colours[y * cols + x]);
            for (var k = 1; k < s; k++) line.CopyTo(argb.AsSpan((y * s + k) * width, width));
        }
        return new WalkerNoticePicture(width, rows * s, s, argb);
    }

    /// <summary>An opaque colour as Android's ARGB int.</summary>
    public static int Argb(SKColor colour) => unchecked((int)(0xFF00_0000u | ((uint)colour.Red << 16) | ((uint)colour.Green << 8) | colour.Blue));

    private static WalkerSprite MakePlaceholder()
    {
        var ball = WalkerArt.Ball;
        var (w, h) = (ball[0].Length * 2, ball.Length * 2);
        var tones = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                tones[y * w + x] = ball[y / 2][x / 2] is >= '0' and <= '3' and var c ? (byte)(c - '0') : (byte)255;
        return new WalkerSprite(w, h, tones);
    }
}
