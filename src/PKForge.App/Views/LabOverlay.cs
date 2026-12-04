using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The laboratory (<see cref="LabScenePaint"/>) that runs while a Pokémon is being created, and
/// shows it once it has been written. With the Animations setting not on Full a plain wait stands
/// there instead, and the page's own notice says what happened.
/// </summary>
internal static class LabOverlay
{
    /// <summary>A Pokémon that has been created and written.</summary>
    internal sealed record Creation(SpriteLook Look, string Name);

    /// <summary>
    /// Runs <paramref name="make"/> behind the scene. It gives the Pokémon once it is written, or
    /// null after saying why there is none: the scene then leaves at once. Says whether the scene
    /// showed the Pokémon.
    /// </summary>
    public static async Task<bool> RunAsync(Grid host, ISpriteService sprites, string waiting, Func<Task<Creation?>> make)
    {
        if (!MotionSetting.Decorative)
        {
            var overlay = LoadingOverlay.Show(host, waiting);
            try { await make(); }
            finally { overlay.Close(); }
            return false;
        }

        EvolutionMon? mon = null;
        var over = false;
        var made = make();
        async Task<string?> ShowAsync()
        {
            if (await made is not { } creation) return null;
            if (over || await EvolutionOverlay.FrontAsync(sprites, creation.Look) is not { } front || over) return null;
            mon = new EvolutionMon(front);
            return $"{creation.Name} was created.";
        }
        StageOverlay.Scene scene = null!;
        scene = new StageOverlay.Scene(LabScenePaint.Length, EvolutionScenePaint.ScaleFor,
            (c, width, height, tick, dot) => LabScenePaint.Draw(c, width, height, mon, scene.Line.Length, tick, scene.Beat, dot),
            "", () => over = true, () => mon?.Dispose())
        {
            HoldAt = LabScenePaint.HoldAt,
            Making = ShowAsync(),
        };
        var played = await StageOverlay.PlayAsync(host, () => Task.FromResult<StageOverlay.Scene?>(scene));
        // The scene can leave first (the page closed, or a question came up): the write still ends here.
        await made;
        return played && mon is not null;
    }
}
