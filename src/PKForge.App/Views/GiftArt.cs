using System.Runtime.CompilerServices;
using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>A picture and the part of it that is drawn; <paramref name="Large"/> when its pixels are twice too fine for a sprite.</summary>
internal sealed record GiftPicture(SKImage Image, SKRect Drawn, bool Large = false);

/// <summary>Mystery Gift's pictures: the artist's bow, the flags, the egg, the items and the games' icons, each read once.</summary>
internal static class GiftArt
{
    private static readonly ConditionalWeakTable<SKBitmap, SKImage> Images = new();

    /// <summary>One image per cached bitmap: turning the ribbon never wraps a sprite again.</summary>
    public static SKImage ImageOf(SKBitmap bitmap)
    {
        if (Images.TryGetValue(bitmap, out var image)) return image;
        bitmap.SetImmutable();
        image = SKImage.FromBitmap(bitmap);
        Images.AddOrUpdate(bitmap, image);
        return image;
    }

    // ── Bundled ────────────────────────────────────────────────────────────

    private static readonly string[] Languages = ["JPN", "ENG", "FRE", "ITA", "GER", "SPA", "KOR", "CHS", "CHT"];
    private static readonly Dictionary<string, SKImage?> Bundled = new(StringComparer.Ordinal);
    private static GiftPicture? _egg;

    /// <summary>Reads the flags, the bow and the egg once, off the UI thread.</summary>
    public static async Task PreloadAsync()
    {
        foreach (var name in Languages.Select(l => "flag-" + l.ToLowerInvariant()).Append("ribbon"))
        {
            lock (Bundled)
                if (Bundled.ContainsKey(name)) continue;
            var image = await ReadAsync($"ui/gift/{name}.png") is { } bitmap ? ImageOf(bitmap) : null;
            lock (Bundled) Bundled[name] = image;
        }
        if (_egg is null && await ReadAsync("ui/items/mystery-egg.png") is { } egg) _egg = new GiftPicture(ImageOf(egg), Opaque(egg));
    }

