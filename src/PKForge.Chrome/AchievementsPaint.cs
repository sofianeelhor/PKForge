using System.Globalization;
using PKForge.Domain.Achievements;
using SkiaSharp;
using static PKForge.Chrome.PaintKit;

namespace PKForge.Chrome;

/// <summary>One achievement on a page: its progress and its item sprite (trimmed, or null while missing).</summary>
/// <param name="RewardScene">The scene of the colour scheme it gives (<see cref="Scheme"/>), or null.</param>
public sealed record AchievementTile(AchievementProgress Progress, SKImage? Icon, SKImage? RewardScene = null)
{
    /// <summary>What it gives, or null.</summary>
    public AchievementReward? Reward { get; } = AchievementRewards.For(Progress.Definition.Id).FirstOrDefault();

    /// <summary>The colour scheme it gives, or null.</summary>
    public ColorTheme? Scheme => Reward is { Kind: RewardKind.Theme } reward ? ColorThemes.All.FirstOrDefault(t => t.RewardKey == reward.Key) : null;

    /// <summary>A secret not found yet: nothing of it is told.</summary>
    public bool Hidden => Progress.Definition.Secret && !Progress.Unlocked;

    public BadgeLook Look => Progress.Unlocked ? BadgeLook.Earned : Hidden ? BadgeLook.Secret : BadgeLook.Locked;
}

/// <summary>Everything the achievements screen shows at one moment.</summary>
/// <param name="All">Every achievement shown, for the totals.</param>
/// <param name="TabIcons">One item sprite per category, in <see cref="AchievementsPaint.Categories"/> order.</param>
/// <param name="DetailFocused">A put the cursor on the note: the brackets dim, the note's edge lights.</param>
/// <param name="Turning">The spread being turned away from, while a page turns.</param>
/// <param name="Turn">How far the page has turned, 0 to 1, in whole steps.</param>
/// <param name="TurnDirection">1 when turning forward (the right page goes over to the left), -1 back.</param>
public sealed record AchievementsScene(
    IReadOnlyList<AchievementProgress> All,
    IReadOnlyList<SKImage?> TabIcons,
    int Category,
    IReadOnlyList<AchievementTile> Tiles,
    int Cursor,
    bool DetailFocused,
    AchievementsScene? Turning = null,
    float Turn = 0f,
    int TurnDirection = 1);

/// <summary>Where each touch target landed on the last paint, in canvas pixels.</summary>
public sealed record AchievementsHits(
    SKRect Previous,
    SKRect Next,
    IReadOnlyList<SKRect> Tabs,
    IReadOnlyList<(int Index, SKRect Rect)> Tiles,
    SKRect Book,
    SKRect Note);

/// <summary>
/// The achievements as a Trainer Passport: an open book on the desk. The left page is the
/// category's visa, its achievements as ink stamps in a grid (an earned one inked in its tier's
/// colour and tilted, a locked one a dotted place with the item's pale silhouette, a secret a
/// "?"); the right page is ruled paper with a note on the stamp under the cursor. The categories
/// are tabs standing out of the book's edge; the box banner and the totals stay on top. All in
/// art pixels at a whole number of device pixels each, flat colours only, the paper and inks
/// taken from the theme (<see cref="PassportInk"/>), the stamps baked by <see cref="PassportArt"/>.
/// </summary>
public static class AchievementsPaint
{
    /// <summary>The art width the layout is drawn for: four device pixels per art pixel on a 1872 wide canvas.</summary>
    public const float ArtWidth = 468f;

    /// <summary>The categories, in tab order.</summary>
    public static IReadOnlyList<AchievementCategory> Categories { get; } = Enum.GetValues<AchievementCategory>();

    /// <summary>Stamps per row on a visa page.</summary>
    public const int Columns = 4;

    /// <summary>The item sprite on each category's tab.</summary>
    public static string TabSprite(AchievementCategory category) => category switch
    {
        AchievementCategory.Collection => "pokedex",
        AchievementCategory.Shiny => "shiny-charm",
        AchievementCategory.Champion => "hall-of-fame",
        AchievementCategory.Pokewalker => "power-anklet",
        AchievementCategory.Pokepark => "park-ball",
        AchievementCategory.Explorer => "town-map",
        AchievementCategory.Bank => "storage-key",
        _ => "eon-ticket",
    };

