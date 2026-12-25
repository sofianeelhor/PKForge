using System.Text.RegularExpressions;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// Manual evolution driven by PKHeX's own per-game evolution tables. Every option is read
/// from <see cref="EvolutionTree"/> for the Pokémon's format, so the list matches what its
/// game allows. Evolving mirrors the game: species/form change, the trade or held item
/// consumed, a default nickname follows the new species, stats recomputed at the same EXP,
/// the ability slot kept, evolution moves offered, the new species registered in the dex, and
/// a trade evolution leaving the mark a real link trade leaves (Gen 6+ handling trainer).
/// <para>Policy: trade evolutions are always offered (that is the gap this fills - the
/// player has no second console); every other method only when its condition is met, or
/// anything in HaX mode.</para>
/// </summary>
public sealed partial class EvolutionService : IEvolutionService
{
    private static readonly Lazy<GameStrings> Strings = new(() => GameInfo.GetStrings("en"));

    /// <summary>The link partner recorded on an untraded Gen 6+ Pokémon when none is given.</summary>
    public const string DefaultTradePartner = "Link Pal";

    private const ushort Karrablast = 588;

    /// <summary>Evolving writes through PKHeX's dex routine only (no handler or record rewrite).</summary>
    private static readonly EntityImportSettings DexOnly =
        new(EntityImportOption.Disable, EntityImportOption.Enable, EntityImportOption.Disable);

    public EvolutionPlan Plan(ISaveEngineSession session, int box, int slot, bool hax)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
            return boundless.PlanEvolution(box, slot, hax);
        const string unsupported = "Evolving is not available for this game yet.";
        if (session is not SaveEngineSession engine)
            return Empty(session.ReadEntity(box, slot), EvolutionBar.Unsupported, unsupported);

        var pk = engine.GetEntity(box, slot);
        var detail = session.ReadEntity(box, slot);
        if (pk.Species == 0) return Empty(detail, EvolutionBar.Empty, "This slot is empty.");
        if (pk.IsEgg) return Empty(detail, EvolutionBar.Egg, "Eggs have to hatch before they can evolve.");
        // PKHeX has no table for it, and what the hack kept of Brilliant Diamond's is not known.
        if (Luminescent.LumiData.IsLumi(engine.SaveFile)) return Empty(detail, EvolutionBar.Unsupported, unsupported);

