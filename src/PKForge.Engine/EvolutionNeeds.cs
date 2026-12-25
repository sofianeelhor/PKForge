using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>What each way asks for, in parts: its two short lines for the menu, its conditions one by one, and how to get a move it lacks.</summary>
public sealed partial class EvolutionService
{
    /// <summary>
    /// Every condition of the way as it stands now; it can go when all of them hold. Trades always do (the
    /// partner is simulated), but for what it holds; what PKForge cannot observe (places, weather, counters)
    /// never does.
    /// </summary>
    private static EvolutionConditions Look(SaveFile sav, PKM pk, Candidate c, string[] items, bool bagFree = false)
    {
        var m = c.Method;
        var way = new EvolutionConditions();
        if (m.Method.IsTrade)
        {
            way.NoEverstone(ItemName(items, pk.HeldItem) != "Everstone");
            if (m.Method == EvolutionType.TradeHeldItem) way.Holding(pk.HeldItem == m.Argument, ItemName(items, m.Argument));
            return way;
        }
        if (InTheGame(m) is { } elsewhere) way.OnlyInGame(elsewhere.Kind, elsewhere.Words);

        // ── What it was born with ──
        switch (m.Method)
        {
            case EvolutionType.UseItemMale or EvolutionType.LevelUpMale or EvolutionType.LevelUpRecoilDamageMale:
                way.Gender(pk.Gender, 0);
                break;
            case EvolutionType.UseItemFemale or EvolutionType.LevelUpFemale or EvolutionType.LevelUpFormFemale1 or EvolutionType.LevelUpRecoilDamageFemale:
                way.Gender(pk.Gender, 1);
                break;
            case EvolutionType.LevelUpECl5 or EvolutionType.LevelUpECgeq5:
            {
                var silcoon = WurmpleUtil.GetWurmpleEvoVal(pk.EncryptionConstant) == WurmpleEvolution.Silcoon;
                way.Birth(silcoon == (m.Method == EvolutionType.LevelUpECl5), $"Born for {SpeciesName((ushort)(silcoon ? Species.Silcoon : Species.Cascoon))}");
                break;
            }
            case EvolutionType.LevelUpKnowMoveEC100 or EvolutionType.LevelUpKnowMoveECElse or EvolutionType.LevelUpInBattleEC100 or EvolutionType.LevelUpInBattleECElse:
                way.Birth(m.Check(pk, pk.CurrentLevel, 1, false, EvolutionRuleTweak.Default) != EvolutionCheckResult.WrongEC, "Fixed at birth");
                break;
            // PKHeX compares the nature with the form it has, which a Toxel does not have yet.
            case EvolutionType.LevelUpNatureAmped or EvolutionType.LevelUpNatureLowKey:
                way.Look(EvolutionNeedKind.Nature, ToxtricityUtil.GetAmpLowKeyResult(pk.Nature) == c.Form, ("Another nature", $"It's {Strings.Value.natures[(int)pk.Nature]}"),
                    ("Nature", "The right one"), EvolutionConditions.WrongBirth, lasting: true);
                break;
        }

        // ── What it has by now ──
        switch (m.Method)
        {
            case var used when IsItemUsed(used):
                way.InBag(bagFree || BagCount(sav, m.Argument) > 0, ItemName(items, m.Argument));
                break;
            case EvolutionType.LevelUpFriendship or EvolutionType.LevelUpFriendshipMorning or EvolutionType.LevelUpFriendshipNight:
                way.Friendship(pk.CurrentFriendship, FriendshipOf(pk));
                break;
            case EvolutionType.LevelUpHeldItemDay or EvolutionType.LevelUpHeldItemNight:
                way.Holding(pk.HeldItem == m.Argument, ItemName(items, m.Argument));
                break;
            case EvolutionType.LevelUpKnowMove or EvolutionType.LevelUpKnowMoveEC100 or EvolutionType.LevelUpKnowMoveECElse:
                way.Knowing(pk.HasMove(m.Argument), MoveName(m.Argument));
                break;
            case EvolutionType.LevelUpAffection50MoveType:
            {
                var type = TypeFacts.Name(m.Argument);
                var known = MoveOfType(pk, m.Argument);
                way.Look(EvolutionNeedKind.Move, known != 0, ($"A {type} move", "It knows none"), ("Knows", MoveName(known)), $"It has to know a {type} move first.");
                if (pk is IAffection liked && pk.Format < 8)
                {
                    var affection = pk.CurrentHandler == 0 ? liked.OriginalTrainerAffection : liked.HandlingTrainerAffection;
                    way.Look(EvolutionNeedKind.Affection, affection >= 50, ("More affection", $"{affection} of 50"), ("Affection", "High enough"), $"Affection is {affection}; it needs 50+ and a level up.");
                }
                else way.Friendship(pk.CurrentFriendship, FriendshipOf(pk));
                break;
            }
            case EvolutionType.LevelUpBeauty:
            {
                var beauty = pk is IContestStatsReadOnly contest ? contest.ContestBeauty : 0;
                way.Look(EvolutionNeedKind.Beauty, beauty >= m.Argument, ("More Beauty", $"{beauty} of {m.Argument}"), ("Beauty", "High enough"), $"Its Beauty is {beauty}; it needs {m.Argument}+ and a level up.");
                break;
            }
            // The game compares what they are worth now, wherever it is kept: a boxed one stores none.
            case EvolutionType.LevelUpATK or EvolutionType.LevelUpDEF or EvolutionType.LevelUpAeqD:
            {
                var stats = StatsOf(pk);
                way.Balance(stats[1], stats[2], m.Method switch { EvolutionType.LevelUpATK => 1, EvolutionType.LevelUpDEF => -1, _ => 0 });
                break;
            }
        }

        if (m.Method.IsLevelUpRequired) way.Level(OldEnough(pk, m), pk.CurrentLevel, m.Level);
        return way;
    }

