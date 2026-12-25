using System.Runtime.InteropServices;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A game whose pictures are asked for: a save with the player's own ones, or only a game's name.</summary>
internal readonly record struct CardGame(string? Label, string? OwnKey)
{
    public static CardGame Of(DetectedSave save) => new(save.ArtLabel, save.CustomArtKey);
    public static CardGame Of(string? artLabel) => new(artLabel, null);
}

/// <summary>A picture at the size it is shown, and where its subject stands across it.</summary>
/// <param name="Scale">Art units to one of its pixels.</param>
internal sealed record CardPicture(SKImage Image, float Scale, float Focus)
{
    public float Width => Image.Width * Scale;
    public float Height => Image.Height * Scale;

    /// <summary>Draws it from its top left corner; its own pixels stay whole.</summary>
    public void Draw(ChipArt a, float x, float y) =>
        a.Canvas.DrawImage(Image, SKRect.Create(0, 0, Image.Width, Image.Height), SKRect.Create(ChipArt.Round(x), ChipArt.Round(y), Width, Height), PixelArt.On ? ChipArt.Nearest : ChipArt.Soft);

    public void Middle(ChipArt a, float x, float y) => Draw(a, x - Width / 2, y - Height / 2);
}

/// <summary>
/// The games' banners, covers and logos made ready for the card, once each and off the page's thread.
/// In the Pixel look a banner is drawn on the page's own grid with few colours, as the games' title
/// screens are, so that a Pokémon can stand in front of it; a cover is a small drawing of itself.
/// </summary>
internal static class CardPictures
{
    /// <summary>How many colours a banner keeps in the Pixel look.</summary>
    private const int Colors = 56;
    /// <summary>How many of the large pictures are held at once.</summary>
    private const int Held = 8;

    private readonly record struct Wanted(GameArtKind Kind, CardGame Game, int Width, int Height, bool Pixel, int Version);

    private static readonly Lock Gate = new();
    private static readonly Dictionary<Wanted, CardPicture?> Made = [];
    private static readonly HashSet<Wanted> Making = [];
    private static readonly List<Wanted> Banners = [];
    private static int _version;
    private static ICustomGameArtStore? _followed;

    /// <summary>A banner that covers a place this wide and high; null while it is made, and for a game without one.</summary>
    /// <param name="none">There is none, and none will come.</param>
    public static CardPicture? Banner(CardGame game, float width, float height, Action ready, out bool none) =>
        Of(GameArtKind.Hero, game, (int)MathF.Ceiling(width), (int)MathF.Ceiling(height), ready, out none);

    /// <summary>A game's cover, <paramref name="side"/> art units a side.</summary>
    public static CardPicture? Cover(CardGame game, int side, Action ready, out bool none) => Of(GameArtKind.Cartridge, game, side, side, ready, out none);

    /// <summary>A game's logo, as large as fits.</summary>
    public static CardPicture? Logo(CardGame game, int width, int height, Action ready, out bool none) => Of(GameArtKind.Logo, game, width, height, ready, out none);

    private static CardPicture? Of(GameArtKind kind, CardGame game, int width, int height, Action ready, out bool none)
    {
        none = false;
        if (string.IsNullOrEmpty(game.Label) && game.OwnKey is null) { none = true; return null; }
        Follow();
        var wanted = new Wanted(kind, game, width, height, PixelArt.On, game.OwnKey is null ? 0 : Volatile.Read(ref _version));
        lock (Gate)
        {
            if (Made.TryGetValue(wanted, out var known))
            {
                none = known is null;
                if (kind == GameArtKind.Hero && known is not null) { Banners.Remove(wanted); Banners.Add(wanted); }
                return known;
            }
            if (!Making.Add(wanted)) return null;
        }
        _ = MakeAsync(wanted, ready);
        return null;
    }

    /// <summary>The player changed one of their pictures: they are read again.</summary>
    private static void Follow()
    {
        if (GameArt.Custom is not { } store || ReferenceEquals(store, _followed)) return;
        _followed = store;
        store.Changed += _ => Interlocked.Increment(ref _version);
    }

