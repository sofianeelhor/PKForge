using PKHeX.Core;

namespace PKForge.Engine;

public sealed partial class LegalizerService
{
    /// <summary>
    /// A Pokémon made again comes back bare. Everything the one it replaces had is put back, one thing at a time,
    /// and stays wherever the result is still legal and just as shiny.
    /// </summary>
    internal static PKM GiveBack(PKM made, PKM current)
    {
        if (made.Species != current.Species || made.GetType() != current.GetType() || !new LegalityAnalysis(made).Valid) return made;
        var (shiny, xor) = (made.IsShiny, made.Format >= 3 ? made.ShinyXor : 0);

        bool Keep(Action<PKM> change)
        {
            var trial = made.Clone();
            change(trial);
            trial.RefreshChecksum();
            if (trial.Data.SequenceEqual(made.Data)) return true;
            if (trial.IsShiny != shiny || (shiny && trial.Format >= 3 && trial.ShinyXor != xor) || !new LegalityAnalysis(trial).Valid) return false;
            made = trial;
            return true;
        }

        // Which one it is: an appliance's Rotom can come back as a plain one.
        if (made.Form != current.Form && !FormInfo.IsBattleOnlyForm(current.Species, current.Form, current.Format))
            Keep(pk => { pk.Form = current.Form; pk.RefreshAbility(pk.AbilityNumber >> 1); Restat(pk); });

        // Whose it is, before what is judged against it (its name, its friendship).
        if (!Keep(pk => { CopyTrainer(current, pk); CopyHandler(current, pk); }) && !Keep(pk => CopyTrainer(current, pk)))
            Keep(pk => { pk.Language = current.Language; if (!pk.IsNicknamed) pk.ClearNickname(); });

        if (made.CurrentLevel != current.CurrentLevel) Keep(pk => { pk.CurrentLevel = current.CurrentLevel; Restat(pk); });
        // Too low for what it is now: at least no higher than where it was met.
        if (made.CurrentLevel > current.CurrentLevel && made.MetLevel > current.CurrentLevel && made.MetLevel < made.CurrentLevel)
            Keep(pk => { pk.CurrentLevel = pk.MetLevel; Restat(pk); });
        if (made.CurrentLevel == current.CurrentLevel) Keep(pk => pk.EXP = current.EXP);
        if (made.MetLocation == current.MetLocation)
        {
            Keep(pk => pk.MetLevel = current.MetLevel);
            Keep(pk => pk.MetDate = current.MetDate);
        }
        // The nature its stats follow, which a mint changes: the one chosen even where its own can't be.
        if (current.Format >= 8) Keep(pk => { pk.StatAlignment = current.StatAlignment; Restat(pk); });
        Keep(pk =>
        {
            (pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE) =
                (current.IV_HP, current.IV_ATK, current.IV_DEF, current.IV_SPA, current.IV_SPD, current.IV_SPE);
            Restat(pk);
        });
        Keep(pk => { pk.SetEVs(EvsOf(current)); Restat(pk); });
        if (current is IHyperTrain trained) Keep(pk => { ((IHyperTrain)pk).HyperTrainFlags = trained.HyperTrainFlags; Restat(pk); });
        if (current is IAwakened awake) Keep(pk =>
        {
            var to = (IAwakened)pk;
            (to.AV_HP, to.AV_ATK, to.AV_DEF, to.AV_SPE, to.AV_SPA, to.AV_SPD) = (awake.AV_HP, awake.AV_ATK, awake.AV_DEF, awake.AV_SPE, awake.AV_SPA, awake.AV_SPD);
            Restat(pk);
        });
        if (current is IGanbaru effort) Keep(pk =>
        {
            var to = (IGanbaru)pk;
            (to.GV_HP, to.GV_ATK, to.GV_DEF, to.GV_SPE, to.GV_SPA, to.GV_SPD) = (effort.GV_HP, effort.GV_ATK, effort.GV_DEF, effort.GV_SPE, effort.GV_SPA, effort.GV_SPD);
            Restat(pk);
        });

        if (current.Format >= 3 && made.Ability != current.Ability && current.PersonalInfo.GetIndexOfAbility(current.Ability) is >= 0 and var own)
            Keep(pk => pk.RefreshAbility(current.PersonalInfo.GetAbilityAtIndex(current.AbilityNumber >> 1) == current.Ability ? current.AbilityNumber >> 1 : own));
        Keep(pk => pk.Ball = current.Ball);
        Keep(pk => pk.HeldItem = current.HeldItem);
        if (current.IsNicknamed) Keep(pk => pk.SetNickname(current.Nickname));
        else if (made.IsNicknamed) Keep(pk => pk.ClearNickname());
        Keep(pk => pk.OriginalTrainerFriendship = current.OriginalTrainerFriendship);
        if (current.Format >= 2) Keep(pk => (pk.PokerusStrain, pk.PokerusDays) = (current.PokerusStrain, current.PokerusDays));

        if (current is IGigantamax giant) Keep(pk => ((IGigantamax)pk).CanGigantamax = giant.CanGigantamax);
        if (current is IDynamaxLevel dynamax) Keep(pk => ((IDynamaxLevel)pk).DynamaxLevel = dynamax.DynamaxLevel);
        if (current is ITeraType tera) Keep(pk => ((ITeraType)pk).TeraTypeOverride = tera.TeraTypeOverride);
        if (current is IScaledSize size) Keep(pk =>
        {
            (((IScaledSize)pk).HeightScalar, ((IScaledSize)pk).WeightScalar) = (size.HeightScalar, size.WeightScalar);
            if (current is IScaledSize3 whole) ((IScaledSize3)pk).Scale = whole.Scale;
        });
        if (current is IContestStats shows) Keep(pk =>
        {
            var to = (IContestStats)pk;
            (to.ContestCool, to.ContestBeauty, to.ContestCute, to.ContestSmart, to.ContestTough, to.ContestSheen) =
                (shows.ContestCool, shows.ContestBeauty, shows.ContestCute, shows.ContestSmart, shows.ContestTough, shows.ContestSheen);
        });
        if (current is IAppliedMarkings<bool> marks) Keep(pk => CopyMarkings(marks, (IAppliedMarkings<bool>)pk));
        if (current is IAppliedMarkings<MarkingColor> colours) Keep(pk => CopyMarkings(colours, (IAppliedMarkings<MarkingColor>)pk));

        var ribbons = RibbonInfo.GetRibbonInfo(current).Where(ribbon => ribbon.HasRibbon || ribbon.RibbonCount > 0).ToList();
        if (ribbons.Count > 0 && !Keep(pk => ribbons.ForEach(ribbon => SetRibbon(pk, ribbon))))
            foreach (var ribbon in ribbons) Keep(pk => SetRibbon(pk, ribbon));
        if (current is IRibbonSetAffixed worn) Keep(pk => ((IRibbonSetAffixed)pk).AffixedRibbon = worn.AffixedRibbon);

        return WithItsRecords(WithItsMoves(made, current), current);
    }