    public static string Name(AchievementCategory category) => category switch
    {
        AchievementCategory.Pokewalker => "Pokéwalker",
        AchievementCategory.Pokepark => "Poképark",
        _ => category.ToString(),
    };

    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private const float Header = 22f;
    private const float TabsWidth = 20f;
    private const float RulePitch = 12f;

    /// <summary>Device pixels per art pixel on a canvas this wide.</summary>
    public static int Step(int width) => Math.Max(1, (int)MathF.Round(width / ArtWidth));

    // ── Fonts: the pixel face at a whole multiple of its 12 pixel grid ──

    private sealed class Fonts(SKTypeface face, int step) : IDisposable
    {
        private static float Size(int step, int units) => 12f * Math.Max(1, (int)MathF.Round(step * units / 12f)) / step;
        public SKFont Small { get; } = new(face, Size(step, 6));
        public SKFont Big { get; } = new(face, Size(step, 9));

        public void Dispose() { Small.Dispose(); Big.Dispose(); }
    }

    public static AchievementsHits Paint(SKCanvas c, SKImageInfo info, AchievementsScene scene, SKTypeface face)
    {
        var step = Step(info.Width);
        var wa = MathF.Floor(info.Width / (float)step);
        var ha = MathF.Floor(info.Height / (float)step);
        var ox = MathF.Floor((info.Width - wa * step) / 2f);
        var ink = PassportInk.Current;
        using var fonts = new Fonts(face, step);
        c.Save();
        c.Translate(ox, 0);
        c.Scale(step);

        // The banner with its chevrons, and the totals beside it.
        var category = Categories[Math.Clamp(scene.Category, 0, Categories.Count - 1)];
        var page = scene.All.Where(p => p.Definition.Category == category).ToList();
        var bannerWidth = MathF.Min(236f, MathF.Floor(wa * 0.5f));
        Banner(c, new SKRect(0, 0, bannerWidth, Header), $"{Name(category).ToUpperInvariant()}  {page.Count(p => p.Unlocked)}/{page.Count}", fonts);
        Totals(c, new SKRect(bannerWidth + 6f, 0, wa, Header), scene.All, fonts);

        // The book, its tabs standing out of the right edge.
        var book = new SKRect(0, Header + 4f, wa - TabsWidth, ha);
        var tabs = Tabs(c, book, scene, ink);
        Box(c, book, ink.Cover, ink.CoverEdge, 3f);
        var spine = MathF.Round(book.Left + book.Width * 0.49f);
        var left = new SKRect(book.Left + 6f, book.Top + 4f, spine - 2f, book.Bottom - 4f);
        var right = new SKRect(spine + 2f, book.Top + 4f, book.Right - 6f, book.Bottom - 4f);
        Fill(c, new SKRect(left.Left, left.Top, right.Right, left.Bottom), ink.Paper);
        Fill(c, new SKRect(spine - 2f, left.Top, spine, left.Bottom), ink.Rule);
        Fill(c, new SKRect(spine, left.Top, spine + 2f, left.Bottom), ink.PaperShade);

        var stamps = Visa(c, left, scene, ink, fonts, step);
        var focused = scene.Tiles.Count > 0 ? scene.Tiles[Math.Clamp(scene.Cursor, 0, scene.Tiles.Count - 1)] : null;
        Note(c, right, focused, scene.DetailFocused, ink, fonts, step);
        if (scene.Turning is { } from && scene.Turn is > 0f and < 1f) Turning(c, left, right, from, scene.Turn, scene.TurnDirection, ink, fonts, step);

        c.Restore();
        SKRect Px(SKRect r) => new(ox + r.Left * step, r.Top * step, ox + r.Right * step, r.Bottom * step);
        return new AchievementsHits(
            Px(new SKRect(0, 0, 36f, Header)),
            Px(new SKRect(bannerWidth - 36f, 0, bannerWidth, Header)),
            [.. tabs.Select(Px)],
            [.. stamps.Select(t => (t.Index, Px(t.Rect)))],
            Px(book), Px(right));
    }

    // ── The banner and the totals ──

