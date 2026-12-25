using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// "How do I get this?" - the whole answer, no save required.
///
/// Pick a species, then a game: the first screen lists every mainline game grouped by
/// generation, each with how many ways it offers (or that it cannot be obtained there).
/// Choosing a game opens its cards, grouped by kind, with repeated sightings of the
/// same place collapsed into one card so a 250-entry game stays readable. When a save
/// is open, its own game is flagged and CATCH materializes a legal Pokémon from the
/// highlighted card into the first empty slot through the usual backed-up write; for
/// any other game the cards stay informational.
/// </summary>
public static class EncounterGallery
{
    private static (IGameDataService Data, ISpriteService Sprites, IEncounterLookup Lookup)? Services() =>
        IPlatformApplication.Current?.Services is { } all && all.GetService<IGameDataService>() is { } data
        && all.GetService<ISpriteService>() is { } sprites && all.GetService<IEncounterLookup>() is { } lookup ? (data, sprites, lookup) : null;

    /// <summary>
    /// The open save's own game: "how do I get this in the game I am editing?". The window can turn
    /// to every other game.
    /// </summary>
    public static async Task ShowGameScopedAsync(Grid host, BoxBrowserViewModel? viewModel, ISaveEngineSession session, Action repaint)
    {
        if (Services() is not { } s) return;
        int? last = null;
        while (await PokedexPicker.ShowAsync(host, s.Data, session, last) is { } species)
        {
            last = species.Id;
            var (form, cancelled) = await PickFormAsync(host, session, species.Id);
            if (cancelled) continue;
            if (!await HowToGetWindow.ShowAsync(host, s.Sprites, s.Lookup, viewModel, session, session, species.Id, form, everyGame: false, another: true)) break;
        }
        repaint();
    }

    /// <summary>The same for a species already chosen (the Pokédex's action).</summary>
    public static async Task ShowForSpeciesAsync(Grid host, BoxBrowserViewModel? viewModel, ISaveEngineSession session, int species, int form, Action repaint)
    {
        if (Services() is not { } s) return;
        await HowToGetWindow.ShowAsync(host, s.Sprites, s.Lookup, viewModel, session, session, species, form, everyGame: false, another: false);
        repaint();
    }

    internal static async Task<(int Form, bool Cancelled)> PickFormAsync(Grid host, ISaveEngineSession session, int species)
    {
        var form = await FormWindow.ShowAsync(host, session, species, SpeciesName(species));
        return (form ?? 0, form is null);
    }

    /// <summary>Every game's answer for a species already chosen: the living dex's action.</summary>
    public static async Task ShowAllGamesForSpeciesAsync(Grid host, BoxBrowserViewModel? viewModel, ISaveEngineSession? session, int species, Action repaint)
    {
        if (Services() is not { } s) return;
        var form = 0;
        if (session is not null)
        {
            (form, var cancelled) = await PickFormAsync(host, session, species);
            if (cancelled) return;
        }
        await HowToGetWindow.ShowAsync(host, s.Sprites, s.Lookup, viewModel, session, session, species, form, everyGame: true, another: false);
        repaint();
    }

    /// <summary>
    /// Every game's answer, and which of them the open save can catch from. Two sources, one
    /// answer: the games that save can be are one "this save" entry carrying the save's own union
    /// list (the only list CATCH indices line up with); every other game comes from the save-free
    /// lookup and stays informational.
    /// </summary>
    internal static (List<GameEncounterListing> Listings, HashSet<int> Catchable) ListingsOf(IEncounterLookup lookup, ISaveEngineSession? session, int species, int form)
    {
        var catchable = new HashSet<int>();
        var all = lookup.Describe(species, form).ToList();
        if (session?.GameNames is not { Count: > 0 } names) return (all, catchable);
        var matching = Enumerable.Range(0, all.Count).Where(i => names.Contains(all[i].GameName)).ToList();
        if (matching.Count == 0) return (all, catchable);

        var union = session.GetEncounterCards(species, form);
        var label = string.Join(" / ", matching.Select(i => all[i].GameName));
        foreach (var index in matching.OrderByDescending(i => i))
            all.RemoveAt(index);
        all.Insert(0, new GameEncounterListing(label, session.Generation, union.Count > 0, union));
        catchable.Add(0);
        return (all, catchable);
    }

    /// <summary>One way to get a species in a game, repeated sightings of a place counted as one.</summary>
    /// <param name="Detail">What the title does not say; null when there is nothing more.</param>
    /// <param name="Note">Why it may come later in the open save's story.</param>
    /// <param name="Index">The encounter CATCH places.</param>
    internal sealed record Way(string Title, string Under, string? Detail, string? Note, EncounterCard Card, int Index);

    /// <summary>Asks, then places a way's Pokémon in the open box's first empty slot. True when it was placed.</summary>
    internal static async Task<bool> CatchAsync(Grid host, BoxBrowserViewModel viewModel, Way way, int species, int form)
    {
        var card = way.Card;
        var where = string.IsNullOrEmpty(card.Location) ? card.Kind.ToLowerInvariant() : card.Location;
        var later = way.Note is { } note ? $"\nProbably not reachable yet: {note}." : "";
        if (!await PadMenu.ConfirmAsync(host, "Catch this encounter?", $"Into this box's first empty slot ({card.Kind.ToLowerInvariant()}, {where}).{later}", "Catch")) return false;
        return await PlaceAsync(viewModel, card, way.Index, species, form);
    }