    private static async Task<SKBitmap?> ReadAsync(string path)
    {
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync(path);
            return SKBitmap.Decode(stream);
        }
        catch (Exception error) when (error is IOException or FileNotFoundException) { return null; }
    }

    private static SKRect Opaque(SKBitmap bitmap)
    {
        var drawn = StoragePaint.OpaqueBounds(bitmap, new SKRectI(0, 0, bitmap.Width, bitmap.Height));
        return drawn.Width > 0 && drawn.Height > 0 ? drawn : SKRect.Create(bitmap.Width, bitmap.Height);
    }

    public static SKImage? Flag(string tag)
    {
        lock (Bundled) return Bundled.GetValueOrDefault("flag-" + tag.ToLowerInvariant());
    }

    /// <summary>The artist's bow.</summary>
    public static SKImage? Bow
    {
        get { lock (Bundled) return Bundled.GetValueOrDefault("ribbon"); }
    }

    public static GiftPicture? Egg => _egg;

    // ── Items ──────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, (GiftPicture? Art, SKColor Colour)> Items = new(StringComparer.Ordinal);
    /// <summary>How many items were read: a picture made of them is out of date when it moves.</summary>
    public static int Version => _version;
    private static int _version;
    private static readonly HashSet<string> ItemsLoading = new(StringComparer.Ordinal);

    /// <summary>An item's picture, or null while it loads or when it has none.</summary>
    public static GiftPicture? Item(string name, Action loaded) => Read(name, loaded).Art;

    /// <summary>The colour an item brings to its ribbon: its most vivid one, darkened.</summary>
    public static SKColor ItemColour(string name, Action loaded) => Read(name, loaded) is { Art: not null } known ? known.Colour : GiftInk.Dyes[0];

    private static (GiftPicture? Art, SKColor Colour) Read(string name, Action loaded)
    {
        lock (Items)
        {
            if (Items.TryGetValue(name, out var known)) return known;
            if (!ItemsLoading.Add(name)) return default;
        }
        _ = Task.Run(async () =>
        {
            GiftPicture? art = null;
            var colour = SKColors.Transparent;
            try
            {
                if (await ItemArt.GetAsync(name) is { } path && File.Exists(path) && SKBitmap.Decode(path) is { } read)
                {
                    var bitmap = Small(read);
                    art = new GiftPicture(ImageOf(bitmap), Opaque(bitmap));
                    colour = Vivid(bitmap);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
            {
                // Offline, or an item without a picture: the gift icon stands in.
            }
            lock (Items)
            {
                Items[name] = (art, colour);
                if (art is not null) _version++;
                ItemsLoading.Remove(name);
            }
            if (art is not null) loaded();
        });
        return default;
    }

    /// <summary>
    /// The newer items' art is drawn four times finer than the box sprites it sits among: those are brought to the
    /// same size once, when read. Sprites of the usual size are left as they are.
    /// </summary>
    internal static SKBitmap Small(SKBitmap art)
    {
        const int usual = 32, side = 26;
        var drawn = Opaque(art);
        var large = Math.Max(drawn.Width, drawn.Height);
        if (large <= usual) return art;
        var (w, h) = (Math.Max(1, (int)MathF.Round(drawn.Width * side / large)), Math.Max(1, (int)MathF.Round(drawn.Height * side / large)));
        using var cut = new SKBitmap(new SKImageInfo((int)drawn.Width, (int)drawn.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(cut)) canvas.DrawBitmap(art, -drawn.Left, -drawn.Top);
        var small = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        cut.ScalePixels(small, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        art.Dispose();
        return small;
    }

    private static SKColor Vivid(SKBitmap bitmap)
    {
        var (best, colour) = (float.MinValue, GiftInk.Dyes[0]);
        foreach (var p in bitmap.Pixels)
        {
            if (p.Alpha <= 128) continue;
            var (high, low) = (Math.Max(p.Red, Math.Max(p.Green, p.Blue)), Math.Min(p.Red, Math.Min(p.Green, p.Blue)));
            var score = high - low - Math.Abs((p.Red + p.Green + p.Blue) / 3f - 130) * 0.5f;
            if (score > best) (best, colour) = (score, p);
        }
        return GiftInk.Mix(colour, GiftInk.Dark, 0.38f);
    }

    // ── Games ──────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, SKImage?> GameIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> GameIconsLoading = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A game's icon without its baked rounded frame, or null while it loads.</summary>
    public static SKImage? GameIcon(string game, Action loaded)
    {
        lock (GameIcons)
        {
            if (GameIcons.TryGetValue(game, out var known)) return known;
            if (!GameIconsLoading.Add(game)) return null;
        }
        _ = Task.Run(async () =>
        {
            SKImage? image = null;
            try
            {
                if (await GameArt.GetIconAsync(game) is { } path)
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null)
                    {
                        // The art's own black rounded border is cut off: the icon sits as a plain square.
                        var cut = (int)Math.Round(bitmap.Width * 0.102);
                        using var whole = SKImage.FromBitmap(bitmap);
                        image = whole.Subset(new SKRectI(cut, cut, bitmap.Width - cut, bitmap.Height - cut));
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            lock (GameIcons)
            {
                GameIcons[game] = image;
                GameIconsLoading.Remove(game);
            }
            if (image is not null) MainThread.BeginInvokeOnMainThread(loaded);
        });
        return null;
    }

    private static readonly Dictionary<string, string> Short = new(StringComparer.Ordinal)
    {
        ["Diamond"] = "D", ["Pearl"] = "P", ["Platinum"] = "Pt", ["HeartGold"] = "HG", ["SoulSilver"] = "SS", ["Black"] = "B", ["White"] = "W", ["Black 2"] = "B2", ["White 2"] = "W2",
        ["Omega Ruby"] = "OR", ["Alpha Sapphire"] = "AS", ["Sun"] = "S", ["Moon"] = "M", ["Ultra Sun"] = "US", ["Ultra Moon"] = "UM", ["Sword"] = "Sw", ["Shield"] = "Sh",
        ["Brilliant Diamond"] = "BD", ["Shining Pearl"] = "SP", ["Legends Arceus"] = "LA", ["Let's Go Pikachu"] = "LGP", ["Let's Go Eevee"] = "LGE", ["Scarlet"] = "S", ["Violet"] = "V", ["Legends Z-A"] = "ZA",
    };

    /// <summary>What a card's games are called: their names for one or two, their initials for more.</summary>
    public static string GamesName(string code) => GamesOf(code) switch
    {
        [] => code, { Count: <= 2 } few => string.Join(", ", few), var many => string.Join(" ", many.Select(g => Short.GetValueOrDefault(g, g))),
    };

    /// <summary>The initials of games named in full, for a narrow place; any other text as it is.</summary>
    public static string Initials(string title)
    {
        var games = title.Split(", ");
        return games.All(Short.ContainsKey) ? string.Join(" ", games.Select(g => Short[g])) : title;
    }

    // Longest first, so "B2W2" is never read as "B2" and "W2".
    private static readonly (string Code, string[] Games)[] GameCodes =
    [
        ("DPPT", ["Diamond", "Pearl", "Platinum"]), ("HGSS", ["HeartGold", "SoulSilver"]), ("B2W2", ["Black 2", "White 2"]),
        ("ORAS", ["Omega Ruby", "Alpha Sapphire"]), ("USUM", ["Ultra Sun", "Ultra Moon"]), ("LGPE", ["Let's Go Pikachu", "Let's Go Eevee"]),
        ("SWSH", ["Sword", "Shield"]), ("BDSP", ["Brilliant Diamond", "Shining Pearl"]), ("BW2", ["Black 2", "White 2"]),
        ("PLA", ["Legends Arceus"]), ("ZA", ["Legends Z-A"]), ("DP", ["Diamond", "Pearl"]), ("PT", ["Platinum"]), ("BW", ["Black", "White"]),
        ("XY", ["X", "Y"]), ("SM", ["Sun", "Moon"]), ("SV", ["Scarlet", "Violet"]),
        ("HG", ["HeartGold"]), ("SS", ["SoulSilver"]), ("B2", ["Black 2"]), ("W2", ["White 2"]), ("OR", ["Omega Ruby"]), ("AS", ["Alpha Sapphire"]),
        ("US", ["Ultra Sun"]), ("UM", ["Ultra Moon"]), ("SW", ["Sword"]), ("SH", ["Shield"]), ("BD", ["Brilliant Diamond"]), ("SP", ["Shining Pearl"]), ("LA", ["Legends Arceus"]),
        ("D", ["Diamond"]), ("P", ["Pearl"]), ("B", ["Black"]), ("W", ["White"]), ("X", ["X"]), ("Y", ["Y"]),
    ];

    /// <summary>The games a card's event file names ("B2W2", "BWB2W2"), as the shelf names them; empty when unknown.</summary>
    public static IReadOnlyList<string> GamesOf(string? code)
    {
        var text = (code ?? "").ToUpperInvariant();
        var games = new List<string>();
        var i = 0;
        while (i < text.Length)
        {
            var match = GameCodes.FirstOrDefault(g => string.CompareOrdinal(text, i, g.Code, 0, g.Code.Length) == 0);
            if (match.Code is null) return [];
            foreach (var game in match.Games)
                if (!games.Contains(game)) games.Add(game);
            i += match.Code.Length;
        }
        return games;
    }
}
