using System.Globalization;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What a creation is asked on: the window or the page of text it leaves from, and goes back to when it can't be.</summary>
internal interface IBirthSheet
{
    /// <summary>What it shows, the Pokémon left out.</summary>
    BirthStart? Leave(SKImageInfo info);
    /// <summary>Everything asked stays; it says why that Pokémon can't be.</summary>
    void Refuse(GenerationRefusal why, string name);
    /// <summary>Out of sight, while the page covers it.</summary>
    void Hide();
    /// <summary>It is made: the sheet is no longer needed.</summary>
    void LetGo();
}

/// <summary>Turns what the player asked, then what was made, into what the creation tells.</summary>
internal static class BirthPlan
{
    private static readonly int[] LastMove = [0, 165, 251, 354, 467, 559, 621, 728, 826, 919];

    public static Birth Of(IGameDataService data, ISaveEngineSession session, GenerationRequest asked)
    {
        var set = new HashSet<BirthChoice>();
        if (asked.Level is not null) set.Add(BirthChoice.Level);
        if (asked.Nature is not null) set.Add(BirthChoice.Nature);
        if (asked.Ability is not null) set.Add(BirthChoice.Ability);
        if (asked.Ball is not null) set.Add(BirthChoice.Ball);
        if (asked.Moves is { Count: > 0 }) set.Add(BirthChoice.Moves);
        return Of(data, session, set, asked.Species, asked.Form, FormWindow.LookOf(session, asked.Species, asked.Look ?? new(asked.Form, "", 0), asked.Shiny), asked.Level, asked.Nature, asked.Ability,
            0, asked.Moves ?? [], asked.Ball is { } ball ? Named(data.BallNames, ball) : null);
    }

    public static Birth Of(IGameDataService data, ISaveEngineSession session, AskedSet asked) =>
        Of(data, session, asked.Settled, asked.Species, asked.Form,
            FormWindow.LookOf(session, asked.Species, new(asked.Form, "", 0, Gigantamax: asked.Gigantamax), asked.Shiny), asked.Level, asked.Nature, asked.Ability, asked.Item, asked.Moves, asked.Ball);

    /// <summary>A pasted set as the creation window would ask for it.</summary>
    public static GenerationRequest Asked(AskedSet set, IGameDataService data) => new(set.Species, set.SaysLevel ? set.Level : null, set.Shiny, set.Nature, set.Ability,
        set.Ball is { } ball && data.BallNames.ToList().FindIndex(b => string.Equals(b, ball, StringComparison.OrdinalIgnoreCase)) is > 0 and var id ? id : null,
        set.Moves.Count > 0 ? set.Moves : null, set.Form, Services.HaXMode.IsOn);

