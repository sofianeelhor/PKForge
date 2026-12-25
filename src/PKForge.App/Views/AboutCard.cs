using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the About card shows.</summary>
internal sealed record AboutScene(SKImage? Logo, string Version);

/// <summary>
/// The About window as the app's other menus: the title on a slanted plate over the card's edge,
/// the logo big on the left, the name, the version on a gold tag and the credits on plates on the
/// right, and B Close on the foot.
/// </summary>
internal static class AboutCard
{
    private const float Width = 1200, Height = 722, Logo = 360, Column = 470;
    private const float TitleSize = 44, NameSize = 84, LineSize = 32, VersionSize = 34, CaptionSize = 30, CreditSize = 40, SmallSize = 28, LinkSize = 24;

    private static ColorTheme T => ColorTheme.Current;

    internal const string Site = "github.com/sofianeelhor/pkforge", Tagline = "Pokémon save manager and bank";
    internal static readonly IReadOnlyList<(string What, string Who)> People = [("Developer", "@22sh"), ("Design", "@spritedmistery"), ("Music", "Anti"), ("Sounds", "@leaf.bro")];
    internal static readonly IReadOnlyList<string> Credits = ["Engine: PKHeX · Interface art: PKSM (GPL-3)", "Sprites © Nintendo · Creatures · Game Freak"];

    internal static string Version =>
        $"v{AppInfo.Current.VersionString}{(AppInfo.Current.PackageName?.EndsWith(".debug", StringComparison.OrdinalIgnoreCase) == true ? " · diagnostic" : "")}";

    private static readonly Dictionary<string, SKImage?> Drawn = [];

    /// <summary>The logo pixel for pixel as it was drawn, nothing around it.</summary>
    internal static SKImage? Drawing()
    {
        if (Drawn.TryGetValue(T.Id, out var image)) return image;
        using var file = ThemeLogo.Png() is { } png ? SKBitmap.Decode(png) : null;
        if (file is null) return null;
        // The file holds each of its pixels four times over.
        using var small = new SKBitmap(file.Width / 4, file.Height / 4);
        for (var y = 0; y < small.Height; y++)
            for (var x = 0; x < small.Width; x++) small.SetPixel(x, y, file.GetPixel(x * 4 + 2, y * 4 + 2));
        using var whole = SKImage.FromBitmap(small);
        return Drawn[T.Id] = Kit.SubsetOf(whole, StoragePaint.OpaqueBounds(small, new SKRectI(0, 0, small.Width, small.Height)));
    }

    /// <summary>Paints the card; returns it and the legend's keys, in pixels.</summary>
    public static (SKRect Card, List<(string, SKRect)> Keys) Paint(SKCanvas c, SKImageInfo info, AboutScene scene)
    {
        var unit = info.Width / UiScale.DesignWidth;
        var height = info.Height / unit;
        c.Save();
        c.Scale(unit);
        using (var dim = new SKPaint { Color = MenuPaint.Outline.WithAlpha(160) })
            c.DrawRect(new SKRect(0, 0, UiScale.DesignWidth, height), dim);

        var card = SKRect.Create((UiScale.DesignWidth - Width) / 2, MathF.Max(70, (height - Height) / 2), Width, Height);
        MenuPaint.CardFill(c, card, MenuPaint.FootBand);
        MenuPaint.CardRim(c, card);

        const string title = "About PKForge";
        var plate = new SKRect(card.Left - 22, card.Top - 32, card.Left - 22 + SummaryInk.Width(title, TitleSize) + 90, card.Top + 34);
        MenuPaint.NamePlate(c, plate);
        MenuPaint.Shadowed(c, title, plate.Left + 34, SummaryInk.Center(plate.MidY, TitleSize), TitleSize, Pksm.Ink);

        // The logo, big and straight, with the project's address under it.
        var logoBox = SKRect.Create(card.Left + 55, card.Top + 124, Logo, Logo);
        if (scene.Logo is { } logo)
            c.DrawImage(logo, logoBox, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        const string link = Site;
        SummaryInk.Draw(c, link, logoBox.MidX - SummaryInk.Width(link, LinkSize) / 2, SummaryInk.Center(card.Top + 544, LinkSize), LinkSize, T.Rim);

        var x = card.Left + Column;
        var right = card.Right - 30;
        LevelCard.Outlined(c, "PKForge", x, SummaryInk.Center(card.Top + 92, NameSize), NameSize, Pksm.Ink);
        SummaryInk.Draw(c, Tagline, x, SummaryInk.Center(card.Top + 162, LineSize), LineSize, Pksm.InkSoft);

        // The version on a gold tag.
        var tag = new SKRect(x, card.Top + 204, x + SummaryInk.Width(scene.Version, VersionSize) + 64, card.Top + 252);
        using (var path = MenuPaint.Quad(new(tag.Left + 14, tag.Top), new(tag.Right, tag.Top), new(tag.Right - 14, tag.Bottom), new(tag.Left, tag.Bottom)))
        {
            using (var gold = new SKPaint { Color = MenuPaint.Gold, IsAntialias = true }) c.DrawPathPx(path, gold);
            using var edge = new SKPaint { Color = MenuPaint.Outline, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            c.DrawPathPx(path, edge);
        }
        SummaryInk.Draw(c, scene.Version, tag.Left + 32, SummaryInk.Center(tag.MidY, VersionSize), VersionSize, MenuPaint.Outline);

        // Who made it, on plates: what they did in the dark cap, the name on the plate.
        const float cap = 210;
        void Credit(float top, string caption, string name)
        {
            var box = MenuPaint.Plate(c, new SKRect(x - 20, top, right + 20, top + 64), selected: false, cap: cap);
            var mid = (box.Top + box.Bottom) / 2;
            var cw = SummaryInk.Width(caption, CaptionSize);
            SummaryInk.Draw(c, caption, box.Left + (cap - 14 - cw) / 2, SummaryInk.Center(mid, CaptionSize), CaptionSize, Pksm.InkSoft);
            var fitted = SummaryInk.Fit(name, CreditSize, box.Right - box.Left - cap - 50);
            MenuPaint.Shadowed(c, fitted, box.Left + cap + 14, SummaryInk.Center(mid, CreditSize), CreditSize, Pksm.Ink);
        }
        for (var i = 0; i < People.Count; i++) Credit(card.Top + 282 + i * 68, People[i].What, People[i].Who);

        SummaryInk.Draw(c, SummaryInk.Fit(Credits[0], SmallSize, right - x), x, SummaryInk.Center(card.Top + 578, SmallSize), SmallSize, Pksm.InkSoft);
        SummaryInk.Draw(c, SummaryInk.Fit(Credits[1], SmallSize, right - x), x, SummaryInk.Center(card.Top + 612, SmallSize), SmallSize, Pksm.InkSoft);

        var keys = PromptCard.Legend(c, [("B", "Close")], card.MidX, card.Bottom - MenuPaint.FootBand / 2);
        c.Restore();

        SKRect Px(SKRect r) => new(r.Left * unit, r.Top * unit, r.Right * unit, r.Bottom * unit);
        return (Px(SKRect.Union(card, plate)), [.. keys.Select(k => (k.Item1, Px(k.Item2)))]);
    }
}