    /// <summary>Its level, training and item are what a player put into it: a change of colour never costs them.</summary>
    internal static bool IsAsTrained(PKM made, PKM current) =>
        made.CurrentLevel == current.CurrentLevel && made.HeldItem == current.HeldItem && EvsOf(made).SequenceEqual(EvsOf(current));

    /// <summary>Each move it knew goes back when it can still be known, never over another of its own: only the impossible ones are replaced.</summary>
    private static PKM WithItsMoves(PKM repaired, PKM current)
    {
        ushort[] own = [current.Move1, current.Move2, current.Move3, current.Move4];
        for (var i = 0; i < 4; i++)
        {
            var (at, move) = (i, own[i]);
            if (move == 0 || repaired.HasMove(move)) continue;
            if (repaired.GetMove(at) is var there && there != 0 && own.Contains(there))
                at = Enumerable.Range(0, 4).First(slot => repaired.GetMove(slot) is var known && (known == 0 || !own.Contains(known)));
            repaired = TryKeep(repaired, pk =>
            {
                pk.SetMove(at, move);
                pk.FixMoves();
                pk.HealPP();
                if (pk is ITechRecord records) records.SetRecordFlags([pk.Move1, pk.Move2, pk.Move3, pk.Move4], new LegalityAnalysis(pk).Info.EvoChainsAllGens.Get(pk.Context));
            });
        }
        return repaired;
    }

    /// <summary>The TRs and TMs it was taught stay learned when one move is replaced.</summary>
    private static PKM WithItsRecords(PKM repaired, PKM current)
    {
        if (current is not ITechRecord had || repaired is not ITechRecord has) return repaired;
        var lost = Enumerable.Range(0, had.Permit.RecordCountUsed).Where(i => had.GetMoveRecordFlag(i) && !has.GetMoveRecordFlag(i)).ToList();
        if (lost.Count == 0) return repaired;
        var all = TryKeep(repaired, pk => lost.ForEach(i => ((ITechRecord)pk).SetMoveRecordFlag(i)));
        if (!ReferenceEquals(all, repaired)) return all;
        foreach (var i in lost) repaired = TryKeep(repaired, pk => ((ITechRecord)pk).SetMoveRecordFlag(i));
        return repaired;
    }

    private static void CopyTrainer(PKM from, PKM to)
    {
        (to.TID16, to.SID16) = (from.TID16, from.SID16);
        to.OriginalTrainerName = from.OriginalTrainerName;
        to.OriginalTrainerGender = from.OriginalTrainerGender;
        to.Language = from.Language;
        if (!to.IsNicknamed) to.ClearNickname();
    }

    private static void CopyHandler(PKM from, PKM to)
    {
        to.HandlingTrainerName = from.HandlingTrainerName;
        to.HandlingTrainerGender = from.HandlingTrainerGender;
        to.HandlingTrainerFriendship = from.HandlingTrainerFriendship;
        to.CurrentHandler = from.CurrentHandler;
        if (from is IHandlerLanguage spoken && to is IHandlerLanguage speaks) speaks.HandlingTrainerLanguage = spoken.HandlingTrainerLanguage;
        if (from is IMemoryHT memory && to is IMemoryHT remembers)
            (remembers.HandlingTrainerMemory, remembers.HandlingTrainerMemoryVariable, remembers.HandlingTrainerMemoryFeeling, remembers.HandlingTrainerMemoryIntensity) =
                (memory.HandlingTrainerMemory, memory.HandlingTrainerMemoryVariable, memory.HandlingTrainerMemoryFeeling, memory.HandlingTrainerMemoryIntensity);
    }

    private static void CopyMarkings<T>(IAppliedMarkings<T> from, IAppliedMarkings<T> to) where T : unmanaged
    {
        for (var i = 0; i < Math.Min(from.MarkingCount, to.MarkingCount); i++) to.SetMarking(i, from.GetMarking(i));
    }

    private static void SetRibbon(PKM pk, RibbonInfo ribbon) =>
        ReflectUtil.SetValue(pk, ribbon.Name, ribbon.Type is RibbonValueType.Boolean ? ribbon.HasRibbon : ribbon.RibbonCount);

    private static int[] EvsOf(PKM pk)
    {
        var evs = new int[6];
        pk.GetEVs(evs);
        return evs;
    }
}
