using System.Text.RegularExpressions;
using PKForge.Domain;
using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace PKForge.Engine;

public sealed partial class LegalizerService
{
    private const string NothingFound = "No legal combination found for this request in this game.";

    private static GenerationOutcome CannotStore(SaveFile save) =>
        new(false, $"{GameName(save)} cannot store this Pokémon; its species does not exist in this generation.");

    /// <summary>What a search that made nothing says.</summary>
    private GenerationOutcome NotFound(LegalizationResult status, ushort species, GenerationOptions options, SaveFile save) => new(false, status switch
    {
        LegalizationResult.Timeout => GenerationRefusal.TookTooLong,
        LegalizationResult.VersionMismatch => "Engine version mismatch.",
        _ when options.Form is > 0 and var form && PokemonForms.Name(species, form, save.Context) is { Length: > 0 } called =>
            $"PKForge can't make {_strings.specieslist[species]} ({called}) legally in this game.",
        _ => NothingFound,
    }, Searched: status is not (LegalizationResult.Timeout or LegalizationResult.VersionMismatch));

    /// <summary>
    /// The reason a request found nothing: a level under the least the species can have in this game,
    /// else the only thing that was asked. Several things asked at once are not told apart.
    /// </summary>
    public GenerationRefusal? WhyNot(ISaveEngineSession session, GenerationRequest request)
    {
        var asked = new List<BirthChoice>();
        if (request.Level is not null) asked.Add(BirthChoice.Level);
        if (request.Nature is not null) asked.Add(BirthChoice.Nature);
        if (request.Ability is not null) asked.Add(BirthChoice.Ability);
        if (request.Ball is not null) asked.Add(BirthChoice.Ball);
        if (request.Moves is { Count: > 0 }) asked.Add(BirthChoice.Moves);
        if (request.Shiny) asked.Add(BirthChoice.Shiny);

        var save = (session as SaveEngineSession)?.SaveFile;
        var usual = save is null ? 0 : PokemonForms.UsualIn(save, (ushort)request.Species);
        if (request.Form == 0) request = request with { Form = usual };
        if (request.Level is { } level && save is not null && LeastLevel(save, (ushort)request.Species, (byte)request.Form) is { } least && level < least)
            return new(BirthChoice.Level, $"must be at least level {least}.");
        if (asked.Count == 0) return null;
        // A form of its own may be what stops it, too, unless the game has no other.
        if (asked.Count > 1 || request.Form != usual) return new(null, "can't be made with all of these choices.");

        string Named(IReadOnlyList<string> names, int? id) => id is { } i && (uint)i < (uint)names.Count ? names[i] : $"#{id}";
        return new(asked[0], asked[0] switch
        {
            BirthChoice.Level => $"can't be level {request.Level} in this game.",
            BirthChoice.Nature => $"can't have the {Named(_strings.natures, request.Nature)} nature in this game.",
            BirthChoice.Ability => $"can't have {Named(_strings.abilitylist, request.Ability)} in this game.",
            BirthChoice.Ball => $"can't come in {A(Named(_strings.balllist, request.Ball))} in this game.",
            BirthChoice.Moves when request.Moves!.Count == 1 => $"can't know {Named(_strings.movelist, request.Moves[0])} in this game.",
            BirthChoice.Moves => "can't know these moves together in this game.",
            _ => "can't be shiny in this game.",
        });
    }

    /// <summary>The least level a species can have in a save: where it is met, or what it evolves from is met and when that evolves. Null when it is met nowhere.</summary>
    internal static int? LeastLevel(SaveFile save, ushort species, byte form)
    {
        // PKHeX has no evolutions of Luminescent Platinum's own: Brilliant Diamond's, as for what is made there.
        if (save is SAV8BSLuminescent) save = new SAV8BS(save.Data.ToArray());
        if (species == 0 || species > save.MaxSpeciesID) return null;
        var blank = EntityBlank.GetBlank(save);
        (blank.Species, blank.Form, blank.CurrentLevel) = (species, form, 100);
        var tree = EvolutionTree.GetEvolutionTree(save.Context);
        var least = int.MaxValue;
        lock (TrainerGenerationLock)
        {
            var previous = EncounterMovesetGenerator.PriorityList;
            try
            {
                EncounterMovesetGenerator.ResetFilters();
                EncounterMovesetGenerator.OptimizeCriteria(blank, save);
                var versions = GameUtil.GetVersionsWithinRange(blank, save.Context).Where(v => v.Context is not EntityContext.None).ToArray();
                foreach (var met in EncounterMovesetGenerator.GenerateEncounters(blank, save, default, versions))
                {
                    least = Math.Min(least, Reached(tree, species, form, met.Species, met.LevelMin, 0));
                    if (least <= 1) break;
                }
            }
            finally { EncounterMovesetGenerator.PriorityList = previous; }
        }
        return least is int.MaxValue ? null : Math.Clamp(least, 1, 100);
    }

    // The level a species can first have, from one it evolves from met at a level.
    private static int Reached(EvolutionTree tree, ushort species, byte form, ushort met, int level, int depth)
    {
        if (species == met) return level;
        if (depth > 3) return int.MaxValue;
        var node = tree.Reverse.GetReverse(species, form);
        var least = int.MaxValue;
        foreach (var link in new[] { node.First, node.Second })
        {
            if (link.Species == 0) continue;
            var before = Reached(tree, link.Species, link.Form, met, level, depth + 1);
            if (before == int.MaxValue) continue;
            least = Math.Min(least, Math.Max(link.Method.Level, before + link.Method.LevelUp));
        }
        return least;
    }

    public AskedSet? ReadSet(ISaveEngineSession session, string showdownText)
    {
        var set = session is SaveEngineSession engine ? ParseSet(showdownText, engine.SaveFile) : new ShowdownSet(showdownText);
        if (set.Species == 0) return null;
        // PKHeX's reader leaves the ball to Auto-Legality.
        var ball = BallLine().Match(showdownText) is { Success: true } line ? line.Groups[1].Value : null;
        var form = set.Form == 0 && session is SaveEngineSession open ? PokemonForms.UsualIn(open.SaveFile, set.Species) : set.Form;
        return new(set.Species, form, set.Shiny, set.Level, set.Nature is Nature.Random ? null : (int)set.Nature, set.Ability > 0 ? set.Ability : null,
            set.HeldItem, [.. set.Moves.Where(m => m != 0).Select(m => (int)m)], ball,
            set.Level != Experience.MaxLevel || LevelLine().IsMatch(showdownText), set.CanGigantamax);
    }

    [GeneratedRegex(@"^\s*Ball:\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex BallLine();

    [GeneratedRegex(@"^\s*Level:\s*\d+", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex LevelLine();
}