    private static Birth Of(IGameDataService data, ISaveEngineSession session, IReadOnlySet<BirthChoice> set, int species, int form, SpriteLook look,
        int? level, int? nature, int? ability, int item, IReadOnlyList<int> moves, string? ball)
    {
        var generation = session.Generation;
        var classic = generation is 1 or 2;
        var name = Named(data.SpeciesNames, species);
        var types = InfoPickers.Info?.GetSpeciesCard(session, species, look.Form)?.Types ?? session.GetSpeciesTypes(species);
        var most = classic ? 15 : 31;
        var draft = new MonSummary(species, form, name, "", "", false, look.Shiny, -1, level ?? 0, types, generation, "", "", null, null,
            nature, classic ? null : nature is { } n ? Named(data.NatureNames, n) : "", ability, classic ? null : ability is { } a ? Named(data.AbilityNames, a) : "", null,
            item, item > 0 ? Named(data.ItemNames, item) : null, null, 0, ball ?? "", 0, null, [], [], [], [], [], new TrainingCaps(most, classic ? 65535 : 252), null, null, null, null,
            [.. moves.Select(id => InfoPickers.Info?.GetMove(session, id) is { } m
                ? new SummaryMove(id, Named(data.MoveNames, id), m.Type, m.Category, m.Power, m.Accuracy, m.PP, m.PP, 0, m.Effect)
                : new SummaryMove(id, Named(data.MoveNames, id), 0, MoveCategory.Status, 0, 0, 0, 0, 0, ""))],
            [], null, 0, 0, [], null, []);

        var steps = BirthStep.For(generation, set);
        var abilities = steps.Any(s => s is { Choice: BirthChoice.Ability, Set: false }) ? InfoPickers.AbilityItems(data, session, species, form).Select(x => x.Name).ToArray() : [];
        var balls = data.BallNames.Skip(1).Take(16).Where(b => b.Length > 0).ToArray();
        var last = generation < LastMove.Length ? LastMove[generation] : LastMove[^1];
        static string One(IReadOnlyList<string> names, BirthChoice what, int beat) => names.Count == 0 ? "" : names[(int)(BirthArt.Chance(beat, (int)what) * names.Count)];
        BirthValue Value(BirthStep step)
        {
            var (icon, title, text, draw) = step.Choice switch
            {
                BirthChoice.Level => ("px_level", "Level", level?.ToString(CultureInfo.InvariantCulture) ?? "", (Func<int, string>)(j => $"{1 + (int)(BirthArt.Chance(j, 0) * 100)}")),
                BirthChoice.Nature => ("px_nature", "Nature", draft.NatureName ?? "", j => One(data.NatureNames, step.Choice, j)),
                BirthChoice.Ability => ("px_ability", "Ability", draft.AbilityName ?? "", j => One(abilities, step.Choice, j)),
                BirthChoice.Item => ("px_item", "Item", draft.HeldItemName ?? "", _ => ""),
                BirthChoice.Moves => ("art_moves", "Moves", string.Join(", ", draft.Moves.Select(m => m.Name)),
                    j => string.Join(", ", Enumerable.Range(0, 2).Select(k => Named(data.MoveNames, 1 + (int)(BirthArt.Chance(j, 40 + k) * (last - 1)))))),
                BirthChoice.Ball => ("px_ball", "Ball", ball ?? "", j => One(balls, step.Choice, j)),
                BirthChoice.Ivs => ("art_stats", "IVs", "", j => string.Join(' ', Enumerable.Range(0, 6).Select(k => (int)(BirthArt.Chance(j, 60 + k) * (most + 1))))),
                _ => ("art_achievements", "Ribbons", "", j => Ribbons((int)(BirthArt.Chance(j, 80) * 9), null)),
            };
            return new BirthValue(step, icon, title, draw) { Text = text };
        }
        return new Birth { Name = name, Look = look, Types = types, Draft = draft, Values = [.. steps.Select(Value)], Time = new(steps) };
    }

    /// <summary>It is made: what was still to be drawn is known.</summary>
    public static void Settle(Birth it, MonSummary made)
    {
        it.Made = made;
        foreach (var value in it.Values)
            value.Text = value.Step.Choice switch
            {
                BirthChoice.Level => made.Level.ToString(CultureInfo.InvariantCulture),
                BirthChoice.Nature => made.NatureName ?? "",
                BirthChoice.Ability => made.AbilityName ?? "",
                BirthChoice.Item => made.HeldItemName is { Length: > 0 } item ? item : "None",
                BirthChoice.Moves => string.Join(", ", made.Moves.Select(m => m.Name)),
                BirthChoice.Ball => made.BallName,
                BirthChoice.Ivs => string.Join(' ', made.IVs),
                _ => Ribbons(made.RibbonCount, made.RibbonNames.FirstOrDefault()),
            } is { Length: > 0 } text ? text : value.Text;
    }

    private static string Ribbons(int count, string? only) => count switch { 0 => "None", 1 => only is { Length: > 0 and < 22 } ? only : "1 ribbon", _ => $"{count} ribbons" };

    internal static string Named(IReadOnlyList<string> names, int id) => (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id] : $"#{id}";
}
