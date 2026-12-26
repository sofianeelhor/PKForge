using CommunityToolkit.Mvvm.ComponentModel;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>Bundled SteamGridDB art (fetched at build time), keyed by PKHeX game-name slug.</summary>
public static class GameArt
{
    // Bumped whenever bundled art changes so on-device caches never serve stale images.
    private const string AssetVersion = "v12";
    public static Task<string?> GetIconAsync(string gameLabel) => GetAsync("gameart", gameLabel);
    public static Task<string?> GetHeroAsync(string gameLabel) => GetAsync("gamehero", HeroFocus.BannerOf(gameLabel));
    public static Task<string?> GetLogoAsync(string gameLabel) => GetAsync("gamelogo", gameLabel);

    /// <summary>The player's own art (its card > Look).</summary>
    public static ICustomGameArtStore? Custom => IPlatformApplication.Current?.Services.GetService<ICustomGameArtStore>();

    /// <summary>A save's cartridge art: the player's own image, else the bundled art of its game.</summary>
    public static async Task<string?> GetIconAsync(DetectedSave save) =>
        CustomPath(save.CustomArtKey, GameArtKind.Cartridge) ?? (save.ArtLabel is { } art ? await GetIconAsync(art) : null);

    /// <summary>A save's title logo: the player's own image, else the bundled logo of its game.</summary>
    public static async Task<string?> GetLogoAsync(DetectedSave save) =>
        CustomPath(save.CustomArtKey, GameArtKind.Logo) ?? (save.ArtLabel is { } art ? await GetLogoAsync(art) : null);

    /// <summary>A save's wide banner: only the player's own (bundled heroes crop badly, see GameHeroBackdrop).</summary>
    public static string? GetHero(DetectedSave save) => CustomPath(save.CustomArtKey, GameArtKind.Hero);

    /// <summary>
    /// The player's image as a cache copy named after its write time: image views cache by path,
    /// so a replaced image gets a new path and is never served stale.
    /// </summary>
    public static string? CustomPath(string? key, GameArtKind kind)
    {
        if (Custom?.PathOf(key, kind) is not { } source) return null;
        try
        {
            var stamp = File.GetLastWriteTimeUtc(source).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var cache = Path.Combine(FileSystem.CacheDirectory, $"custom-art-{key}-{CustomGameArt.NameOf(kind)}-{stamp}.png");
            if (!File.Exists(cache)) File.Copy(source, cache, overwrite: true);
            return cache;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null; // the default art stands in
        }
    }

    private static async Task<string?> GetAsync(string folder, string gameLabel)
    {
        const string prefix = "Pokémon ";
        var name = gameLabel.StartsWith(prefix, StringComparison.Ordinal) ? gameLabel[prefix.Length..] : gameLabel;
        // The Japanese Green and the Blue sold elsewhere are one game to the save, and share their art.
        if (name is "Green (JP)" or "Green" or "Blue (INT)") name = "Blue [INT]/Green [JP]";
        // A pair the save cannot split ("FireRed / LeafGreen") uses its own art when bundled,
        // else the first game's, so an unchosen edition never loses its cartridge.
        return await GetBySlugAsync(folder, HeroFocus.SlugOf(name))
            ?? (name.Split(" / ") is [var first, _] ? await GetBySlugAsync(folder, HeroFocus.SlugOf(first)) : null);
    }

    /// <summary>Removes, once per version of the art, the copies that earlier ones left in the cache. Any thread but the UI's.</summary>
    public static void SweepOldCopies()
    {
        const string key = "pkforge.game-art.swept";
        if (Preferences.Default.Get(key, "") == AssetVersion) return;
        if (PictureCopies.Sweep(FileSystem.CacheDirectory, ["gameart", "gamehero", "gamelogo"], AssetVersion)) Preferences.Default.Set(key, AssetVersion);
    }

    private static async Task<string?> GetBySlugAsync(string folder, string slug)
    {
        var cache = Path.Combine(FileSystem.CacheDirectory, $"{folder}-{AssetVersion}-{slug}.png");
        if (File.Exists(cache)) return cache;
        try
        {
            // Written aside, then moved: of two that ask at once, neither reads half a picture or takes it for none.
            var part = $"{cache}.{Guid.NewGuid():N}";
            await using (var asset = await FileSystem.OpenAppPackageFileAsync($"{folder}/{slug}.png"))
            await using (var output = File.Create(part))
                await asset.CopyToAsync(output);
            File.Move(part, cache, overwrite: true);
            return cache;
        }
        catch
        {
            return null; // no bundled art for this game
        }
    }
}

/// <summary>
/// The second screen's inputs. <see cref="Routes"/> decides WHO owns the lower display
/// (the foreground page or overlay, see <see cref="SecondScreenOwner"/>); the properties
/// below are only the owners' payloads, read while their owner is on top. A stale payload
/// can therefore never show: leaving a surface releases its claim and the screen follows.
/// </summary>
public partial class SecondScreenState : ObservableObject
{
    public SecondScreenState()
    {
        Routes.Changed += () => Owner = Routes.Current;
    }

    /// <summary>The ownership stack pages and overlays claim and release.</summary>
    public SecondScreenRoutes Routes { get; } = new();

    /// <summary>The top claim's owner; the lower screen is a pure function of it.</summary>
    [ObservableProperty] private SecondScreenOwner _owner;