    /// <summary>PKHeX's own level check, without the way's other conditions. The game evolves on a level-up,
    /// so a mon still at its met level must be leveled once first.</summary>
    private static bool OldEnough(PKM pk, EvolutionMethod m) =>
        !m.Method.IsLevelUpRequired || (m with { Method = EvolutionType.LevelUp }).Check(pk, pk.CurrentLevel, pk.Format <= 2 ? (byte)1 : pk.MetLevel, false, EvolutionRuleTweak.Default) == EvolutionCheckResult.Valid;

    /// <summary>The first move it knows of a type, as its game types it; 0 when it knows none.</summary>
    private static ushort MoveOfType(PKM pk, int type)
    {
        for (var i = 0; i < 4; i++)
            if (pk.GetMove(i) is > 0 and var move && MoveInfo.GetType(move, pk.Context) == type) return move;
        return 0;
    }

    /// <summary>The part of a way only its game can tell, in the words that follow "Level up"; null when PKForge can see all of it.</summary>
    private static (EvolutionNeedKind Kind, string Words)? InTheGame(EvolutionMethod m) => m.Method switch
    {
        EvolutionType.LevelUpElectric => (EvolutionNeedKind.Place, "at a magnetic field"),
        EvolutionType.LevelUpForest => (EvolutionNeedKind.Place, "near a Moss Rock"),
        EvolutionType.LevelUpCold => (EvolutionNeedKind.Place, "near an Ice Rock"),
        EvolutionType.LevelUpSummit => (EvolutionNeedKind.Place, "at Mount Lanakila"),
        EvolutionType.LevelUpWormhole or EvolutionType.UseItemWormhole => (EvolutionNeedKind.Place, "in Ultra Space"),
        EvolutionType.TowerOfDarkness => (EvolutionNeedKind.Place, "Tower of Darkness"),
        EvolutionType.TowerOfWaters => (EvolutionNeedKind.Place, "Tower of Waters"),
        EvolutionType.Hisui => (EvolutionNeedKind.Place, "in Hisui"),
        EvolutionType.LevelUpUnionCircle => (EvolutionNeedKind.Place, "in a Union Circle"),
        EvolutionType.LevelUpMorning => (EvolutionNeedKind.Time, "by day"),
        EvolutionType.LevelUpNight => (EvolutionNeedKind.Time, "at night"),
        EvolutionType.LevelUpDusk => (EvolutionNeedKind.Time, "at dusk"),
        EvolutionType.UseItemFullMoon => (EvolutionNeedKind.Time, "under a full moon"),
        EvolutionType.LevelUpWeather => (EvolutionNeedKind.Time, "in rain or fog"),
        EvolutionType.LevelUpWithTeammate => (EvolutionNeedKind.Party, $"with a {SpeciesName(m.Argument)}"),
        EvolutionType.LevelUpMoveType => (EvolutionNeedKind.Party, "beside a Dark type"),
        EvolutionType.CriticalHitsInBattle => (EvolutionNeedKind.Battle, "3 critical hits"),
        EvolutionType.HitPointsLostInBattle => (EvolutionNeedKind.Battle, "49 HP lost"),
        EvolutionType.LevelUpInBattleEC100 or EvolutionType.LevelUpInBattleECElse => (EvolutionNeedKind.Battle, "in a battle"),
        EvolutionType.LevelUpDefeatEquals => (EvolutionNeedKind.Battle, "after 3 Bisharp"),
        EvolutionType.LevelUpUseMoveSpecial => (EvolutionNeedKind.Battle, "after 20 Rage Fists"),
        EvolutionType.LevelUpRecoilDamageMale or EvolutionType.LevelUpRecoilDamageFemale => (EvolutionNeedKind.Battle, "after 294 HP recoil"),
        EvolutionType.UseMoveAgileStyle => (EvolutionNeedKind.Battle, "20 Agile moves"),
        EvolutionType.UseMoveStrongStyle => (EvolutionNeedKind.Battle, "20 Strong moves"),
        EvolutionType.UseMoveBarbBarrage => (EvolutionNeedKind.Battle, "20 Barb Barrages"),
        EvolutionType.LevelUpInverted => (EvolutionNeedKind.Other, "upside down"),
        EvolutionType.LevelUpVersion or EvolutionType.LevelUpVersionDay or EvolutionType.LevelUpVersionNight => (EvolutionNeedKind.Other, "in the right version"),
        EvolutionType.Spin => (EvolutionNeedKind.Other, "a spin with a Sweet"),
        EvolutionType.LevelUpWalkStepsWith => (EvolutionNeedKind.Other, "after 1,000 steps"),
        EvolutionType.LevelUpCollect999 => (EvolutionNeedKind.Other, "with 999 coins"),
        _ => null,
    };