    private static void Banner(SKCanvas c, SKRect r, string label, Fonts fonts)
    {
        Box(c, r, T.Frame, T.FrameEdge, 2f);
        using (var path = new SKPath())
        {
            path.MoveTo(r.Left + 36f, r.Top + 2f);
            path.LineTo(r.Right - 36f, r.Top + 2f);
            path.LineTo(r.Right - 30f, r.Bottom - 3f);
            path.LineTo(r.Left + 30f, r.Bottom - 3f);
            path.Close();
            using var fill = new SKPaint { Color = T.BannerBottom, IsAntialias = false };
            c.DrawPath(path, fill);
        }
        Fill(c, new SKRect(r.Left + 36f, r.Top + 2f, r.Right - 36f, r.Top + 4f), T.BannerTop);
        Centered(c, "<<", r.Left + 16f, r.MidY, fonts.Big, Pksm.Ink);
        Centered(c, ">>", r.Right - 16f, r.MidY, fonts.Big, Pksm.Ink);
        var text = Fitted(label, fonts.Big, r.Width - 76f);
        Centered(c, text, r.MidX + 1f, r.MidY + 1f, fonts.Big, T.Frame);
        Centered(c, text, r.MidX, r.MidY, fonts.Big, Pksm.Ink);
    }

    private static void Totals(SKCanvas c, SKRect r, IReadOnlyList<AchievementProgress> all, Fonts fonts)
    {
        if (r.Width < 60f) return;
        var plate = new SKRect(r.Left, r.Top + 2f, r.Right, r.Bottom - 2f);
        Box(c, plate, T.PanelFill, T.FrameEdge, 1f);
        var tiers = Enum.GetValues<AchievementTier>();
        var x = plate.Left + 6f;
        var earned = $"{all.Count(p => p.Unlocked)}/{all.Count}";
        Text(c, earned, x, plate.MidY, fonts.Big, T.Ink, plate.Width / 4f);
        x += fonts.Big.MeasureFallback(earned) + 12f;
        // The four tiers share what is left, each a swatch of its metal and its count.
        var slot = (plate.Right - 4f - x) / tiers.Length;
        var ink = PassportInk.Current;
        foreach (var tier in tiers)
        {
            var mine = all.Where(p => p.Definition.Tier == tier).ToList();
            var swatch = SKRect.Create(x, plate.MidY - 3f, 6f, 6f);
            Fill(c, SKRect.Inflate(swatch, 1f, 1f), ink.TierInk[(int)tier]);
            Fill(c, swatch, ink.TierFill[(int)tier]);
            Fill(c, SKRect.Create(x + 1f, plate.MidY - 2f, 4f, 1f), PassportInk.Mix(ink.TierFill[(int)tier], SKColors.White, 0.6f));
            Text(c, $"{mine.Count(p => p.Unlocked)}/{mine.Count}", x + 9f, plate.MidY, fonts.Big, T.Ink, slot - 10f);
            x += slot;
        }
    }

    // ── The tabs ──

    private static List<SKRect> Tabs(SKCanvas c, SKRect book, AchievementsScene scene, PassportInk ink)
    {
        var hits = new List<SKRect>();
        var pitch = MathF.Min(25f, MathF.Floor((book.Height - 8f) / Categories.Count));
        for (var i = 0; i < Categories.Count; i++)
        {
            var on = i == scene.Category;
            var tab = new SKRect(book.Right - 4f, book.Top + 4f + i * pitch, book.Right + (on ? TabsWidth : TabsWidth - 4f), book.Top + 2f + (i + 1) * pitch);
            hits.Add(new SKRect(book.Right, tab.Top, book.Right + TabsWidth, tab.Bottom));
            Box(c, tab, on ? T.Cyan : T.TabTop, ink.CoverEdge, 2f);
            if (i >= scene.TabIcons.Count || scene.TabIcons[i] is not { } icon) continue;
            // Every tab shows its item in full colour: the current one stands out by its fill and its reach.
            DrawSprite(c, icon, new SKRect(book.Right, tab.Top + 2f, tab.Right - 2f, tab.Bottom - 2f), null);
        }
        return hits;
    }

