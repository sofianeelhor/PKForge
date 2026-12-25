using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The Bank's boxes in little, leaning like the open one: a wallpaper, its Pokémon and a number.
/// Each is kept as a picture until its card changes.
/// </summary>
internal sealed class ChipMinis(Action redraw) : IDisposable
{
    public const float Width = 68, Height = 46;

    private readonly Dictionary<int, (BankOverviewCard Card, int Theme, SKImage Image)> _made = [];

    /// <summary>What a box shows in little; <paramref name="complete"/> turns false while some of it still loads.</summary>
    public static BankOverviewCard Card(ISpriteService sprites, Action redraw, int box, IEnumerable<(int Slot, SpriteLook Look)> mons, bool locked, ref bool complete)
    {
        var icons = new SKImage?[IBankService.SlotsPerBox];
        var places = new SKRect?[IBankService.SlotsPerBox];
        var count = 0;
        foreach (var (slot, look) in mons)
        {
            (icons[slot], places[slot]) = BoxOverview.IconOf(sprites, redraw, look, egg: false, ref complete);
            count++;
        }
        var art = BankBoxArt.Art(box, redraw);
        complete &= BankBoxArt.IsReady(box);
        return new BankOverviewCard(box, BankBoxDecor.Label(box), count, locked, LivingDexAutopilot.BankStartBox == box, icons,
            art is { } a ? SpriteImages.Of(a.Art) : null, art?.Average ?? default, BankBoxArt.Tone(box), places);
    }

    /// <summary>A box, its left edge at mid-height and its top at <paramref name="at"/>; faint when it is away or can't be used.</summary>
    public void Draw(ChipArt a, BankOverviewCard card, SKPoint at, bool faint)
    {
        var u = a.Page.Unit;
        if (!_made.TryGetValue(card.Box, out var made) || !ReferenceEquals(made.Card, card) || made.Theme != ColorTheme.Version)
        {
            var info = new SKImageInfo((int)MathF.Ceiling((Width + 24) * u), (int)MathF.Ceiling((Height + 6) * u));
            using var surface = SKSurface.Create(info);
            if (surface is null) return;
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.Scale(u);
            var m = new ChipArt(surface.Canvas, a.Page);
            var t = a.T;
            // Its left at mid-height stands 12 in, its top 3 down.
            float K(float y) => (3 + Height / 2 - y) / 3;
            void Frame(float g, SKColor color) => m.Poly(color, new(12 - g + K(3 - g), 3 - g), new(12 + Width + g + K(3 - g), 3 - g),
                new(12 + Width + g + K(3 + Height + g), 3 + Height + g), new(12 - g + K(3 + Height + g), 3 + Height + g));
            Frame(2, t.Out);
            Frame(1, card.Count > 0 ? t.Lit : t.Mid);
            BankChip.Wallpaper(m, BankBoxArt.Art(card.Box, redraw), BankBoxArt.Tone(card.Box), y => 12 + K(y), Width - 1, 3, 2 + Height);
            // An empty box steps back: its picture row by row, on the very pixels it was drawn.
            if (card.Count == 0)
                for (var y = 3f; y < 3 + Height; y++) m.Rect(ChipArt.Round(12 + K(y)), y, ChipArt.Round(12 + K(y)) + Width, y + 1, t.Plate.WithAlpha(150));
            for (var i = 0; i < card.Icons.Count; i++)
                if (card.Icons[i] is { } icon) Icon(m, icon, card.Places?[i], 12 + K(3 + i / 6 * 9 + 5) + 0.7f + i % 6 * 11, 3 - 1.3f + i / 6 * 9, 1 / 3f);
            if (_made.TryGetValue(card.Box, out var old)) old.Image.Dispose();
            _made[card.Box] = made = (card, ColorTheme.Version, surface.Snapshot());
        }
        using var veil = faint ? new SKPaint { Color = SKColors.White.WithAlpha(90) } : null;
        a.Canvas.DrawImage(made.Image, SKRect.Create(at.X - 12, at.Y - 3, made.Image.Width / u, made.Image.Height / u), ChipArt.Nearest, veil);
    }

    /// <summary>An icon of 40 × 30, <paramref name="k"/> art units to one of its pixels, at a cell's top left.</summary>
    public static void Icon(ChipArt a, SKImage icon, SKRect? place, float x, float y, float k)
    {
        var at = place ?? (icon.Width == 40 && icon.Height == 30 ? new SKRect(0, 0, 40, 30) : Standing(icon));
        var u = a.Page.Unit;
        (x, y) = (MathF.Round(x * u) / u, MathF.Round(y * u) / u);
        a.Canvas.DrawImage(icon, new SKRect(x + at.Left * k, y + at.Top * k, x + at.Right * k, y + at.Bottom * k),
            k < 1 && place is not null ? ChipArt.Soft : ChipArt.Nearest);
        static SKRect Standing(SKImage i)
        {
            var s = MathF.Min(40f / i.Width, 30f / i.Height);
            return SKRect.Create(20 - i.Width * s / 2, 30 - i.Height * s, i.Width * s, i.Height * s);
        }
    }

    /// <summary>A box's number, on its lower left corner.</summary>
    public static void Number(ChipArt a, int box, SKPoint at, bool on)
    {
        var t = a.T;
        var text = $"{box + 1:00}";
        var w = ChipArt.Measure(text);
        var (x, y) = (ChipArt.Round(at.X - Height / 6 - 4), at.Y + Height - 7);
        a.Slab(x + 3, x + w + 9, y, y + 12, on ? t.On : t.Out);
        a.Text(text, x + 4, y + 6, on ? t.OnInk : t.Light ? t.Panel : t.Ink);
    }

    public void Dispose()
    {
        foreach (var (_, _, image) in _made.Values) image.Dispose();
        _made.Clear();
    }
}