    private static async Task<bool> PlaceAsync(BoxBrowserViewModel viewModel, EncounterCard card, int index, int species, int form)
    {
        if (viewModel.FreeSlot() is not { } target)
        {
            viewModel.Status = "No empty slot in this box for the encounter.";
            return false;
        }
        // A refusal has said why: nothing was caught.
        if (!await viewModel.RunMutationAsync(s => s.PlaceEncounter(species, form, index, target.Box, target.Slot), target.Slot, action: SaveAction.CreateMon, lands: target)) return false;
        viewModel.Status = $"Caught · {SpeciesName(species)} · {(string.IsNullOrEmpty(card.Location) ? card.Kind : card.Location)}";
        return true;
    }

    /// <summary>The species' name as the games spell it.</summary>
    internal static string SpeciesName(int species)
    {
        var names = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames;
        return names is not null && (uint)species < (uint)names.Count ? names[species] : $"#{species}";
    }

    // ── A game's ways ──────────────────────────────────────────────────────────

    /// <summary>One way as it shows: the encounter it stands for, and every card it covers.</summary>
    private sealed record CardGroup(EncounterCard Card, IReadOnlyList<int> Indices, bool SameMethod);

    /// <param name="progress">The open save's badges: ways beyond them are marked "later", an estimate
    /// (<see cref="EncounterReach"/>). Null for another game's.</param>
    internal static IReadOnlyList<Way> WaysOf(GameEncounterListing listing, SaveBadges? progress) =>
        [.. Collapse(listing.Cards)
            .OrderBy(g => Rank(g.Card.Kind)).ThenBy(g => g.Card.LevelMin).ThenBy(g => g.Card.Location, StringComparer.Ordinal)
            .Select(g => new Way(Place(g.Card), UnderOf(g, progress), DetailOf(g.Card), NoteOf(g.Card, progress), g.Card, g.Indices[0]))];

    /// <summary>
    /// Collapses repeated sightings: one card per (kind, place) with the full level
    /// span. Scarlet/Violet list the same area once per spawn band, which turned a
    /// single species into 250 cards; this keeps the wall readable while remembering
    /// the underlying indices so CATCH places the first real entry of the group.
    /// </summary>
    private static List<CardGroup> Collapse(IReadOnlyList<EncounterCard> cards)
    {
        var groups = new List<CardGroup>();
        var byKey = new Dictionary<(string Kind, string Location), (int Index, List<int> Indices)>();
        foreach (var (card, index) in cards.Select((c, i) => (c, i)))
        {
            var key = (card.Kind, card.Location);
            if (byKey.TryGetValue(key, out var found))
            {
                found.Indices.Add(index);
                var merged = found.Index >= 0 ? groups[found.Index] : null;
                if (merged is not null)
                {
                    groups[found.Index] = merged with
                    {
                        Card = merged.Card with
                        {
                            LevelMin = Math.Min(merged.Card.LevelMin, card.LevelMin),
                            LevelMax = Math.Max(merged.Card.LevelMax, card.LevelMax),
                            ShinyGuaranteed = merged.Card.ShinyGuaranteed || card.ShinyGuaranteed,
                            ShinyLocked = merged.Card.ShinyLocked && card.ShinyLocked,
                        },
                        Indices = found.Indices,
                        SameMethod = merged.SameMethod && merged.Card.Detail == card.Detail,
                    };
                }
                continue;
            }
            var list = new List<int> { index };
            byKey[key] = (groups.Count, list);
            groups.Add(new CardGroup(card, list, SameMethod: true));
        }
        return groups;
    }

    private static int Rank(string kind) => kind switch
    {
        "Egg" => 0, "Wild" => 1, "Static" => 2, "Trade" => 3, "Event" => 4, _ => 5,
    };

    private static string Place(EncounterCard card) =>
        string.IsNullOrEmpty(card.Location) ? HowToGetPaint.KindTitle(card.Kind) : card.Location;

    /// <summary>"Lv. 15-17 · Walking · 3 spots".</summary>
    private static string UnderOf(CardGroup group, SaveBadges? progress)
    {
        var card = group.Card;
        var parts = new List<string> { card.LevelMin == card.LevelMax ? $"Lv. {card.LevelMin}" : $"Lv. {card.LevelMin}-{card.LevelMax}" };
        if (group.SameMethod && MethodTag(card.Detail) is { Length: > 0 } method) parts.Add(method);
        if (group.Indices.Count > 1) parts.Add($"{group.Indices.Count} spots");
        if (EncounterReach.Judge(card, progress).Reach == EncounterReachKind.Later) parts.Add("later?");
        return string.Join(" · ", parts);
    }

    /// <summary>No line that only repeats the plate: "Egg" under an "Egg" plate says nothing.</summary>
    private static string? DetailOf(EncounterCard card)
    {
        var place = Place(card);
        string? title = string.IsNullOrWhiteSpace(card.Detail)
            ? string.IsNullOrEmpty(card.Location) ? null : $"{HowToGetPaint.KindTitle(card.Kind)} · {place}"
            : card.Detail;
        return title is not null && (title.Equals(place, StringComparison.OrdinalIgnoreCase)
            || title.Equals(HowToGetPaint.KindTitle(card.Kind), StringComparison.OrdinalIgnoreCase)) ? null : title;
    }

    private static string? NoteOf(EncounterCard card, SaveBadges? progress)
    {
        var reach = EncounterReach.Judge(card, progress);
        return reach.Reach == EncounterReachKind.Later && reach.Note.Length > 0 ? reach.Note : null;
    }

    /// <summary>LongName ("Wild Encounter (Pearl) Walking") minus the shared "(Game)" part.</summary>
    private static string MethodTag(string detail)
    {
        var paren = detail.IndexOf('(');
        if (paren < 0) return string.Empty;
        var close = detail.IndexOf(')', paren);
        if (close < 0 || close + 1 >= detail.Length) return string.Empty;
        return detail[(close + 1)..].Trim();
    }
}