    // ── What it asks for, in two short lines ──

    private static EvolutionAsk Ask(SaveFile sav, PKM pk, Candidate c, string[] items)
    {
        var m = c.Method;
        var elsewhere = InTheGame(m)?.Words ?? "";
        var item = ItemName(items, m.Argument);
        if (IsItemUsed(m.Method))
            return EvolutionAsks.Item(item, m.Method switch { EvolutionType.UseItemMale => "males only", EvolutionType.UseItemFemale => "females only", _ => elsewhere },
                EvolutionItems.IdOf(item), BagCount(sav, m.Argument));
        switch (m.Method)
        {
            case EvolutionType.Trade: return new(EvolutionAskKind.Trade, "Trade");
            case EvolutionType.TradeHeldItem: return EvolutionAsks.TradeWith(item, EvolutionItems.IdOf(item));
            case EvolutionType.TradeShelmetKarrablast: return EvolutionAsks.TradeFor(pk.Species == Karrablast ? "Shelmet" : "Karrablast");
            case EvolutionType.LevelUpHeldItemDay: return EvolutionAsks.Holding(item, "by day", EvolutionItems.IdOf(item));
            case EvolutionType.LevelUpHeldItemNight: return EvolutionAsks.Holding(item, "at night", EvolutionItems.IdOf(item));
            case EvolutionType.LevelUpKnowMove or EvolutionType.LevelUpKnowMoveEC100 or EvolutionType.LevelUpKnowMoveECElse: return EvolutionAsks.Knowing(MoveName(m.Argument));
        }
        if (!m.Method.IsLevelUpRequired) return EvolutionAsks.InTheGame(InTheGame(m)?.Kind == EvolutionNeedKind.Battle);
        return EvolutionAsks.LevelUp(m.Level, m.Method switch
        {
            EvolutionType.LevelUpFriendshipMorning => "by day",
            EvolutionType.LevelUpFriendshipNight => "at night",
            EvolutionType.LevelUpATK => "with more Attack",
            EvolutionType.LevelUpDEF => "with more Defense",
            EvolutionType.LevelUpAeqD => "with Attack = Defense",
            EvolutionType.LevelUpMale => "males only",
            EvolutionType.LevelUpFemale or EvolutionType.LevelUpFormFemale1 => "females only",
            EvolutionType.LevelUpBeauty => "with high Beauty",
            EvolutionType.LevelUpAffection50MoveType => $"knowing a {TypeFacts.Name(m.Argument)} move",
            _ => elsewhere,
        });
    }

    // ── The move it lacks ──

    /// <summary>Where its game gives the one move that is missing, when nothing else is; null when it has no such place.</summary>
    private static string? Hint(SaveFile sav, PKM pk, Candidate c, EvolutionConditions way)
    {
        if (way.Facts.Where(need => !need.Met).Select(need => need.Kind).ToArray() is not [EvolutionNeedKind.Move]) return null;
        var any = c.Method.Method == EvolutionType.LevelUpAffection50MoveType;
        var fit = LearnedAt(sav, pk.Species, pk.Form)
            .Where(learned => learned.Move != 0 && (any ? MoveInfo.GetType(learned.Move, pk.Context) == c.Method.Argument : learned.Move == c.Method.Argument)).ToArray();
        if (fit.Length == 0) return null;
        // Legends: Arceus and the games of Gen 9 let it take back a move from its own page.
        if (fit.Any(learned => learned.Level <= pk.CurrentLevel))
            return pk.Context is EntityContext.Gen8a || pk.Format >= 9 ? $"It can remember {(any ? "one" : MoveName(c.Method.Argument))} from its moves"
                : $"The Move Reminder can teach it {(any ? "one" : MoveName(c.Method.Argument))}";
        var (next, level) = fit.MinBy(learned => learned.Level);
        return $"It learns {MoveName(next)} at Lv. {level}";
    }
}
