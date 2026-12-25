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
/// <param name="DetailFocused">A put the cursor on the sheet: its edges light.</param>
public sealed record AchievementsScene(
    IReadOnlyList<AchievementProgress> All,
    IReadOnlyList<SKImage?> TabIcons,
    int Category,
    IReadOnlyList<AchievementTile> Tiles,
    int Cursor,
    bool DetailFocused);

/// <summary>Where each touch target landed on the last paint, in canvas pixels.</summary>
public sealed record AchievementsHits(
    SKRect Previous,
    SKRect Next,
    IReadOnlyList<SKRect> Tabs,
    IReadOnlyList<(int Index, SKRect Rect)> Tiles,
    SKRect Box,
    SKRect Sheet);

/// <summary>
/// What the achievements screen shares: its categories and their names, and the bar on top, the
/// category on the box banner between its chevrons with the totals per tier beside it. The medal
/// box under it is painted by the app (MedalBoxPaint).
/// </summary>
public static class AchievementsPaint
{
    /// <summary>The art width the bar is drawn for: four device pixels per art pixel on a 1872 wide canvas.</summary>
    public const float ArtWidth = 468f;

    /// <summary>The categories, in tab order.</summary>
    public static IReadOnlyList<AchievementCategory> Categories { get; } = Enum.GetValues<AchievementCategory>();

    /// <summary>Medals per row in the box.</summary>
    public const int Columns = 5;

    /// <summary>The item sprite on each category's plate.</summary>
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

    /// <summary>The bar on top. Returns its chevrons and where it ends, in canvas pixels.</summary>
    public static (SKRect Previous, SKRect Next, float Bottom) PaintHeader(SKCanvas c, SKImageInfo info, AchievementsScene scene, SKTypeface face)
    {
        var step = Step(info.Width);
        var wa = MathF.Floor(info.Width / (float)step);
        var ox = MathF.Floor((info.Width - wa * step) / 2f);
        using var fonts = new Fonts(face, step);
        c.Save();
        c.Translate(ox, 0);
        c.Scale(step);
        var category = Categories[Math.Clamp(scene.Category, 0, Categories.Count - 1)];
        var page = scene.All.Where(p => p.Definition.Category == category).ToList();
        var bannerWidth = MathF.Min(236f, MathF.Floor(wa * 0.5f));
        Banner(c, new SKRect(0, 0, bannerWidth, Header), $"{Name(category).ToUpperInvariant()}  {page.Count(p => p.Unlocked)}/{page.Count}", fonts);
        Totals(c, new SKRect(bannerWidth + 6f, 0, wa, Header), scene.All, fonts);
        c.Restore();
        SKRect Px(SKRect r) => new(ox + r.Left * step, r.Top * step, ox + r.Right * step, r.Bottom * step);
        return (Px(new SKRect(0, 0, 36f, Header)), Px(new SKRect(bannerWidth - 36f, 0, bannerWidth, Header)), Header * step);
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
            c.DrawPathPx(path, fill);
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

    // ── Flat pixel shapes ──

    private static void Fill(SKCanvas c, SKRect r, SKColor color)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        c.DrawRectPx(r, paint);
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