    private static async Task MakeAsync(Wanted wanted, Action ready)
    {
        CardPicture? made = null;
        try { made = await Task.Run(() => ReadAsync(wanted)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            AppLog.Warn("card", $"A picture of {wanted.Game.Label} could not be read: {error.Message}");
        }
        lock (Gate)
        {
            Made[wanted] = made;
            Making.Remove(wanted);
            if (wanted.Kind == GameArtKind.Hero && made is not null)
            {
                Banners.Add(wanted);
                // The oldest is let go; a page that still draws it keeps it alive until it is done.
                for (; Banners.Count > Held; Banners.RemoveAt(0)) Made.Remove(Banners[0]);
            }
        }
        ready();
    }

    private static async Task<CardPicture?> ReadAsync(Wanted wanted)
    {
        var own = GameArt.CustomPath(wanted.Game.OwnKey, wanted.Kind);
        var path = own ?? (wanted.Game.Label is not { } label ? null : await (wanted.Kind switch
        {
            GameArtKind.Hero => GameArt.GetHeroAsync(label),
            GameArtKind.Logo => GameArt.GetLogoAsync(label),
            _ => GameArt.GetIconAsync(label),
        }));
        if (path is null) return null;
        using var read = SKBitmap.Decode(path);
        if (read is null) return null;
        using var whole = read.ColorType == SKColorType.Rgba8888 && read.AlphaType == SKAlphaType.Premul ? null : read.Copy(SKColorType.Rgba8888);
        var source = whole ?? read;
        return wanted.Kind switch
        {
            GameArtKind.Hero => Hero(source, wanted, own is null ? HeroFocus.Of(wanted.Game.Label) : .5f),
            GameArtKind.Logo => Logo(source, wanted),
            _ => Cover(source, wanted),
        };
    }

    private static CardPicture Hero(SKBitmap source, Wanted wanted, float focus)
    {
        var grow = MathF.Max(wanted.Height / (float)source.Height, wanted.Width / (float)source.Width);
        // On the art grid in the Pixel look; twice as fine in the Smooth one, which is drawn soft.
        var fine = wanted.Pixel ? 1 : 2;
        var (w, h) = ((int)MathF.Ceiling(source.Width * grow * fine), (int)MathF.Ceiling(source.Height * grow * fine));
        using var sized = Fit(source, source.Info.Rect, w, h);
        if (wanted.Pixel) Reduce(sized);
        return new CardPicture(SKImage.FromBitmap(sized), 1f / fine, focus);
    }

    private static void Reduce(SKBitmap bitmap)
    {
        // Red first in memory, so last in the number: the reducer only needs three channels, whichever they are.
        var pixels = MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());
        for (var i = 0; i < pixels.Length; i++) pixels[i] |= 0xFF000000;
        ColorReducer.Reduce(pixels, Colors);
    }

    private static CardPicture Cover(SKBitmap source, Wanted wanted)
    {
        var fine = wanted.Pixel ? 1 : 3;
        var side = Math.Max(source.Width, source.Height);
        var (w, h) = (Math.Max(1, source.Width * wanted.Width * fine / side), Math.Max(1, source.Height * wanted.Width * fine / side));
        using var sized = Fit(source, source.Info.Rect, w, h);
        return new CardPicture(SKImage.FromBitmap(sized), 1f / fine, .5f);
    }

    /// <summary>Logos are drawn as fine as the screen in both looks: their letters would not survive the grid.</summary>
    private static CardPicture? Logo(SKBitmap source, Wanted wanted)
    {
        var drawn = StoragePaint.OpaqueBounds(source, source.Info.Rect, 8);
        if (drawn.IsEmpty) return null;
        var k = MathF.Min(wanted.Width * 3f / drawn.Width, wanted.Height * 3f / drawn.Height);
        using var sized = Fit(source, drawn, Math.Max(1, (int)(drawn.Width * k)), Math.Max(1, (int)(drawn.Height * k)));
        return new CardPicture(SKImage.FromBitmap(sized), 1 / 3f, .5f);
    }

    /// <summary>
    /// A part of a picture at another size. Made smaller, each pixel is the mean of all those it
    /// covers: the usual filters look at a few of them only, and thin lines break.
    /// </summary>
    private static SKBitmap Fit(SKBitmap source, SKRectI from, int width, int height)
    {
        var made = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (width > from.Width || height > from.Height)
        {
            using var canvas = new SKCanvas(made);
            canvas.Clear(SKColors.Transparent);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, from, new SKRect(0, 0, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
            return made;
        }
        var (columns, rows) = (Shares(from.Width, width), Shares(from.Height, height));
        // Across first, then down.
        var across = new float[width * from.Height * 4];
        var read = source.GetPixelSpan();
        for (var y = 0; y < from.Height; y++)
        {
            var line = read[((from.Top + y) * source.RowBytes + from.Left * 4)..];
            for (var x = 0; x < width; x++)
                foreach (var (at, share) in columns[x])
                    for (var c = 0; c < 4; c++) across[(y * width + x) * 4 + c] += line[at * 4 + c] * share;
        }
        var written = made.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            var line = written[(y * made.RowBytes)..];
            for (var x = 0; x < width; x++)
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0f;
                    foreach (var (at, share) in rows[y]) sum += across[(at * width + x) * 4 + c] * share;
                    line[x * 4 + c] = (byte)Math.Clamp(sum + .5f, 0, 255);
                }
        }
        return made;
    }

    /// <summary>Which pixels each of the new ones covers, and how much of it each one is.</summary>
    private static (int At, float Share)[][] Shares(int from, int to)
    {
        var step = from / (float)to;
        var shares = new (int, float)[to][];
        for (var i = 0; i < to; i++)
        {
            var (a, b) = (i * step, MathF.Min(from, (i + 1) * step));
            var parts = new List<(int, float)>();
            for (var at = (int)a; at < b && at < from; at++)
                if (MathF.Min(b, at + 1) - MathF.Max(a, at) is > 0.0001f and var part) parts.Add((at, part / (b - a)));
            shares[i] = [.. parts];
        }
        return shares;
    }
}