    /// <summary>A sprite centred in <paramref name="room"/> (art pixels), one sprite pixel per half art pixel, smaller only when it must.</summary>
    private static void DrawSprite(SKCanvas c, SKImage sprite, SKRect room, SKPaint? paint)
    {
        var scale = 0.5f;
        while (scale > 0.125f && (sprite.Width * scale > room.Width || sprite.Height * scale > room.Height)) scale /= 2f;
        var w = sprite.Width * scale;
        var h = sprite.Height * scale;
        var x = MathF.Round((room.MidX - w / 2f) * 2f) / 2f;
        var y = MathF.Round((room.MidY - h / 2f) * 2f) / 2f;
        c.DrawImage(sprite, SKRect.Create(x, y, w, h), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
    }

    // ── The visa page ──

    private static List<(int Index, SKRect Rect)> Visa(SKCanvas c, SKRect page, AchievementsScene scene, PassportInk ink, Fonts fonts, int step)
    {
        Text(c, "VISA", page.Left + 10f, page.Top + 9f, fonts.Small, ink.Ink, page.Width - 50f);
        Right(c, $"p. {scene.Category + 1:00}", page.Right - 8f, page.Top + 9f, fonts.Small, ink.SoftInk);
        for (var x = page.Left + 6f; x < page.Right - 6f; x += 3f) Fill(c, SKRect.Create(x, page.Top + 15f, 2f, 1f), ink.Rule);

        var hits = new List<(int, SKRect)>();
        var rows = Math.Max(1, (scene.Tiles.Count + Columns - 1) / Columns);
        var top = page.Top + 19f;
        var pitch = MathF.Min(36f, MathF.Floor((page.Bottom - 2f - top) / rows));
        var column = page.Width / Columns;
        var cell = Math.Max(1, step / PassportArt.CellsPerPixel);
        for (var i = 0; i < scene.Tiles.Count; i++)
        {
            var cx = MathF.Round(page.Left + column * (i % Columns + 0.5f));
            var cy = MathF.Round(top + pitch * (i / Columns + 0.5f));
            hits.Add((i, new SKRect(cx - column / 2f, cy - pitch / 2f, cx + column / 2f, cy + pitch / 2f)));
            DrawStamp(c, PassportArt.Stamp(scene.Tiles[i], false), cx, cy, step, cell);
            if (scene.Tiles[i] is { Reward: not null } gives) Chip(c, gives, cx + 9f, cy + MathF.Min(9f, pitch / 2f - 8f), ink);
            if (i == scene.Cursor) Brackets(c, cx, cy, MathF.Min(20f, pitch / 2f + 2f), scene.DetailFocused ? ink.Rule : T.Cyan);
        }
        return hits;
    }

    /// <summary>The mark of a stamp that gives something: a chip of the colour scheme, or a shut one for a secret.</summary>
    private static void Chip(SKCanvas c, AchievementTile tile, float x, float y, PassportInk ink)
    {
        Fill(c, SKRect.Create(x - 1f, y - 1f, 11f, 9f), ink.Paper);
        Fill(c, SKRect.Create(x, y, 9f, 7f), ink.Ink);
        if (tile.Hidden || tile.Scheme is not { } scheme)
        {
            Fill(c, SKRect.Create(x + 1f, y + 1f, 7f, 5f), ink.PaperShade);
            return;
        }
        Fill(c, SKRect.Create(x + 1f, y + 1f, 3f, 5f), scheme.Deck);
        Fill(c, SKRect.Create(x + 4f, y + 1f, 2f, 5f), scheme.Blue);
        Fill(c, SKRect.Create(x + 6f, y + 1f, 2f, 5f), scheme.Cyan);
    }

    /// <summary>A baked stamp centred on an art point, in whole device pixels.</summary>
    private static void DrawStamp(SKCanvas c, SKImage image, float cx, float cy, int step, int cell)
    {
        c.Save();
        c.Scale(1f / step);
        PassportArt.Draw(c, image, cx * step, cy * step, cell);
        c.Restore();
    }

    /// <summary>The cursor: four cyan corner brackets.</summary>
    private static void Brackets(SKCanvas c, float cx, float cy, float half, SKColor color)
    {
        var l = cx - half; var t = cy - half; var r = cx + half; var b = cy + half;
        Fill(c, SKRect.Create(l, t, 6f, 2f), color); Fill(c, SKRect.Create(l, t, 2f, 6f), color);
        Fill(c, SKRect.Create(r - 6f, t, 6f, 2f), color); Fill(c, SKRect.Create(r - 2f, t, 2f, 6f), color);
        Fill(c, SKRect.Create(l, b - 2f, 6f, 2f), color); Fill(c, SKRect.Create(l, b - 6f, 2f, 6f), color);
        Fill(c, SKRect.Create(r - 6f, b - 2f, 6f, 2f), color); Fill(c, SKRect.Create(r - 2f, b - 6f, 2f, 6f), color);
    }

    // ── The note page ──

    private static float Line(SKRect page, int k) => page.Top + 11f + k * RulePitch;

    private static void Rules(SKCanvas c, SKRect page, PassportInk ink)
    {
        for (var y = page.Top + 16f; y < page.Bottom - 2f; y += RulePitch) Fill(c, new SKRect(page.Left + 6f, y, page.Right - 6f, y + 1f), ink.Rule);
    }

    /// <summary>The ruled note on the stamp under the cursor (art pixels).</summary>
    private static void Note(SKCanvas c, SKRect page, AchievementTile? tile, bool focused, PassportInk ink, Fonts fonts, int step, bool alone = false)
    {
        Rules(c, page, ink);
        if (focused)
        {
            Fill(c, new SKRect(page.Left, page.Top, page.Right, page.Top + 2f), T.Cyan);
            Fill(c, new SKRect(page.Left, page.Bottom - 2f, page.Right, page.Bottom), T.Cyan);
            Fill(c, new SKRect(page.Left, page.Top, page.Left + 2f, page.Bottom), T.Cyan);
            Fill(c, new SKRect(page.Right - 2f, page.Top, page.Right, page.Bottom), T.Cyan);
        }
        if (tile is null) return;
        var progress = tile.Progress;
        var definition = progress.Definition;
        var x = page.Left + 10f;
        var full = page.Right - 8f - x;
        var beside = full - 84f; // the text beside the large stamp
        var lines = Count(page);

        // What it gives, as a picture over the page's last line.
        var last = lines - 4;
        if (tile.Reward is { } reward)
        {
            var bottom = Line(page, lines - 1) - 9f;
            var card = new SKRect(x, MathF.Max(Line(page, 6) + 6f, bottom - 78f), page.Right - 8f, bottom);
            Reward(c, card, tile, reward, ink, fonts);
            last = (int)((card.Top - Line(page, 0) - 5f) / RulePitch);
        }

        // The large stamp, tilted like its small one, and the Hardcore stamp by the tier.
        var cell = Math.Max(1, step / PassportArt.CellsPerPixel);
        var sx = page.Right - 44f;
        DrawStamp(c, PassportArt.Stamp(tile, true), sx, page.Top + 52f, step, cell);

        Text(c, tile.Hidden ? "???" : definition.Title, x, Line(page, 0), fonts.Big, ink.Ink, full);

        // The tier's pill, and the category beside it where no banner names it.
        var tier = (int)definition.Tier;
        var name = AchievementBadge.TierName(definition.Tier).ToUpperInvariant();
        var pill = SKRect.Create(x, Line(page, 2) - 5f, MathF.Max(40f, fonts.Small.MeasureFallback(name) + 10f), 10f);
        Box(c, pill, ink.TierFill[tier], ink.TierInk[tier], 2f);
        Centered(c, name, pill.MidX, pill.MidY, fonts.Small, ink.TierPillInk[tier]);
        if (alone && !tile.Hidden) Text(c, Name(definition.Category), pill.Right + 6f, Line(page, 2), fonts.Small, ink.SoftInk, x + beside - pill.Right - 6f);

        if (progress.Unlocked && progress.Hardcore) DrawStamp(c, PassportArt.Hardcore(), x + beside - 14f, Line(page, 2), step, cell);

        // What to do, in the catalog's words.
        var k = 4;
        foreach (var text in Wrap(tile.Hidden ? "Secret achievement." : definition.Description, fonts.Small, beside))
        {
            if (k > last) break;
            Text(c, text, x, Line(page, k), fonts.Small, ink.Ink, beside);
            k++;
        }

        // The day it was stamped, or how far along it is.
        var end = Line(page, lines - 1);
        if (progress.UnlockedAt is { } at)
        {
            Text(c, "Stamped " + at.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture), x, end, fonts.Small, ink.Ink, full);
        }
        else if (!tile.Hidden)
        {
            var count = $"{Number(progress.Value)} / {Number(progress.Target)}";
            Right(c, count, page.Right - 10f, end, fonts.Small, ink.Ink);
            Bar(c, new SKRect(x, end - 2f, page.Right - 16f - MathF.Ceiling(fonts.Small.MeasureFallback(count)), end + 2f), progress, ink);
        }
    }