        var options = Candidates(engine.SaveFile, pk)
            .Select((c, i) => Describe(engine.SaveFile, pk, c, i, hax))
            .ToList();
        var moves = new ushort[4];
        pk.GetMoves(moves);
        return new EvolutionPlan(pk.Species, pk.Form, SpeciesName(pk.Species), detail.Nickname, pk.IsShiny, pk.CurrentLevel,
            pk.Format, moves.Where(m => m != 0).Select(MoveName).ToList(), options,
            options.Count == 0 ? $"{SpeciesName(pk.Species)} does not evolve in this game." : null, new SpriteTraits(Female: pk.Gender == 1))
        {
            Types = PersonalTypes.Of(pk.PersonalInfo), Nicknamed = pk.IsNicknamed, Ability = AbilityOf(pk),
            Bar = options.Count == 0 ? EvolutionBar.NoEvolution : EvolutionBar.None,
        };
    }

    public GenerationOutcome Evolve(ISaveEngineSession session, int box, int slot, EvolutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
            return boundless.Evolve(box, slot, request);
        if (session is not SaveEngineSession engine)
            return new GenerationOutcome(false, "Evolving is not available for this game yet.");
        var sav = engine.SaveFile;
        var original = engine.GetEntity(box, slot);
        if (original.Species == 0 || original.IsEgg) return new GenerationOutcome(false, "Nothing here can evolve.");

        var candidates = Candidates(sav, original);
        if ((uint)request.OptionId >= (uint)candidates.Count)
            return new GenerationOutcome(false, "That evolution is no longer available.");
        var candidate = candidates[request.OptionId];
        var option = Describe(sav, original, candidate, request.OptionId, request.Hax);
        var start = original;
        Met? met = null;
        if (!option.Available && request.MeetCondition)
        {
            met = Meet(sav, original, candidate, Strings.Value.GetItemStrings(original.Context, original.Version));
            if (met is not null)
            {
                start = met.Prepared;
                option = Describe(sav, start, candidate, request.OptionId, request.Hax, met);
            }
        }
        if (!option.Available)
            return new GenerationOutcome(false, option.BlockedReason ?? "That evolution is not possible right now.");

        var fromName = SpeciesName(original.Species);
        var pk = start.Clone();
        Apply(sav, pk, candidate, box == -1 || pk.PartyStatsPresent);
        if (candidate.Method.Method.IsTrade)
            RecordTrade(sav, pk, request.TradePartnerName);
        var left = LearnMoves(pk, option, request, met?.Taught ?? 0);

        // Items: trade/held-item evolutions eat the held item; stones come out of the bag.
        if (IsHeldItemConsumed(candidate.Method.Method)) pk.HeldItem = 0;
        if (IsItemUsed(candidate.Method.Method) && met is not { BagFree: true }) TryConsumeBagItem(sav, candidate.Method.Argument);
        // What it was holding before PKForge gave it another, or took it off, goes back into its hand.
        if (met is { ItemBack: > 0 } && pk.HeldItem == 0) pk.HeldItem = met.ItemBack;

        pk.RefreshChecksum();
        // Meeting the condition must not cost legality: a legal Pokémon stays legal.
        if (start != original && new LegalityAnalysis(original).Valid && !new LegalityAnalysis(pk).Valid)
            return new GenerationOutcome(false, "Meeting the condition would make it illegal here, so nothing was changed.");
        if (box == -1) sav.SetPartySlotAtIndex(pk, slot, DexOnly);
        else sav.SetBoxSlotAtIndex(pk, box, slot, DexOnly);

        var name = pk.IsNicknamed ? pk.Nickname : option.SpeciesName;
        return new GenerationOutcome(true, $"{(original.IsNicknamed ? original.Nickname : fromName)} evolved into {option.SpeciesName}!"
            + (option.ConsumedItem is { } used ? $" {used} was used up." : string.Empty)
            + NoRoom(left, met)
            + (name != option.SpeciesName ? $" It is still called {name}." : string.Empty));
    }

    // ── Candidates ───────────────────────────────────────────────────────────

    internal readonly record struct Candidate(EvolutionMethod Method, ushort Species, byte Form);

    /// <summary>Forward evolutions from PKHeX's table for the entity's context, filtered to the
    /// ones its game actually contains, de-duplicated (tables repeat entries per version).</summary>
    internal static List<Candidate> Candidates(SaveFile sav, PKM pk)
    {
        EvolutionTree tree;
        try { tree = EvolutionTree.GetEvolutionTree(pk.Context); }
        catch (ArgumentOutOfRangeException) { return []; }

        var result = new List<Candidate>();
        foreach (var method in tree.Forward.GetForward(pk.Species, pk.Form).Span)
        {
            if (method.Method is EvolutionType.None or EvolutionType.Invalid or EvolutionType.LevelUpShedinja) continue;
            var form = method.GetDestinationForm(pk.Form);
            if (method.Species == 0 || method.Species > sav.MaxSpeciesID || method.Species > pk.MaxSpeciesID) continue;
            if (!sav.Personal.IsPresentInGame(method.Species, form)) continue;
            if (result.Any(c => c.Species == method.Species && c.Form == form && c.Method.Method == method.Method
                && c.Method.Argument == method.Argument && c.Method.Level == method.Level)) continue;
            result.Add(new Candidate(method, method.Species, form));
        }
        return result;
    }

    // ── Describe (the card) ──────────────────────────────────────────────────

    private static EvolutionOption Describe(SaveFile sav, PKM pk, Candidate c, int id, bool hax, Met? done = null)
    {
        var method = c.Method;
        var items = Strings.Value.GetItemStrings(pk.Context, pk.Version);
        var way = Look(sav, pk, c, items, done is { BagFree: true });
        var available = way.Reason is null || hax;

        // Not met, but PKForge can meet it: show the evolution as it would happen after the
        // changes (level, moves, stats), still marked as not met until the player asks.
        if (!available && Meet(sav, pk, c, items) is { } meet)
        {
            var after = Describe(sav, meet.Prepared, c, id, hax, meet);
            if (after.Available)
                return after with { ConditionMet = false, Available = false, BlockedReason = way.Reason, StatsBefore = StatsOf(pk),
                    MeetCondition = string.Join(", ", meet.Steps), Steps = meet.Steps, Needs = way.Facts, Ask = Ask(sav, pk, c, items),
                    ItemBack = meet.ItemBack > 0 ? ItemName(items, meet.ItemBack) : null };
        }

        var preview = pk.Clone();
        Apply(sav, preview, c, recomputeStats: true);
        var name = SpeciesName(c.Species);
        // The name the game writes, in the Pokémon's own language; the usual spelling when it is only in capitals.
        var nickname = pk.IsNicknamed ? null : string.Equals(preview.Nickname, name, StringComparison.OrdinalIgnoreCase) ? name : preview.Nickname;
        var consumed = IsHeldItemConsumed(method.Method) || IsItemUsed(method.Method) && done is not { BagFree: true } && BagCount(sav, method.Argument) > 0
            ? ItemName(items, method.Argument) : null;
        var untraded = method.Method.IsTrade && pk is IHandlerUpdate && pk.IsUntraded;
        var handler = untraded
            ? $"Recorded as link-traded: {DefaultTradePartner} becomes its handling trainer, then it comes home to you."
            : method.Method.IsTrade && pk.Format >= 6
                ? "Already traded once: its trainer memories stay as they are."
                : null;

        return new EvolutionOption(id, c.Species, c.Form, name, TriggerOf(method.Method), Requirement(pk, method, items),
            way.Reason is null, available, available ? null : way.Reason, consumed, handler, nickname,
            AbilityName(pk), AbilityName(preview), StatsOf(pk), StatsOf(preview), MoveOffers(sav, pk, c),
            FormName: PokemonForms.Name(c.Species, c.Form, sav.Context))
        {
            Types = PersonalTypes.Of(preview.PersonalInfo), Ability = AbilityOf(preview), LevelThen = pk.CurrentLevel,
            MovesThen = MovesOf(sav, pk, done?.Taught ?? 0), Needs = way.Facts, Ask = Ask(sav, pk, c, items),
            Trainer = untraded ? DefaultTradePartner : null, Hint = available ? null : Hint(sav, pk, c, way),
        };
    }

    private static EvolutionAbility? AbilityOf(PKM pk) =>
        pk.Format < 3 ? null : new(pk.Ability, AbilityName(pk), DexFacts.Ability(pk.Ability) ?? "");

    /// <summary>The moves in their real places, a taught one marked.</summary>
    private static List<EvolutionKnownMove> MovesOf(SaveFile sav, PKM pk, ushort taught)
    {
        var known = new List<EvolutionKnownMove>(4);
        for (var i = 0; i < 4; i++)
            if (pk.GetMove(i) is > 0 and var move)
                known.Add(new(i, MoveName(move), MoveFacts.Of(sav, move), pk.GetMovePP(move, PPUps(pk, i)), move == taught));
        return known;
    }

    private static int PPUps(PKM pk, int slot) => slot switch { 0 => pk.Move1_PPUps, 1 => pk.Move2_PPUps, 2 => pk.Move3_PPUps, _ => pk.Move4_PPUps };

    private static EvolutionTrigger TriggerOf(EvolutionType type) => type switch
    {
        EvolutionType.Trade => EvolutionTrigger.Trade,
        EvolutionType.TradeHeldItem => EvolutionTrigger.TradeHoldingItem,
        EvolutionType.TradeShelmetKarrablast => EvolutionTrigger.TradeForPartner,
        EvolutionType.LevelUp or EvolutionType.LevelUpATK or EvolutionType.LevelUpAeqD or EvolutionType.LevelUpDEF
            or EvolutionType.LevelUpECl5 or EvolutionType.LevelUpECgeq5 or EvolutionType.LevelUpNinjask
            or EvolutionType.LevelUpMale or EvolutionType.LevelUpFemale or EvolutionType.LevelUpFormFemale1
            or EvolutionType.LevelUpNatureAmped or EvolutionType.LevelUpNatureLowKey => EvolutionTrigger.LevelUp,
        EvolutionType.LevelUpFriendship or EvolutionType.LevelUpFriendshipMorning or EvolutionType.LevelUpFriendshipNight
            => EvolutionTrigger.Friendship,
        EvolutionType.UseItem or EvolutionType.UseItemMale or EvolutionType.UseItemFemale
            or EvolutionType.UseItemWormhole or EvolutionType.UseItemFullMoon => EvolutionTrigger.UseItem,
        EvolutionType.LevelUpHeldItemDay or EvolutionType.LevelUpHeldItemNight => EvolutionTrigger.LevelUpHoldingItem,
        EvolutionType.LevelUpKnowMove => EvolutionTrigger.LevelUpKnowingMove,
        _ => EvolutionTrigger.Special,
    };

    /// <summary>The requirement in the games' own words.</summary>
    internal static string Requirement(PKM pk, EvolutionMethod m, string[] items)
    {
        var item = ItemName(items, m.Argument);
        var level = m.Level > 1 ? $"Level {m.Level}" : "Level up";
        return m.Method switch
        {
            EvolutionType.Trade => "Trade",
            EvolutionType.TradeHeldItem => $"Trade holding {item}",
            EvolutionType.TradeShelmetKarrablast => pk.Species == Karrablast ? "Trade with Shelmet" : "Trade with Karrablast",
            EvolutionType.LevelUp => level,
            EvolutionType.LevelUpFriendship => "Level up with high friendship",
            EvolutionType.LevelUpFriendshipMorning => "Level up with high friendship by day",
            EvolutionType.LevelUpFriendshipNight => "Level up with high friendship at night",
            EvolutionType.UseItem or EvolutionType.UseItemWormhole or EvolutionType.UseItemFullMoon => $"Use {item}",
            EvolutionType.UseItemMale => $"Use {item} (male)",
            EvolutionType.UseItemFemale => $"Use {item} (female)",
            EvolutionType.LevelUpHeldItemDay => $"Level up holding {item} by day",
            EvolutionType.LevelUpHeldItemNight => $"Level up holding {item} at night",
            EvolutionType.LevelUpKnowMove => $"Level up knowing {MoveName(m.Argument)}",
            EvolutionType.LevelUpATK => $"{level} with Attack > Defense",
            EvolutionType.LevelUpAeqD => $"{level} with Attack = Defense",
            EvolutionType.LevelUpDEF => $"{level} with Defense > Attack",
            EvolutionType.LevelUpECl5 or EvolutionType.LevelUpECgeq5 => $"{level} (personality decides which)",
            EvolutionType.LevelUpNinjask => level,
            EvolutionType.LevelUpBeauty => "Level up with high Beauty",
            EvolutionType.LevelUpMale => $"{level} (male)",
            EvolutionType.LevelUpFemale or EvolutionType.LevelUpFormFemale1 => $"{level} (female)",
            EvolutionType.LevelUpElectric => "Level up at a magnetic field",
            EvolutionType.LevelUpForest => "Level up near a Moss Rock",
            EvolutionType.LevelUpCold => "Level up near an Ice Rock",
            EvolutionType.LevelUpInverted => $"{level} holding the console upside down",
            EvolutionType.LevelUpAffection50MoveType => "Level up with high affection knowing a Fairy move",
            EvolutionType.LevelUpMoveType => $"{level} with a Dark-type in the party",
            EvolutionType.LevelUpWeather => $"{level} in rain or fog",
            EvolutionType.LevelUpMorning => $"{level} by day",
            EvolutionType.LevelUpNight => $"{level} at night",
            EvolutionType.LevelUpDusk => $"{level} at dusk",
            EvolutionType.LevelUpWithTeammate => "Level up with a specific teammate",
            EvolutionType.LevelUpSummit => "Level up at Mount Lanakila",
            EvolutionType.LevelUpVersion or EvolutionType.LevelUpVersionDay or EvolutionType.LevelUpVersionNight
                => $"{level} in the right game version",
            EvolutionType.LevelUpNatureAmped or EvolutionType.LevelUpNatureLowKey => $"{level} (nature decides the form)",
            EvolutionType.CriticalHitsInBattle => "Land 3 critical hits in one battle",
            EvolutionType.HitPointsLostInBattle => "Lose 49+ HP, then pass the Dusty Bowl",
            EvolutionType.Spin => "Spin while holding a Sweet",
            EvolutionType.TowerOfDarkness => "Train in the Tower of Darkness",
            EvolutionType.TowerOfWaters => "Train in the Tower of Waters",
            EvolutionType.LevelUpWalkStepsWith => "Level up after walking 1,000 steps with it",
            EvolutionType.LevelUpUnionCircle => "Level up in a Union Circle",
            EvolutionType.LevelUpCollect999 => "Collect 999 Gimmighoul Coins",
            EvolutionType.LevelUpDefeatEquals => "Defeat 3 Bisharp leading Pawniard",
            EvolutionType.LevelUpUseMoveSpecial => "Use Rage Fist 20 times",
            EvolutionType.LevelUpInBattleEC100 or EvolutionType.LevelUpInBattleECElse => $"{level} in battle",
            EvolutionType.LevelUpKnowMoveEC100 or EvolutionType.LevelUpKnowMoveECElse => $"Level up knowing {MoveName(m.Argument)}",
            EvolutionType.LevelUpRecoilDamageMale or EvolutionType.LevelUpRecoilDamageFemale => "Lose 294 HP from recoil",
            EvolutionType.Hisui => "Evolve in Hisui",
            EvolutionType.UseMoveAgileStyle => "Use its signature move in Agile Style 20 times",
            EvolutionType.UseMoveStrongStyle => "Use its signature move in Strong Style 20 times",
            EvolutionType.UseMoveBarbBarrage => "Use Barb Barrage 20 times",
            EvolutionType.LevelUpWormhole => "Level up in Ultra Space",
            _ => Humanize(m.Method.ToString()),
        };
    }

    // ── Meet the condition ───────────────────────────────────────────────────

    /// <param name="BagFree">The item is used without taking one from the bag.</param>
    /// <param name="Taught">The move taught for it, 0 when none is.</param>
    /// <param name="ItemBack">The item it was holding before another was given or it was taken off; 0 when neither happened.</param>
    internal sealed record Met(PKM Prepared, IReadOnlyList<EvolutionStep> Steps, bool BagFree, ushort Taught, int ItemBack);

    /// <summary>
    /// What PKForge changes so the game's own condition holds, the way a player would get
    /// there: raise the level (or level it once), raise friendship, give the held item, take
    /// off an Everstone, teach the move, use an item without one in the bag. Null when that is
    /// not enough (gender, personality, stats, places, counters) or when a legal Pokémon would
    /// stop being legal.
    /// </summary>
    internal static Met? Meet(SaveFile sav, PKM pk, Candidate c, string[] items)
    {
        var m = c.Method;
        var prepared = pk.Clone();
        var steps = new List<EvolutionStep>();
        var bagFree = false;
        ushort taught = 0;

        if (m.Method.IsTrade)
        {
            if (m.Method == EvolutionType.TradeHeldItem ? prepared.HeldItem != m.Argument : ItemName(items, prepared.HeldItem) == "Everstone")
            {
                if (!Give(sav, prepared, m.Method == EvolutionType.TradeHeldItem ? m.Argument : (ushort)0, items, steps)) return null;
            }
        }
        else
        {
            switch (m.Method)
            {
                case EvolutionType.UseItem or EvolutionType.UseItemMale or EvolutionType.UseItemFemale:
                    if (BagCount(sav, m.Argument) == 0)
                    {
                        bagFree = true;
                        steps.Add(new(EvolutionStepKind.FreeItem, Name: ItemName(items, m.Argument)));
                    }
                    break;
                case EvolutionType.LevelUpFriendship or EvolutionType.LevelUpFriendshipMorning or EvolutionType.LevelUpFriendshipNight:
                    Befriend(prepared, steps);
                    break;
                // Which Fairy move it learns is the player's choice, and only a friendship can be given.
                case EvolutionType.LevelUpAffection50MoveType when pk.Format >= 8 && MoveOfType(prepared, m.Argument) != 0:
                    Befriend(prepared, steps);
                    break;
                case EvolutionType.LevelUpHeldItemDay or EvolutionType.LevelUpHeldItemNight:
                    if (prepared.HeldItem != m.Argument && !Give(sav, prepared, m.Argument, items, steps)) return null;
                    break;
                case EvolutionType.LevelUpKnowMove or EvolutionType.LevelUpKnowMoveEC100 or EvolutionType.LevelUpKnowMoveECElse:
                    if (!prepared.HasMove(m.Argument))
                    {
                        if (Teach(sav, prepared, m.Argument, steps) is not { } learned) return null;
                        (prepared, taught) = (learned, m.Argument);
                    }
                    break;
            }
            if (m.Method is not (EvolutionType.UseItem or EvolutionType.UseItemMale or EvolutionType.UseItemFemale))
                RaiseLevel(prepared, m, steps);
        }

        prepared.RefreshChecksum();
        if (steps.Count == 0 || Look(sav, prepared, c, items, bagFree).Reason is not null) return null;
        if (new LegalityAnalysis(pk).Valid && !new LegalityAnalysis(prepared).Valid) return null;
        return new Met(prepared, steps, bagFree, taught, prepared.HeldItem != pk.HeldItem ? pk.HeldItem : 0);
    }

    /// <summary>Friendship a level up asks for: 220 until Gen 7, 160 since.</summary>
    private static byte FriendshipOf(PKM pk) => pk.Format >= 8 ? (byte)160 : (byte)220;

    private static void Befriend(PKM pk, List<EvolutionStep> steps)
    {
        if (pk.CurrentFriendship >= FriendshipOf(pk)) return;
        pk.CurrentFriendship = FriendshipOf(pk);
        steps.Add(new(EvolutionStepKind.Friendship, pk.CurrentFriendship));
    }

    /// <summary>Level it to the evolution level, or once when it evolves on its next level-up.</summary>
    private static void RaiseLevel(PKM pk, EvolutionMethod m, List<EvolutionStep> steps)
    {
        if (OldEnough(pk, m)) return;
        var target = m.Level > pk.CurrentLevel ? m.Level : pk.CurrentLevel + 1;
        if (target > 100) return;
        SetLevel(pk, (byte)target);
        steps.Add(new(EvolutionStepKind.Level, target));
    }

    private static void SetLevel(PKM pk, byte level)
    {
        pk.CurrentLevel = level;
        if (pk.PartyStatsPresent || pk.Format <= 2) pk.ResetPartyStats();
    }

    /// <summary>Gives the item to hold (0 takes it off); refused when the game has no such item.</summary>
    private static bool Give(SaveFile sav, PKM pk, ushort item, string[] items, List<EvolutionStep> steps)
    {
        if (item > sav.MaxItemID) return false;
        var old = pk.HeldItem;
        pk.HeldItem = item;
        steps.Add(item == 0 ? new(EvolutionStepKind.TakeItem, Name: ItemName(items, old))
            : new(EvolutionStepKind.GiveItem, Name: ItemName(items, item), InPlaceOf: old == 0 ? null : ItemName(items, old)));
        return true;
    }

    /// <summary>
    /// Teaches the move in a free slot (else in place of the last one), first at the current
    /// level, then at the level its learnset teaches it; kept only when the moveset stays legal.
    /// </summary>
    private static PKM? Teach(SaveFile sav, PKM pk, ushort move, List<EvolutionStep> steps)
    {
        var slot = FreeSlot(pk) is >= 0 and var free ? free : 3;
        var replaced = pk.GetMove(slot);

        var levels = new List<byte> { pk.CurrentLevel };
        levels.AddRange(LearnedAt(sav, pk.Species, pk.Form).Where(learned => learned.Move == move && learned.Level > pk.CurrentLevel).Select(learned => learned.Level));

        var wasLegal = new LegalityAnalysis(pk).Valid;
        foreach (var level in levels.Distinct().Where(l => l <= 100))
        {
            var trial = pk.Clone();
            if (level != trial.CurrentLevel) SetLevel(trial, level);
            SetMove(trial, slot, move);
            trial.RefreshChecksum();
            if (wasLegal && !new LegalityAnalysis(trial).Valid) continue;
            if (level > levels[0]) steps.Add(new(EvolutionStepKind.Level, level));
            steps.Add(new(EvolutionStepKind.Teach, Name: MoveName(move), InPlaceOf: replaced == 0 ? null : MoveName(replaced)));
            return trial;
        }
        return null;
    }

    // ── Apply ────────────────────────────────────────────────────────────────

    private static bool IsHeldItemConsumed(EvolutionType type) =>
        type is EvolutionType.TradeHeldItem or EvolutionType.LevelUpHeldItemDay or EvolutionType.LevelUpHeldItemNight;

    /// <summary>A stone, or anything else used on it from the bag.</summary>
    private static bool IsItemUsed(EvolutionType type) =>
        type is EvolutionType.UseItem or EvolutionType.UseItemMale or EvolutionType.UseItemFemale or EvolutionType.UseItemWormhole or EvolutionType.UseItemFullMoon;

    /// <summary>The evolution itself, as the game performs it at the same EXP.</summary>
    private static void Apply(SaveFile sav, PKM pk, Candidate c, bool recomputeStats)
    {
        var nicknamed = pk.IsNicknamed;
        var abilitySlot = pk.AbilityNumber switch { 2 => 1, 4 => 2, _ => 0 };
        var oldMax = pk.Stat_HPMax;
        var oldHp = pk.Stat_HPCurrent;
        var exp = pk.EXP;

        pk.Species = c.Species;
        pk.Form = c.Form;
        pk.EXP = exp;
        if (!nicknamed) pk.ClearNickname();

        if (pk.Format >= 3)
        {
            var pi = pk.PersonalInfo;
            var index = abilitySlot < pi.AbilityCount && pi.GetAbilityAtIndex(abilitySlot) != 0 ? abilitySlot : 0;
            var ability = pi.GetAbilityAtIndex(index);
            // Gen 3-4 keep the PID's ability bit even when the evolution has a single ability.
            if (pk.Format <= 4) pk.Ability = ability;
            else pk.RefreshAbility(index);
        }
        if (pk is ICombatPower cp) cp.ResetCP();
        if (pk is PB7 lgpe) lgpe.ResetCalculatedValues();
        // Legends: Arceus stores how tall and heavy this one is: the new species has its own measure.
        if (pk is PA8 arceus)
        {
            arceus.ResetHeight();
            arceus.ResetWeight();
        }

        if (recomputeStats && (pk.PartyStatsPresent || pk.Format <= 2))
        {
            Span<ushort> stats = stackalloc ushort[6];
            pk.LoadStats(pk.PersonalInfo, stats);
            var status = pk.Status_Condition;
            pk.SetStats(stats);
            pk.Stat_Level = pk.CurrentLevel;
            // The game adds the HP gained to the current HP; damage taken stays taken.
            pk.Stat_HPCurrent = oldMax == 0 ? stats[0] : Math.Clamp(oldHp + (stats[0] - oldMax), 0, stats[0]);
            pk.Status_Condition = status;
        }
    }

    /// <summary>A link trade leaves a trace from Gen 6 on: the Pokémon remembers the partner who
    /// held it. An untraded mon gets that partner recorded, then returns to its OT
    /// (CurrentHandler 0), which is exactly what PKHeX expects from a trade-evolved mon.</summary>
    private static void RecordTrade(SaveFile sav, PKM pk, string? partnerName)
    {
        if (pk is not IHandlerUpdate handler || !pk.IsUntraded) return;
        var name = string.IsNullOrWhiteSpace(partnerName) ? DefaultTradePartner : partnerName.Trim();
        if (name.Length > pk.MaxStringLengthTrainer) name = name[..pk.MaxStringLengthTrainer];
        var partner = new SimpleTrainerInfo(pk.Version.IsValidSavedVersion() ? pk.Version : sav.Version)
        {
            OT = name,
            Gender = 0,
            Language = pk.Language == 0 ? (int)LanguageID.English : pk.Language,
            TID16 = (ushort)(pk.TID16 ^ 0x5A5A),
            SID16 = (ushort)(pk.SID16 ^ 0xA5A5),
        };
        handler.UpdateHandler(partner);
        pk.CurrentHandler = 0; // traded back home right after evolving
    }

    /// <summary>
    /// Learns what was chosen, in the place chosen. Not in the place of the move PKForge taught so that it
    /// evolves (<paramref name="taught"/>): that one takes the next free place, or is left. Returns what was left.
    /// </summary>
    private static List<ushort> LearnMoves(PKM pk, EvolutionOption option, EvolutionRequest request, ushort taught)
    {
        var choices = new List<EvolutionMoveChoice>(request.Moves ?? []);
        if (request.LearnIntoFreeSlots)
        {
            foreach (var offer in option.Moves)
            {
                if (choices.Any(ch => ch.Move == offer.Move)) continue;
                for (var i = 0; i < 4; i++)
                    if (pk.GetMove(i) == 0 && !choices.Any(ch => ch.Slot == i)) { choices.Add(new EvolutionMoveChoice(offer.Move, i)); break; }
            }
        }
        var left = new List<ushort>();
        foreach (var choice in choices)
        {
            if (choice.Move <= 0 || choice.Slot is < 0 or > 3 || !option.Moves.Any(o => o.Move == choice.Move)) continue;
            var move = (ushort)choice.Move;
            if (pk.HasMove(move)) continue;
            var slot = taught != 0 && pk.GetMove(choice.Slot) == taught ? FreeSlot(pk) : choice.Slot;
            if (slot < 0) left.Add(move);
            else SetMove(pk, slot, move);
        }
        pk.FixMoves(); // no gaps before filled slots, like the games
        return left;
    }

    private static string NoRoom(List<ushort> left, Met? met) => left.Count == 0 || met is null ? string.Empty
        : $" There was no room for {string.Join(" and ", left.Select(MoveName))} beside {MoveName(met.Taught)}.";

    private static int FreeSlot(PKM pk)
    {
        for (var i = 0; i < 4; i++)
            if (pk.GetMove(i) == 0) return i;
        return -1;
    }

    /// <summary>A move as the games teach it: full PP, no PP Up of the move it replaces. The other three stay as they are.</summary>
    private static void SetMove(PKM pk, int slot, ushort move)
    {
        var pp = pk.GetMovePP(move, 0);
        switch (slot)
        {
            case 0: pk.Move1 = move; pk.Move1_PPUps = 0; pk.Move1_PP = pp; break;
            case 1: pk.Move2 = move; pk.Move2_PPUps = 0; pk.Move2_PP = pp; break;
            case 2: pk.Move3 = move; pk.Move3_PPUps = 0; pk.Move3_PP = pp; break;
            default: pk.Move4 = move; pk.Move4_PPUps = 0; pk.Move4_PP = pp; break;
        }
    }

    /// <summary>Evolution moves (learnset level 0) and moves the new species learns at the current level.</summary>
    private static List<EvolutionMoveOffer> MoveOffers(SaveFile sav, PKM pk, Candidate c)
    {
        var offers = new List<EvolutionMoveOffer>();
        foreach (var (move, level) in LearnedAt(sav, c.Species, c.Form))
        {
            var evolutionMove = level == 0 && pk.Format >= 7;
            if (!evolutionMove && level != pk.CurrentLevel) continue;
            if (move == 0 || move > pk.MaxMoveID || pk.HasMove(move) || offers.Any(o => o.Move == move)) continue;
            offers.Add(new EvolutionMoveOffer(move, MoveName(move), evolutionMove) { Fact = MoveFacts.Of(sav, move) });
        }
        return offers;
    }

    /// <summary>The moves of a species' learnset in this game, each with its level; none when the game has no learnset for it.</summary>
    private static (ushort Move, byte Level)[] LearnedAt(SaveFile sav, ushort species, byte form)
    {
        Learnset learnset;
        try { learnset = GameData.GetLearnSource(BattleRevolutionTrainers.TaughtBy(sav)).GetLearnset(species, form); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or InvalidOperationException or IndexOutOfRangeException) { return []; }
        var moves = learnset.GetAllMoves();
        var levels = learnset.GetAllLevels();
        var learned = new (ushort, byte)[Math.Min(moves.Length, levels.Length)];
        for (var i = 0; i < learned.Length; i++) learned[i] = (moves[i], levels[i]);
        return learned;
    }

    // ── Bag ──────────────────────────────────────────────────────────────────

    private static int BagCount(SaveFile sav, ushort item)
    {
        try
        {
            return sav.Inventory.Pouches.SelectMany(p => p.Items).Where(i => i.Index == item).Sum(i => i.Count);
        }
        catch (Exception e) when (HasNoBag(e)) { return 0; }
    }

    private static void TryConsumeBagItem(SaveFile sav, ushort item)
    {
        try
        {
            var bag = sav.Inventory;
            foreach (var pouch in bag.Pouches)
            {
                var entry = pouch.Items.FirstOrDefault(i => i.Index == item && i.Count > 0);
                if (entry is null) continue;
                entry.Count--;
                if (entry.Count <= 0) entry.Clear();
                pouch.ClearCount0();
                bag.CopyTo(sav);
                return;
            }
        }
        catch (Exception e) when (HasNoBag(e)) { }
    }

    /// <summary>A save with no bag to read; the blank one a Legends: Arceus Pokémon of the Bank opens in says it with an argument error.</summary>
    private static bool HasNoBag(Exception error) => error is NotSupportedException or NotImplementedException or InvalidOperationException or ArgumentOutOfRangeException;

    // ── Names ────────────────────────────────────────────────────────────────

    private static EvolutionPlan Empty(EntityDetail detail, EvolutionBar bar, string reason) =>
        new(detail.Species, detail.Form, detail.SpeciesName, detail.Nickname, false, detail.Level, 0, [], [], reason) { Bar = bar };

    private static string SpeciesName(ushort species) =>
        species < Strings.Value.specieslist.Length ? Strings.Value.specieslist[species] : $"#{species}";

    private static string MoveName(ushort move) =>
        move < Strings.Value.movelist.Length ? Strings.Value.movelist[move] : $"Move {move}";

    private static string ItemName(string[] items, int item) =>
        item > 0 && item < items.Length && items[item].Length > 0 ? items[item] : item > 0 ? $"item {item}" : "nothing";

    private static string AbilityName(PKM pk) =>
        pk.Format < 3 ? "—" : pk.Ability < Strings.Value.abilitylist.Length ? Strings.Value.abilitylist[pk.Ability] : $"#{pk.Ability}";

    /// <summary>H/A/B/C/D/S (app order) from PKHeX's H/A/B/S/C/D.</summary>
    private static IReadOnlyList<int> StatsOf(PKM pk)
    {
        Span<ushort> s = stackalloc ushort[6];
        pk.LoadStats(pk.PersonalInfo, s);
        return [s[0], s[1], s[2], s[4], s[5], s[3]];
    }

    private static string Humanize(string id) => Regex.Replace(id, "([a-z0-9])([A-Z])", "$1 $2");
}
