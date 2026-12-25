using System.Runtime.CompilerServices;
using System.Text;
using PKForge.Domain;
using PKForge.Domain.Strategy;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>A planned set application after PKHeX checked each step on a copy.</summary>
/// <param name="Accepted">Steps that keep the Pokémon legal (or no worse than it was).</param>
/// <param name="Refused">Steps PKHeX's legality check turned down, with its reason.</param>
public sealed record SetApplyPreview(BattleSet Set, ApplyPlan Plan, IReadOnlyList<ApplyStep> Accepted,
    IReadOnlyList<(ApplyStep Step, string Reason)> Refused, bool WasLegal, bool EndsLegal);

/// <summary>A Pokémon's speed against the format's common speeds, for the Speed screen.</summary>
public sealed record SpeedReport(StrategyFormat Format, int Speed, int BaseSpeed, int Level, IReadOnlyList<SpeedBenchmark> Benchmarks,
    SpeedPlacement Placement, IReadOnlyDictionary<SpeciesForm, string> Names, bool CanPlan);

/// <summary>
/// The battle helper's bridge to PKHeX: which game a session is (or that the helper stays
/// silent), the species' types and stats in that game, the summary sections, Team check, sets
/// as Showdown text, set application on a copy with a legality check per step, and the speed
/// maths. Every rule lives in Domain/Strategy; this only feeds it the game's facts.
/// </summary>
public static class StrategyService
{
    private static readonly GameStrings Strings = GameInfo.GetStrings("en");
    private static readonly ConditionalWeakTable<ISaveEngineSession, StrategyGameBox> Games = new();

    private sealed class StrategyGameBox(StrategyGame? game) { public StrategyGame? Game { get; } = game; }