    /// <summary>
    /// The reward's card: the scene of the colour scheme it gives, its name, and the box in its
    /// colours. A scheme without a scene shows the box in the scene's place; a secret's is shut.
    /// </summary>
    private static void Reward(SKCanvas c, SKRect card, AchievementTile tile, AchievementReward reward, PassportInk ink, Fonts fonts)
    {
        var tier = (int)tile.Progress.Definition.Tier;
        var edge = ink.TierInk[tier];
        Fill(c, card, edge);
        var r = SKRect.Inflate(card, -2f, -2f);
        Fill(c, r, ink.Paper);
        var scheme = tile.Hidden ? null : tile.Scheme;
        var picture = SKRect.Create(r.Left, r.Top, MathF.Min(MathF.Round(r.Height * 16f / 9f), MathF.Round(r.Width * 0.66f)), r.Height);
        if (scheme is null)
        {
            Fill(c, picture, ink.PaperShade);
            Centered(c, "?", picture.MidX, picture.MidY, fonts.Big, edge);
        }
        else if (tile.RewardScene is { } art)
        {
            Fill(c, picture, scheme.Deck);
            var width = MathF.Min(art.Width, art.Height * picture.Width / picture.Height);
            c.DrawImage(art, SKRect.Create((art.Width - width) / 2f, 0, width, art.Height), picture, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
        }
        else Scheme(c, picture, scheme, fonts);
        Fill(c, SKRect.Create(picture.Right, r.Top, 2f, r.Height), edge);

        // Beside it: the tab, the name, and the box under a scene.
        var side = new SKRect(picture.Right + 2f, r.Top, r.Right, r.Bottom);
        Fill(c, new SKRect(side.Left, side.Top, side.Right, side.Top + 12f), ink.TierFill[tier]);
        Fill(c, new SKRect(side.Left, side.Top + 12f, side.Right, side.Top + 13f), edge);
        Centered(c, tile.Progress.Unlocked ? "UNLOCKED" : "REWARD", side.MidX, side.Top + 6f, fonts.Small, ink.TierPillInk[tier]);
        var y = side.Top + 21f;
        foreach (var text in Wrap(tile.Hidden ? "???" : reward.Name, fonts.Small, side.Width - 8f).Take(3))
        {
            Centered(c, text, side.MidX, y, fonts.Small, ink.Ink);
            y += 10f;
        }
        if (scheme is null || tile.RewardScene is null) return;
        var tall = MathF.Min(MathF.Round((side.Width - 6f) / 1.6f), side.Bottom - 3f - (y - 4f));
        if (tall < 18f) return;
        var wide = MathF.Round(tall * 1.6f);
        Scheme(c, SKRect.Create(MathF.Round(side.MidX - wide / 2f), side.Bottom - 3f - tall, wide, tall), scheme, fonts);
    }

    /// <summary>The box in a scheme's colours, on its deck.</summary>
    private static void Scheme(SKCanvas c, SKRect r, ColorTheme scheme, Fonts fonts)
    {
        Fill(c, r, scheme.Deck);
        c.Save();
        c.ClipRect(r);
        var wide = MathF.Max(r.Width, r.Height * 1.6f);
        ThemePreviewPaint.Paint(c, SKRect.Create(r.MidX - wide / 2f, r.MidY - wide / 3.2f, wide, wide / 1.6f), scheme, fonts.Small.Typeface);
        c.Restore();
    }

    /// <summary>How many ruled lines the page holds.</summary>
    private static int Count(SKRect page) => Math.Max(8, (int)((page.Bottom - 2f - (page.Top + 16f)) / RulePitch) + 1);

    /// <summary>The progress: twenty flat segments, inked in the tier's colour once stamped.</summary>
    private static void Bar(SKCanvas c, SKRect r, AchievementProgress progress, PassportInk ink)
    {
        const int segments = 20;
        var lit = progress.Unlocked ? segments
            : progress.Value <= 0 ? 0
            : Math.Clamp((int)Math.Floor(progress.Fraction * segments), 1, segments - 1);
        var on = progress.Unlocked ? ink.TierInk[(int)progress.Definition.Tier] : ink.SoftInk;
        var width = MathF.Floor((r.Width + 1f) / segments) - 1f;
        for (var i = 0; i < segments; i++)
            Fill(c, SKRect.Create(r.Left + i * (width + 1f), r.Top, width, r.Height), i < lit ? on : ink.Rule);
    }

    // ── The page turning ──

    /// <summary>
    /// A flat, stepped page turn: the old page lifts off one side, narrows to the spine, and
    /// lands on the other side over the old page there, the new spread already beneath.
    /// </summary>
    private static void Turning(SKCanvas c, SKRect left, SKRect right, AchievementsScene from, float turn, int direction,
        PassportInk ink, Fonts fonts, int step)
    {
        var forward = direction >= 0;
        var spine = (left.Right + right.Left) / 2f;
        // The side the old page still covers: the one the sheet lands on.
        var landing = forward ? left : right;
        c.Save();
        c.ClipRect(landing);
        Fill(c, landing, ink.Paper);
        if (forward) Visa(c, landing, from, ink, fonts, step);
        else
        {
            var focused = from.Tiles.Count > 0 ? from.Tiles[Math.Clamp(from.Cursor, 0, from.Tiles.Count - 1)] : null;
            Note(c, landing, focused, false, ink, fonts, step);
        }
        c.Restore();

        // The sheet: shrinking over its own side in the first half, growing over the other in the second.
        var page = right.Width;
        SKRect sheet;
        if (turn < 0.5f)
        {
            var w = MathF.Round(page * (1f - turn * 2f));
            sheet = forward ? new SKRect(right.Left, right.Top, right.Left + w, right.Bottom) : new SKRect(left.Right - w, left.Top, left.Right, left.Bottom);
        }
        else
        {
            var w = MathF.Round(page * (turn * 2f - 1f));
            sheet = forward ? new SKRect(left.Right - w, left.Top, left.Right, left.Bottom) : new SKRect(right.Left, right.Top, right.Left + w, right.Bottom);
        }
        if (sheet.Width < 1f) return;
        Fill(c, sheet, ink.PaperShade);
        for (var y = sheet.Top + 16f; y < sheet.Bottom - 2f; y += RulePitch) Fill(c, new SKRect(sheet.Left + 2f, y, sheet.Right - 2f, y + 1f), ink.Rule);
        var edge = MathF.Abs(sheet.Left - spine) < 3f ? sheet.Right - 2f : sheet.Left;
        Fill(c, new SKRect(edge, sheet.Top, edge + 2f, sheet.Bottom), ink.Ink);
    }

    // ── The second screen: the note alone ──

    /// <summary>The note page alone, filling a canvas (the second screen), at whole device pixels per art pixel.</summary>
    public static void PaintDetailScreen(SKCanvas c, SKImageInfo info, AchievementTile? tile, SKTypeface face)
    {
        var step = Math.Max(1, (int)MathF.Round(info.Width / 240f));
        var wa = MathF.Floor(info.Width / (float)step);
        var ha = MathF.Floor(info.Height / (float)step);
        var ink = PassportInk.Current;
        using var fonts = new Fonts(face, step);
        c.Save();
        c.Scale(step);
        var book = new SKRect(0, 0, wa, ha);
        Box(c, book, ink.Cover, ink.CoverEdge, 3f);
        var page = new SKRect(6f, 4f, wa - 6f, ha - 4f);
        Fill(c, page, ink.Paper);
        Note(c, page, tile, false, ink, fonts, step, alone: true);
        c.Restore();
    }

    // ── Flat pixel shapes ──

    private static void Fill(SKCanvas c, SKRect r, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawRect(r, paint);
    }

    /// <summary>A box: an edge with cut corners and a flat fill.</summary>
    private static void Box(SKCanvas c, SKRect r, SKColor fill, SKColor edge, float cut)
    {
        Fill(c, new SKRect(r.Left + cut, r.Top, r.Right - cut, r.Bottom), edge);
        Fill(c, new SKRect(r.Left, r.Top + cut, r.Right, r.Bottom - cut), edge);
        Fill(c, new SKRect(r.Left + cut + 1f, r.Top + 1f, r.Right - cut - 1f, r.Bottom - 1f), fill);
        Fill(c, new SKRect(r.Left + 1f, r.Top + cut + 1f, r.Right - 1f, r.Bottom - cut - 1f), fill);
    }
}