    /// <summary>Home's payload: the shelf's highlighted game (hero art).</summary>
    [ObservableProperty] private DetectedSave? _previewGame;

    /// <summary>Home's payload while its cursor is on one of its buttons: that button's title (see HomeTitleView).</summary>
    [ObservableProperty] private string? _previewTitle;

    /// <summary>The Pokédex picker's payload: its highlighted species.</summary>
    [ObservableProperty] private int? _previewSpecies;

    /// <summary>The Bank's payload: the mon under its cursor, decoded for the inspector
    /// (null summary = the empty-slot card). One record so the screen never sees half an update.</summary>
    [ObservableProperty] private InspectorContent? _inspected;

    /// <summary>The Bank's own lower screen: the Pokémon's stats and moves, or every box.</summary>
    [ObservableProperty] private Views.BankLower? _bankLower;

    /// <summary>What the box page does when the lower screen asks to make the Pokémon under its cursor legal.</summary>
    public Func<Task>? LegalizeShown { get; set; }

    /// <summary>The full-screen summary's payload: the box it walks and the mon it shows.</summary>
    [ObservableProperty] private SummaryOverview? _overview;

    /// <summary>The inspector's page; SELECT in the Bank and the tabs on the lower screen turn it.</summary>
    [ObservableProperty] private SummaryPage _inspectorPage;

    /// <summary>The Living Dex Autopilot's lower screen: the whole dex of the place that receives.</summary>
    [ObservableProperty] private Views.ILowerPage? _autopilotLower;

    /// <summary>The compare screen's payload: the side it has in focus, for the inspector. Its own
    /// field, so the Bank's <see cref="Inspected"/> is still there when the comparison closes.</summary>
    [ObservableProperty] private InspectorContent? _compared;

    /// <summary>The achievements screen's payload: the badge under its cursor.</summary>
    [ObservableProperty] private PKForge.Chrome.AchievementTile? _achievement;

    /// <summary>Create a Pokémon's payload: what its cursor is on.</summary>
    [ObservableProperty] private CreateLower? _createLower;

    /// <summary>The Hall of Fame museum's payload: the hall under its cursor, painted in the rect it is given.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _museumLower;

    /// <summary>The Day Care's payload: its egg, painted in the rect it is given.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _daycareLower;

    /// <summary>Mystery Gift's payload: the chosen card, or the opened card's stats, painted in the rect it is given.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _giftLower;

    /// <summary>The save's Hall of Fame payload: the ground under the victories, painted in the rect it is given.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _hallLower;

    /// <summary>The Item Bank's payload: a card it paints in the rect it is given.</summary>
    [ObservableProperty] private Views.ILowerPage? _itemLower;

    /// <summary>The living dex's lower screen: the family of the Pokémon under its cursor.</summary>
    [ObservableProperty] private Views.ILowerPage? _dexLower;

    /// <summary>The lower screen of a trip to another game: the drawings it leaves behind.</summary>
    [ObservableProperty] private Views.ILowerPage? _tripLower;

    /// <summary>The restore points' lower screen: the team of the moment under their cursor.</summary>
    [ObservableProperty] private Views.ILowerPage? _restoreLower;

    /// <summary>The lower screen of the page opened over another one.</summary>
    [ObservableProperty] private Views.ILowerPage? _pageLower;

    /// <summary>The page the top screen's owner draws below by itself, touch included; null for every other owner.</summary>
    public Views.ILowerPage? OwnLower => Owner switch
    {
        SecondScreenOwner.Bank => BankLower,
        SecondScreenOwner.ItemBank => ItemLower,
        SecondScreenOwner.LivingDex => DexLower,
        SecondScreenOwner.Autopilot => AutopilotLower,
        SecondScreenOwner.Trip => TripLower,
        SecondScreenOwner.RestorePoints => RestoreLower,
        SecondScreenOwner.Page => PageLower,
        _ => null,
    };

    /// <summary>The byte editor's payload: the selected byte's card, painted in the rect it is given.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _bytesLower;

    /// <summary>Save data's payload: the game's banner and the save's story, painted over the whole screen.</summary>
    [ObservableProperty] private Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? _saveDataLower;
}

/// <summary>What Create a Pokémon shows below: a card it paints in the rect it is given, or the species' entry when there is none.</summary>
public sealed record CreateLower(int Species, Action<SkiaSharp.SKCanvas, SkiaSharp.SKRect>? Paint);

/// <summary>What the inspector shows for a surface that drives it: the mon (null = empty slot),
/// whether its legality verdict is still being computed, and the context line.</summary>
public sealed record InspectorContent(MonSummary? Summary, bool LegalityPending, string? Caption);

/// <summary>One occupied slot's icon on the summary's box overview.</summary>
public sealed record SlotIcon(int Species, int Form, bool Shiny, bool HasItem = false, SpriteTraits Traits = default)
{
    public SpriteLook Look => new(Species, Form, Shiny, Traits);
}

/// <summary>The box the full-screen summary walks, drawn on the lower screen while the top
/// screen shows the details: every slot's icon and the mon being viewed.</summary>
public sealed record SummaryOverview(string Context, int Count, int Slot, IReadOnlyList<SlotIcon?> Icons, int Position, int Total);
