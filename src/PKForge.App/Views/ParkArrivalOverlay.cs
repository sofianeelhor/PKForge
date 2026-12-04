using System.Diagnostics;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The arrival at the Poképark (<see cref="ParkArrivalPaint"/>) played over a page once Pokémon
/// have moved in: they walk in under the park's flower arch, and residents greet them.
/// </summary>
internal static class ParkArrivalOverlay
{
    // A species' walking sprite is downloaded the first time it is seen: not worth a longer wait
    // than this for the newcomers, and hardly any for the residents, who are mostly on disk already.
    private const int NewcomersMs = 900;
    private const int GreetersMs = 300;
    private static Task<ParkGateArt?>? _gate;

    /// <summary>
    /// Plays it for <paramref name="newcomers"/>, already in the roster. Says whether it played:
    /// when it did not (Animations not on Full, the art cannot be read), the caller says what happened.
    /// </summary>
    public static Task<bool> PlayAsync(Grid host, IReadOnlyList<ParkPokemon> newcomers, string line, ISpriteService icons) => StageOverlay.PlayAsync(host, async () =>
    {
        var services = IPlatformApplication.Current!.Services;
        var walkers = services.GetRequiredService<PokeparkSpriteService>();
        var shown = newcomers.Take(ParkArrivalPaint.MaxNewcomers).ToArray();
        if (shown.Length == 0) return null;
        // Whoever lives there already, in no fixed order: not the same ones every time.
        var arrived = newcomers.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var greeters = services.GetRequiredService<PokeparkService>().LoadRoster().Where(p => !arrived.Contains(p.Id) && ParkSprites.Key(p.Species, p.Form, p.Shiny) is not null)
            .OrderBy(_ => Random.Shared.Next()).Take(ParkArrivalPaint.GreetersFor(shown.Length) + 2).ToArray();
        foreach (var mon in shown.Concat(greeters)) walkers.Warm(mon.Species, mon.Form, mon.Shiny, () => { });
        // One that could not be read is tried again the next time.
        if (_gate is null || _gate is { IsCompleted: true } done && (!done.IsCompletedSuccessfully || done.Result is null)) _gate = Task.Run(LoadGateAsync);
        bool Walks(ParkPokemon mon) => walkers.GetFrame(mon.Species, mon.Form, mon.Shiny, ParkPose.Walk, 0, 0) is not null;
        var waited = Stopwatch.StartNew();
        var gate = await _gate;
        if (gate is null) return null;
        // One PMDCollab has not drawn never comes: it is not waited for.
        bool Ready(IEnumerable<ParkPokemon> mons) => mons.All(mon => ParkSprites.Key(mon.Species, mon.Form, mon.Shiny) is null || Walks(mon));
        while (waited.ElapsedMilliseconds < NewcomersMs && !Ready(shown) || waited.ElapsedMilliseconds < GreetersMs && !Ready(greeters)) await Task.Delay(30);

        var stills = new List<PortalMon>();
        ParkArrivalMon Walker(ParkPokemon mon, PortalMon? still) => new((walks, facing, ms) =>
            walkers.GetFrame(mon.Species, mon.Form, mon.Shiny, walks ? ParkPose.Walk : ParkPose.Idle, facing, ms) is { } f
                ? new ParkArrivalFrame(f.Bitmap, f.Source, f.Feet, f.Bounds.Top, walkers.GetScale(mon.Species, mon.Form, mon.Shiny))
                : null, still);
        // A newcomer without a walking sprite comes in as its box icon; a resident without one is not called to the arch.
        var lineUp = shown.Select(mon =>
        {
            PortalMon? still = null;
            using (var icon = BoxGridRenderer.Snapshot(new SlotSummary(0, 0, mon.Species, mon.Name, mon.Shiny, true, mon.Form), icons, bdspStyle: false))
                if (icon is not null) stills.Add(still = new PortalMon(icon));
            return Walker(mon, still);
        }).ToArray();
        // One still loading joins in as soon as it is there.
        var welcome = greeters.OrderByDescending(Walks).Take(ParkArrivalPaint.GreetersFor(shown.Length)).Select(mon => Walker(mon, null)).ToArray();
        return new StageOverlay.Scene(ParkArrivalPaint.Length(shown.Length), EvolutionScenePaint.ScaleFor,
            (c, width, height, tick, dot) => ParkArrivalPaint.Draw(c, width, height, gate, lineUp, welcome, line.Length, tick, dot),
            line, null, () => { foreach (var still in stills) still.Dispose(); });
    });

    /// <summary>The arch off the park's own map; its layers are read once and not kept.</summary>
    private static async Task<ParkGateArt?> LoadGateAsync()
    {
        try
        {
            async Task<SKBitmap> Layer(string name)
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync($"pokepark/park/{name}.png").ConfigureAwait(false);
                return SKBitmap.Decode(stream) ?? throw new InvalidDataException(name);
            }
            using var ground = await Layer("ground").ConfigureAwait(false);
            using var objects = await Layer("objects").ConfigureAwait(false);
            using var depth = await Layer("depth").ConfigureAwait(false);
            return new ParkGateArt(ground, objects, depth);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AppLog.Warn("scene", $"The park's arch could not be read: {error.Message}");
            return null;
        }
    }
}
