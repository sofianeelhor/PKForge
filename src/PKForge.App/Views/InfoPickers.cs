using PKForge.App.Theme;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The info-rich choosers every editor opens for moves, abilities, held items and types.
/// Rows wear the shared <see cref="InfoKit"/> pieces; legal choices come first with how
/// they are obtained, and a filter chip (Y) flips to the full list. HaX mode starts on
/// the full list. Picking only returns an id: callers apply it through their usual
/// guarded write paths, so Hardcore mode still decides whether anything is written.
/// </summary>
public static class InfoPickers
{
    /// <summary>The facts service registered by the app (null outside the MAUI host).</summary>
    public static IMonInfoService? Info => IPlatformApplication.Current?.Services.GetService<IMonInfoService>();

    private static string NameOf(IReadOnlyList<string> names, int id) =>
        (uint)id < (uint)names.Count && names[id].Length > 0 ? names[id] : $"#{id}";

    // ---------- Moves ----------

    /// <summary>
    /// Move chooser for one mon: type badge, category, power/accuracy/PP per row, legal
    /// moves first tagged "Lv 32 / TM / Egg / Tutor", and a live card with the effect.
    /// </summary>
    /// <param name="species">A pending (unsaved) species edit to learn for, if any.</param>
    public static async Task<PickItem?> ShowMovesAsync(Grid host, string title, IGameDataService data, ISaveEngineSession? session,
        int box, int slot, int? current, int? species = null, int? form = null, bool includeNone = true)
    {
        IReadOnlyList<MoveChoice> choices = [];
        if (session is not null && Info is { } info)
        {
            try { choices = await Task.Run(() => info.GetMoveChoices(session, box, slot, species, form)); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
        if (choices.Count == 0)
        {
            // No facts for this session (none open, or a romhack's own move table): the plain list.
            var plain = Enumerable.Range(includeNone ? 0 : 1, Math.Max(0, data.MoveNames.Count - (includeNone ? 0 : 1)))
                .Where(i => i == 0 || (data.MoveNames[i].Length > 0 && session?.StoresMove(i) != false))
                .Select(i => new PickItem(i, i == 0 ? "(none)" : data.MoveNames[i])).ToList();
            return await PickerMenu.ShowAsync(host, title, plain, current);
        }

        var hasLearnData = choices.Any(c => c.Learn.IsLegal);
        var byId = choices.ToDictionary(c => c.Id);
        var items = new List<PickItem>(choices.Count + 1);
        if (includeNone) items.Add(new PickItem(0, "(none)"));
        foreach (var move in MoveChoiceOrder.Sort(choices.Where(c => (uint)c.Id < (uint)data.MoveNames.Count && data.MoveNames[c.Id].Length > 0),
                     id => NameOf(data.MoveNames, id)))
            items.Add(MoveRow(move, NameOf(data.MoveNames, move.Id), hasLearnData));

        var filter = hasLearnData
            ? new PickerFilter("Legal", "Show all", item => item.Id == 0 || !item.Muted, StartOn: !Services.HaXMode.IsOn)
            : null;
        return await PickerMenu.ShowAsync(host, title, items, current, MovePreview(byId, hasLearnData), filter);
    }

    /// <summary>
    /// One move row. With learn data every row carries its legality mark: legal moves are
    /// tagged "✓ Lv 32 / TM / Egg…" in the learn colour, the rest "Illegal" in red and
    /// muted, so the unfiltered list (Y, or HaX mode) still says which picks are legal. Egg
    /// moves legal only had it hatched are tagged "? If hatched" in amber (still muted: not
    /// legal for its current encounter).
    /// </summary>
    private static PickItem MoveRow(MoveChoice move, string name, bool hasLearnData) =>
        new(move.Id, name, Detail: InfoKit.MoveNumbers(move))
        {
            TypeId = move.Type,
            Category = move.Category,
            // An egg move it could only know by hatching is "possibly legal", in amber, not red.
            Tag = move.Learn.IsLegal ? $"✓ {move.Learn.Label}" : move.Learn.IsLegalIfHatched ? "? If hatched" : hasLearnData ? "Illegal" : null,
            TagColor = move.Learn.IsLegal ? InfoKit.LearnColor(move.Learn.Kind) : move.Learn.IsLegalIfHatched ? UiTokens.Warn : UiTokens.Bad,
            Muted = hasLearnData && !move.Learn.IsLegal,
            Keywords = $"{TypeFacts.Name(move.Type)} {TypeFacts.CategoryName(move.Category)} {move.Learn.Label}" + (move.Learn.IsLegal ? " legal" : ""),
        };

    /// <summary>The card under the move list: name, type + category, numbers, effect, how it is learned.</summary>
    // The card beside the list: the highlighted move's type, numbers, effect and how this Pokémon learns it.
    private static PickerPreview MovePreview(IReadOnlyDictionary<int, MoveChoice> moves, bool hasLearnData)
    {
        PickItem? shown = null;
        return new PickerPreview(null, item => shown = item)
        {
            Paint = (c, r, _) => MoveCard.Paint(c, r, shown?.Name ?? "",
                shown is not null && moves.TryGetValue(shown.Id, out var move) ? move : null, hasLearnData),
        };
    }

    /// <summary>Move rows for a Pokémon that does not exist yet: types, categories and numbers, no learn tags.</summary>
    public static List<PickItem> MoveRows(IGameDataService data, ISaveEngineSession session)
    {
        var rows = new List<PickItem>();
        for (var id = 1; id < data.MoveNames.Count; id++)
        {
            if (data.MoveNames[id].Length == 0) continue;
            rows.Add(Info?.GetMove(session, id) is { } move
                ? MoveRow(move, data.MoveNames[id], hasLearnData: false)
                : new PickItem(id, data.MoveNames[id]));
        }
        return rows;
    }

    // ---------- Species card ----------

    // ---------- Abilities ----------

    /// <summary>
    /// Ability rows: slot tag (1 / 2 / HIDDEN) and the short effect. Outside HaX mode only
    /// the species' own abilities are offered; HaX lists them first, then every other one.
    /// </summary>
    public static List<PickItem> AbilityItems(IGameDataService data, ISaveEngineSession? session, int species, int form)
    {
        var own = session is not null && species > 0
            ? Info?.GetAbilityChoices(session, species, form) ?? session.GetAbilitySlots(species, form)
                .Select(choice => new AbilityChoice(choice.Ability, choice.Slot == 2 ? "Hidden" : $"{choice.Slot + 1}", DexFacts.Ability(choice.Ability) ?? "")).ToList()
            : [];
        var items = own.Select(a => new PickItem(a.Id, NameOf(data.AbilityNames, a.Id), Detail: Blank(a.Effect))
        {
            Tag = a.Slot == "Hidden" ? "Hidden" : $"Slot {a.Slot}",
            TagColor = a.Slot == "Hidden" ? Color.FromArgb("#B8860B") : UiTokens.Blueprint,
            Keywords = a.Slot,
        }).ToList();
        // HaX lifts the legality limit, not the format's: where only the slot is stored, any
        // other pick would silently fall back to the first ability on save.
        if (!Services.HaXMode.IsOn || session is { StoresAnyAbility: false }) return items;

        var seen = own.Select(a => a.Id).ToHashSet();
        var rest = Enumerable.Range(0, data.AbilityNames.Count)
            .Where(id => !seen.Contains(id) && (id == 0 || data.AbilityNames[id].Length > 0))
            .Select(id => new PickItem(id, id == 0 ? "(none)" : data.AbilityNames[id], Detail: Blank(DexFacts.Ability(id)))
            {
                Muted = own.Count > 0,
            })
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase);
        items.AddRange(rest);
        return items;
    }

    // ---------- Held items ----------

    /// <summary>
    /// Held-item rows with sprites and short effects. Items the open game lets a Pokémon
    /// hold come first; a filter chip flips to every item (HaX starts there).
    /// </summary>
    public static Task<PickItem?> ShowHeldItemsAsync(Grid host, string title, IGameDataService data, ISaveEngineSession? session,
        int? current, Func<int, string?> iconFor)
    {
        // The open game's own item table: held items are stored in its id space, and Gen 1-3
        // number items differently from the modern table, so labels and the id written back
        // must both come from it. The modern names only fill in effect descriptions.
        var modern = data.ItemNames;
        var names = session?.GetHeldItemNames() is { Count: > 0 } n ? n : modern;
        var legal = session is not null ? Info?.GetHeldItems(session).ToHashSet() ?? [] : [];

        var items = new List<PickItem>(names.Count) { new(0, "(none)") };
        var rows = new List<PickItem>();
        for (var id = 1; id < names.Count; id++)
        {
            if (names[id].Length == 0) continue;
            var description = DexFacts.Item(names[id]);
            rows.Add(new PickItem(id, names[id], iconFor(id), Blank(description)) { Muted = legal.Count > 0 && !legal.Contains(id) });
        }
        // Holdable first, in the game's id order (it groups balls, berries, plates…).
        items.AddRange(rows.OrderBy(r => r.Muted ? 1 : 0));
        var filter = legal.Count > 0
            ? new PickerFilter("Holdable", "Show all", item => item.Id == 0 || !item.Muted, StartOn: !Services.HaXMode.IsOn)
            : null;
        return PickerMenu.ShowAsync(host, title, items, current, filter: filter);
    }

    // ---------- Types (Tera, Hidden Power) ----------

    /// <summary>
    /// Tera type rows: badge per type and a note when the Tera type matches the Pokémon's
    /// own typing (its STAB on that type rises from 1.5× to 2×).
    /// </summary>
    public static Task<PickItem?> ShowTeraAsync(Grid host, IReadOnlyList<NamedChoice> choices, int current, IReadOnlyList<int> ownTypes)
    {
        var items = choices.Select(c =>
        {
            var own = ownTypes.Contains(c.Id);
            return new PickItem(c.Id, c.Name, Detail: TeraDetail(c.Id, own))
            {
                TypeId = c.Id,
                Tag = own ? "Own type" : c.Id == current ? "Now" : null,
                TagColor = own ? UiTokens.Green : UiTokens.Blueprint,
            };
        }).ToList();
        return PickerMenu.ShowAsync(host, "Tera Type", items, current);
    }

    /// <summary>What the Tera type does for this Pokémon, in one line.</summary>
    public static string TeraDetail(int type, bool matchesOwnType) => type == TypeFacts.Stellar
        ? "One boost per move type: 1.2×, or 2× on its own types"
        : matchesOwnType
            ? $"Matches its own type: {TypeFacts.Name(type)} STAB rises to 2×"
            : $"{TypeFacts.Name(type)} moves gain 1.5× STAB; keeps its own STAB";

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