    /// <summary>
    /// The game for the helper, or null where it stays silent: ROM hack engines, Luminescent
    /// Platinum, a Gen 3 hack on the retail layout, the Legends games.
    /// </summary>
    public static StrategyGame? GameOf(ISaveEngineSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session is not SaveEngineSession engine) return null;
        return Games.GetValue(session, _ => new StrategyGameBox(Resolve(engine))).Game;
    }

    private static StrategyGame? Resolve(SaveEngineSession engine)
    {
        var save = engine.SaveFile;
        if (Luminescent.LumiData.IsLumi(save)) return null;
        // A hack on the retail Gen 3 layout opens as a stock save; its species and chart are its own.
        if (save is SAV3 && engine.OriginalBytes.Length > 0 && WriteSafety.AssessLayoutRisk(engine.OriginalBytes) is not null) return null;
        return StrategyGame.ForContext(save.Context.ToString());
    }

    // ── Game facts ────────────────────────────────────────────────────────────

    /// <summary>Types of a species in this game, or null when the game does not have it.</summary>
    public static IReadOnlyList<int>? TypesOf(SaveEngineSession engine, SpeciesForm mon)
    {
        if (Personal(engine, mon) is not { } p) return null;
        return PersonalTypes.Of(p);
    }

    public static BaseStats? BaseStatsOf(SaveEngineSession engine, SpeciesForm mon) =>
        Personal(engine, mon) is { } p ? new BaseStats(p.HP, p.ATK, p.DEF, p.SPA, p.SPD, p.SPE) : null;

    private static PersonalInfo? Personal(SaveEngineSession engine, SpeciesForm mon)
    {
        var save = engine.SaveFile;
        if (mon.Species <= 0 || mon.Species > save.MaxSpeciesID) return null;
        var table = save.Personal;
        if (!table.IsPresentInGame((ushort)mon.Species, (byte)mon.Form)) return null;
        return table.GetFormEntry((ushort)mon.Species, (byte)mon.Form);
    }

    public static string SpeciesName(SpeciesForm mon)
    {
        var name = (uint)mon.Species < (uint)Strings.specieslist.Length ? Strings.specieslist[mon.Species] : $"#{mon.Species}";
        if (mon.Form == 0) return name;
        var form = ShowdownParsing.GetStringFromForm((byte)mon.Form, Strings, (ushort)mon.Species, EntityContext.Gen9);
        return form.Length > 0 ? $"{name}-{form}" : name;
    }

    public static string MoveName(int move) => (uint)move < (uint)Strings.movelist.Length ? Strings.movelist[move] : $"#{move}";
    public static string AbilityName(int ability) => (uint)ability < (uint)Strings.abilitylist.Length ? Strings.abilitylist[ability] : $"#{ability}";
    public static string NatureName(int nature) => (uint)nature < (uint)Strings.natures.Length ? Strings.natures[nature] : $"#{nature}";

    /// <summary>A move's type and category in this game, for matchups.</summary>
    public static AttackMove? MoveOf(SaveEngineSession engine, int move)
    {
        if (move <= 0 || move > engine.SaveFile.MaxMoveID) return null;
        var types = MoveInfo.GetTypeTable(engine.SaveFile.Context);
        var fact = DexFacts.Move(move);
        var type = move < types.Length ? types[move] : fact?.Type ?? 0;
        return new AttackMove(move, type, TypeFacts.CategoryIn(engine.Generation, fact?.Category ?? MoveCategory.Status, type), fact?.Power ?? 0);
    }

    // ── Summary sections ──────────────────────────────────────────────────────

    /// <summary>The summary's battle sections for a slot, or null where the helper stays silent.</summary>
    public static MonBattleInfo? Describe(ISaveEngineSession session, int box, int slot)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (GameOf(session) is not { } game || session is not SaveEngineSession engine) return null;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species == 0 || pk.IsEgg) return null;
        var pack = StrategyData.Default;
        var mon = new SpeciesForm(pk.Species, pk.Form);
        var types = PersonalTypes.Of(pk.PersonalInfo);
        int? ability = engine.Generation >= 3 && pk.Ability > 0 ? pk.Ability : null;
        var defense = Matchup.Defense(engine.Generation, types, ability, ability is { } a ? AbilityName(a) : null);
        var moves = Moves(engine, pk);
        var coverage = Matchup.Coverage(engine.Generation, moves);
        var format = pack.Format(game.DefaultFormat);
        var tier = pack.Tier(game.Key, mon);

        SpeedPlacement? speed = null;
        var names = new Dictionary<SpeciesForm, string>();
        if (format is not null && game.UsesEVs)
        {
            var benchmarks = Benchmarks(engine, format);
            speed = SpeedTiers.Place(SpeedAt(engine, pk, format.Level), benchmarks, mon);
            foreach (var b in speed.Outspeeds.Concat(speed.Ties).Concat(speed.OutspedBy)) names[b.Mon] = SpeciesName(b.Mon);
        }
        return new MonBattleInfo(game.Key, defense, coverage, tier, format?.Label, speed, format?.Level ?? 100, pack.MonthLabel, names);
    }

    private static List<AttackMove> Moves(SaveEngineSession engine, PKM pk)
    {
        var list = new List<AttackMove>(4);
        var ivs = new int[6];
        pk.GetIVs(ivs);
        foreach (var id in new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 })
        {
            if (MoveOf(engine, id) is not { } move) continue;
            // Hidden Power's type comes from the IVs (its types start at Fighting).
            if (id == SetMove.HiddenPower && engine.Generation is >= 2 and <= 7)
                move = move with { Type = HiddenPower.GetType(ivs, pk.Context) + 1 };
            list.Add(move);
        }
        return list;
    }

    /// <summary>The Speed this Pokémon would have at <paramref name="level"/> with its own IVs, EVs and stat nature.</summary>
    internal static int SpeedAt(SaveEngineSession engine, PKM pk, int level)
    {
        // PKHeX's own per-format stat calculation (hyper training, mints), on a copy.
        var work = pk.Clone();
        if (work.CurrentLevel != level) work.CurrentLevel = (byte)Math.Clamp(level, 1, 100);
        work.ResetPartyStats();
        return work.Stat_SPE;
    }

    private static IReadOnlyList<SpeedBenchmark> Benchmarks(SaveEngineSession engine, StrategyFormat format) =>
        SpeedTiers.Benchmarks(format, StrategyData.Default.Usage(format.Key), mon => BaseStatsOf(engine, mon));

    /// <summary>
    /// Everyone often seen in the game's format at one stat and level, <paramref name="self"/> left out; null where
    /// the helper stays silent, and in the games without EVs, whose spreads say nothing about them.
    /// </summary>
    public static StatField? FieldOf(ISaveEngineSession session, SpeciesForm self, int stat, int level)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (GameOf(session) is not { UsesEVs: true } game || session is not SaveEngineSession engine) return null;
        var pack = StrategyData.Default;
        if (pack.Format(game.DefaultFormat) is not { } format) return null;
        var mons = StatTiers.Field(format, pack.Usage(format.Key), mon => BaseStatsOf(engine, mon), stat, level);
        return mons.Count == 0 ? null : new StatField(format.Label, [.. mons.Where(mon => mon.Mon.Species != self.Species)]);
    }

    // ── Speed screen ──────────────────────────────────────────────────────────

    public static SpeedReport? Speed(ISaveEngineSession session, int box, int slot, string? formatKey = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (GameOf(session) is not { UsesEVs: true } game || session is not SaveEngineSession engine) return null;
        var pack = StrategyData.Default;
        if (pack.Format(formatKey ?? game.DefaultFormat) is not { } format) return null;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species == 0 || pk.IsEgg) return null;
        var mon = new SpeciesForm(pk.Species, pk.Form);
        var benchmarks = Benchmarks(engine, format);
        var speed = SpeedAt(engine, pk, format.Level);
        var names = benchmarks.Select(b => b.Mon).Distinct().ToDictionary(m => m, SpeciesName);
        return new SpeedReport(format, speed, pk.PersonalInfo.SPE, format.Level, benchmarks, SpeedTiers.Place(speed, benchmarks, mon), names,
            CanPlan: engine.Generation >= 3);
    }

    /// <summary>The fewest Speed EVs (and a mint where the game has them) to outspeed a target at the format's level.</summary>
    public static OutspeedPlan? PlanOutspeed(ISaveEngineSession session, int box, int slot, StrategyFormat format, SpeedBenchmark target, string targetName)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(target);
        if (GameOf(session) is not { UsesEVs: true } game || session is not SaveEngineSession engine || engine.Generation < 3) return null;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species == 0) return null;
        var caps = SaveEngineSession.TrainingCapsOf(pk);
        var evs = new[] { pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE };
        var iv = pk is IHyperTrain { HT_SPE: true } ? 31 : pk.IV_SPE;
        var tenths = SpeedTiers.NatureTenths((int)pk.StatAlignment);
        return SpeedTiers.PlanOutspeed(engine.Generation, pk.PersonalInfo.SPE, iv, format.Level, tenths, evs, target.Speed,
            caps.EvMax, 510, mintAllowed: game.Key is "8" or "9", targetName);
    }

    /// <summary>Writes an outspeed plan: the EVs, and the Speed mint when the plan needs one. True when something changed.</summary>
    public static bool ApplyOutspeed(ISaveEngineSession session, int box, int slot, OutspeedPlan plan)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.Reachable || session is not SaveEngineSession engine) return false;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species == 0) return false;
        var changed = false;
        if (!plan.EVs.SequenceEqual(plan.Before))
        {
            SaveEngineSession.SetEVsFromAppOrder(pk, [.. plan.EVs]);
            changed = true;
        }
        if (plan.NeedsMint && pk.Format >= 8)
        {
            pk.StatAlignment = (Nature)SpeedTiers.SpeedMint((int)pk.StatAlignment, plan.EVs);
            changed = true;
        }
        if (!changed) return false;
        pk.ResetPartyStats();
        engine.SetEntity(box, slot, pk);
        return true;
    }

    // ── Team check ────────────────────────────────────────────────────────────

    /// <summary>The members of the party (box -1) or a box, as Team check reads them.</summary>
    public static IReadOnlyList<TeamMember> Team(ISaveEngineSession session, int box)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (GameOf(session) is null || session is not SaveEngineSession engine) return [];
        var save = engine.SaveFile;
        var count = box == -1 ? save.PartyCount : save.BoxSlotCount;
        var list = new List<TeamMember>();
        var items = ((ISaveEngineSession)engine).GetHeldItemNames();
        for (var slot = 0; slot < count; slot++)
        {
            var pk = engine.GetEntity(box, slot);
            if (pk.Species == 0 || pk.IsEgg) continue;
            var detail = engine.ReadEntity(box, slot);
            var name = pk.IsNicknamed && pk.Nickname.Length > 0 ? pk.Nickname : SpeciesName(new SpeciesForm(pk.Species, 0));
            var item = pk.HeldItem > 0 && pk.HeldItem < items.Count && items[pk.HeldItem].Length > 0 ? items[pk.HeldItem] : null;
            var speed = detail.Stats is { Count: 6 } stats ? stats[5] : SpeedAt(engine, pk, pk.CurrentLevel);
            list.Add(new TeamMember(name, new SpeciesForm(pk.Species, pk.Form), detail.Look, PersonalTypes.Of(pk.PersonalInfo),
                engine.Generation >= 3 && pk.Ability > 0 ? pk.Ability : null, engine.Generation >= 3 && pk.Ability > 0 ? AbilityName(pk.Ability) : null,
                item, Moves(engine, pk), speed, pk.CurrentLevel));
        }
        return list;
    }

    public static TeamReport? CheckTeam(ISaveEngineSession session, int box, string? formatKey = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (GameOf(session) is not { } game || session is not SaveEngineSession engine) return null;
        var pack = StrategyData.Default;
        var format = pack.Format(formatKey ?? game.DefaultFormat);
        var usage = format is null ? [] : pack.Usage(format.Key);
        return TeamCheck.Analyze(engine.Generation, Team(session, box), format, usage,
            mon => TypesOf(engine, mon), mon => BaseStatsOf(engine, mon), move => MoveOf(engine, move), SpeciesName);
    }

    // ── Sets ──────────────────────────────────────────────────────────────────

    public static IReadOnlyList<BattleSet> Sets(ISaveEngineSession session, SpeciesForm mon)
    {
        ArgumentNullException.ThrowIfNull(session);
        return GameOf(session) is { } game ? BattleSets.For(StrategyData.Default, game, mon) : [];
    }

    /// <summary>The set as Showdown text, for the existing import path ("Make this set").</summary>
    public static string ShowdownText(BattleSet set, int generation)
    {
        ArgumentNullException.ThrowIfNull(set);
        var text = new StringBuilder();
        text.Append(SpeciesName(set.Mon));
        if (set.Item is { Length: > 0 } item) text.Append(" @ ").Append(item);
        text.Append('\n');
        if (set.Ability is { } ability) text.Append("Ability: ").Append(AbilityName(ability)).Append('\n');
        text.Append("Level: ").Append(set.Level).Append('\n');
        if (set.TeraType is { } tera) text.Append("Tera Type: ").Append(TypeFacts.Name(tera)).Append('\n');
        if (set.EVs is { Count: 6 } evs && evs.Any(e => e > 0)) text.Append("EVs: ").Append(StatLine(evs, skip: 0)).Append('\n');
        if (set.Nature is { } nature && generation >= 3) text.Append(NatureName(nature)).Append(" Nature\n");
        if (set.IVs is { Count: 6 } ivs && ivs.Any(i => i < 31)) text.Append("IVs: ").Append(StatLine(ivs, skip: 31)).Append('\n');
        foreach (var move in set.Moves)
        {
            var name = move.Move == SetMove.HiddenPower && move.Type is { } t ? $"Hidden Power [{TypeFacts.Name(t)}]" : MoveName(move.Move);
            text.Append("- ").Append(name).Append('\n');
        }
        return text.ToString().TrimEnd();

        static string StatLine(IReadOnlyList<int> values, int skip) =>
            string.Join(" / ", Enumerable.Range(0, 6).Where(i => values[i] != skip).Select(i => $"{values[i]} {ShowdownStat(i)}"));
    }

    private static string ShowdownStat(int i) => i switch { 0 => "HP", 1 => "Atk", 2 => "Def", 3 => "SpA", 4 => "SpD", _ => "Spe" };

    /// <summary>
    /// Plans "Apply to this Pokémon" and checks each step on a copy: a step that makes a legal
    /// Pokémon illegal (or an illegal one worse) is refused with PKHeX's reason. Nothing is written.
    /// </summary>
    public static SetApplyPreview? PreviewApply(ISaveEngineSession session, int box, int slot, BattleSet set)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(set);
        if (GameOf(session) is not { } game || session is not SaveEngineSession engine) return null;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species == 0 || pk.IsEgg) return null;
        var plan = SetApply.Plan(set, Target(engine, game, pk));
        var start = new LegalityAnalysis(pk);
        var worst = Problems(start);
        var current = pk.Clone();
        var accepted = new List<ApplyStep>();
        var refused = new List<(ApplyStep, string)>();
        foreach (var step in plan.Steps)
        {
            var trial = current.Clone();
            if (!ApplyStep(engine, trial, step, out var why))
            {
                refused.Add((step, why));
                continue;
            }
            var la = new LegalityAnalysis(trial);
            var problems = Problems(la);
            if (problems.Count <= worst.Count && (start.Valid ? la.Valid : !problems.Except(worst).Any()))
            {
                accepted.Add(step);
                current = trial;
            }
            else refused.Add((step, problems.Except(worst).FirstOrDefault() ?? "PKHeX's legality check turns it down."));
        }
        return new SetApplyPreview(set, plan, accepted, refused, start.Valid, new LegalityAnalysis(current).Valid);
    }

    /// <summary>Writes the accepted steps of a preview onto the slot, re-checked on the live Pokémon. True when written.</summary>
    public static bool Apply(ISaveEngineSession session, int box, int slot, SetApplyPreview preview)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(preview);
        if (session is not SaveEngineSession engine || preview.Accepted.Count == 0) return false;
        var pk = engine.GetEntity(box, slot);
        if (pk.Species != preview.Set.Mon.Species) return false; // something else moved in
        var work = pk.Clone();
        foreach (var step in preview.Accepted)
            if (!ApplyStep(engine, work, step, out _)) return false;
        if (preview.WasLegal && !new LegalityAnalysis(work).Valid) return false;
        work.ResetPartyStats();
        engine.SetEntity(box, slot, work);
        return true;
    }

    private static List<string> Problems(LegalityAnalysis la)
    {
        var context = LegalityLocalizationContext.Create(la);
        var list = new List<string>();
        foreach (var result in la.Results)
            if (result.Judgement == Severity.Invalid) list.Add(context.Humanize(result));
        var moves = la.Info.Moves;
        for (var i = 0; i < moves.Length; i++)
            if (moves[i].IsParsed && !moves[i].Valid) list.Add($"Move {i + 1}: {moves[i].Summary(context)}");
        return [.. list.Distinct()];
    }

    private static ApplyTarget Target(SaveEngineSession engine, StrategyGame game, PKM pk)
    {
        var learn = MonInfoService.LearnSources(pk, null, null, engine.SaveFile);
        var personal = engine.SaveFile.Personal.GetFormEntry(pk.Species, pk.Form);
        var slots = Enumerable.Range(0, personal.AbilityCount).Select(i => personal.GetAbilityAtIndex(i)).ToList();
        var itemNames = ((ISaveEngineSession)engine).GetHeldItemNames();
        var held = new HashSet<int>();
        foreach (var heldItem in engine.SaveFile.HeldItems) held.Add(heldItem);
        var ivs = new[] { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE };
        bool[] trained = pk is IHyperTrain ht ? [ht.HT_HP, ht.HT_ATK, ht.HT_DEF, ht.HT_SPA, ht.HT_SPD, ht.HT_SPE] : new bool[6];
        var item = pk.HeldItem > 0 && pk.HeldItem < itemNames.Count && itemNames[pk.HeldItem].Length > 0 ? itemNames[pk.HeldItem] : null;
        var current = new[] { (int)pk.Move1, pk.Move2, pk.Move3, pk.Move4 };
        return new ApplyTarget(game, pk.CurrentLevel, current,
            move => current.Contains(move) || learn.TryGetValue(move, out var source) && source.IsLegal,
            pk.Ability, slots, (int)pk.Nature, pk.Format >= 8 ? (int)pk.StatAlignment : null, ivs, trained,
            [pk.EV_HP, pk.EV_ATK, pk.EV_DEF, pk.EV_SPA, pk.EV_SPD, pk.EV_SPE], SaveEngineSession.TrainingCapsOf(pk), item,
            name => ItemId(engine, name) is { } id && held.Contains(id),
            pk is ITeraType tera ? (int)tera.GetTeraType() : null,
            MoveName, AbilityName, NatureName);
    }

    /// <summary>The open game's item id for an English item name, or null.</summary>
    private static int? ItemId(SaveEngineSession engine, string name)
    {
        var names = ((ISaveEngineSession)engine).GetHeldItemNames();
        var key = DexFacts.NormalizeName(name);
        for (var i = 1; i < names.Count; i++)
            if (names[i].Length > 0 && DexFacts.NormalizeName(names[i]) == key) return i;
        return null;
    }

    private static bool ApplyStep(SaveEngineSession engine, PKM pk, ApplyStep step, out string why)
    {
        why = "";
        switch (step.Kind)
        {
            case ApplyKind.Moves when step.Moves is { Count: 4 } moves:
                for (var i = 0; i < 4; i++)
                {
                    var id = (ushort)moves[i];
                    var pp = id == 0 ? 0 : pk.GetMovePP(id, 0);
                    switch (i)
                    {
                        case 0: pk.Move1 = id; pk.Move1_PPUps = 0; pk.Move1_PP = pp; break;
                        case 1: pk.Move2 = id; pk.Move2_PPUps = 0; pk.Move2_PP = pp; break;
                        case 2: pk.Move3 = id; pk.Move3_PPUps = 0; pk.Move3_PP = pp; break;
                        default: pk.Move4 = id; pk.Move4_PPUps = 0; pk.Move4_PP = pp; break;
                    }
                }
                // Learning a Technical Record marks it on the Pokémon, as the games do.
                if (pk is ITechRecord record) record.SetRecordFlags(pk, TechnicalRecordApplicatorOption.LegalCurrent);
                return true;
            case ApplyKind.EVs when step.EVs is { Count: 6 } evs:
                SaveEngineSession.SetEVsFromAppOrder(pk, SaveEngineSession.ClampAll([.. evs], SaveEngineSession.TrainingCapsOf(pk).EvMax));
                return true;
            case ApplyKind.Item when step.Item is { } item:
                if (ItemId(engine, item) is not { } itemId) { why = $"{item} is not in this game."; return false; }
                pk.HeldItem = itemId;
                return true;
            case ApplyKind.Mint when step.Nature is { } nature && pk.Format >= 8:
                pk.StatAlignment = (Nature)nature;
                return true;
            case ApplyKind.Ability when step.Ability is { } ability:
                var personal = engine.SaveFile.Personal.GetFormEntry(pk.Species, pk.Form);
                for (var i = 0; i < personal.AbilityCount; i++)
                    if (personal.GetAbilityAtIndex(i) == ability) { pk.RefreshAbility(i); return true; }
                why = "This Pokémon cannot have that ability.";
                return false;
            case ApplyKind.HyperTraining when step.HyperTrain is { Count: 6 } trained && pk is IHyperTrain ht:
                ht.HT_HP = trained[0]; ht.HT_ATK = trained[1]; ht.HT_DEF = trained[2];
                ht.HT_SPA = trained[3]; ht.HT_SPD = trained[4]; ht.HT_SPE = trained[5];
                return true;
            case ApplyKind.TeraType when step.TeraType is { } tera && pk is ITeraType t:
                if (!TeraTypeUtil.CanChangeTeraType(pk.Species)) { why = "Its Tera Type is fixed."; return false; }
                t.SetTeraType((byte)(tera == TeraTypeUtil.Stellar ? TeraTypeUtil.Stellar : Math.Clamp(tera, 0, TeraTypeUtil.MaxType)));
                return true;
            default:
                why = "This game does not keep that.";
                return false;
        }
    }
}
