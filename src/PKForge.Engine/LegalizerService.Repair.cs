using System.Diagnostics;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

public sealed partial class LegalizerService
{
    /// <summary>
    /// An illegal Pokémon made legal, or null and why it can't be. What is wrong is corrected where it is first
    /// (a move, a ball, the level): the Pokémon stays the one it was. It is made again from its origin only when
    /// that is not enough, and then with what it can have: Auto-Legality looks for a Pokémon that knows the very
    /// moves it is given, so a single impossible one, a level too low or an ability of another species makes it
    /// find nothing at all, for any Pokémon.
    /// </summary>
    internal static PKM? Repair(SaveFile save, PKM current, out string why)
    {
        var repaired = Repaired(save, current, out why);
        // The party keeps its stats with it: they follow the level and training it now has.
        if (repaired is { PartyStatsPresent: true }) Restat(repaired);
        repaired?.RefreshChecksum();
        return repaired;
    }

    private static PKM? Repaired(SaveFile save, PKM current, out string why)
    {
        why = "";
        if (!save.Personal.IsPresentInGame(current.Species, 0) && !save.Personal.IsPresentInGame(current.Species, current.Form))
        {
            why = $"{NameOf(current)} doesn't exist in this game.";
            return null;
        }

        // One search may take Auto-Legality's fifteen seconds: no other is started once they went by.
        var clock = Stopwatch.StartNew();
        bool Late() => clock.Elapsed.TotalSeconds >= 12;
        var before = new LegalityAnalysis(current);
        var mended = InPlace(save, current);
        if (IsRepairOf(current, mended) && (mended.MetLocation == current.MetLocation || !IsMetHere(before))) return mended;

        // Under the level it evolves at, looking for it as it is takes half a minute to find nothing.
        if (!current.IsEgg && EvolvesAt(save, current) is var due && current.CurrentLevel < due)
        {
            var older = WithPossibleAbility(current);
            older.CurrentLevel = due;
            if (Found(older) is { } evolved && evolved.MetLocation == current.MetLocation) return evolved;
        }

        var again = MadeAgain(save, current, current);
        if (IsRepairOf(current, again) && again.MetLocation == current.MetLocation) return again;
        if (IsRepairOf(current, mended)) return mended;
        if (IsRepairOf(current, again)) return again;

        // From here on only with what it can have: its own abilities, a level it can be, moves it learns.
        var possible = WithPossibleLevel(save, WithPossibleAbility(current));
        LegalityAssistService.Suggest(LegalityFix.CurrentMoves, possible, new LegalityAnalysis(possible), save);
        if (!Late() && Found(possible) is { } known) return known;
        possible.SetMoves([0, 0, 0, 0]);
        if (!Late() && Found(possible) is { } free) return free;
        // A level under the one it evolves at is for a rare gift: worth a search even late, it is what most evolved ones lack.
        if (EvolvesAt(save, possible) is var grown && possible.CurrentLevel < grown)
        {
            possible.CurrentLevel = grown;
            if (Found(possible) is { } adult) return adult;
        }

        // Some shiny ones exist only from a level on: the highest finds them, and it goes back down as far as it can.
        if (!Late() && possible is { IsShiny: true, IsEgg: false, CurrentLevel: < 100 })
        {
            possible.CurrentLevel = 100;
            if (Found(possible) is { } bright) return bright;
        }

        why = WhyStuck(save, current, possible, Late());
        return null;

        PKM? Found(PKM asked)
        {
            asked.RefreshChecksum();
            var found = MadeAgain(save, asked, current);
            if (found.MoveCount == 0 && found.Species == current.Species)
            {
                LegalityAssistService.Suggest(LegalityFix.CurrentMoves, found, new LegalityAnalysis(found), save);
                found.RefreshChecksum();
            }
            return IsRepairOf(current, found) ? found : null;
        }
    }

    /// <summary>Made again from its origin, then given back all it had that it can still have.</summary>
    private static PKM MadeAgain(SaveFile save, PKM asked, PKM current) => GiveBack(LegalizeKeepingOrigin(save, asked), current);

    /// <summary>Its stats worked out again, and in Let's Go its CP, which is checked too.</summary>
    private static void Restat(PKM pk)
    {
        if (pk is PB7 partner)
        {
            // Every level gives it some awakening values, which it must have.
            Span<byte> least = stackalloc byte[6];
            AwakeningUtil.SetExpectedMinimumAVs(partner, least); // Speed last there, not in the middle.
            partner.AV_HP = Math.Max(partner.AV_HP, least[0]);
            partner.AV_ATK = Math.Max(partner.AV_ATK, least[1]);
            partner.AV_DEF = Math.Max(partner.AV_DEF, least[2]);
            partner.AV_SPA = Math.Max(partner.AV_SPA, least[3]);
            partner.AV_SPD = Math.Max(partner.AV_SPD, least[4]);
            partner.AV_SPE = Math.Max(partner.AV_SPE, least[5]);
            partner.ResetCalculatedValues();
        }
        pk.ResetPartyStats();
    }

    private static bool IsMetHere(LegalityAnalysis analysis) =>
        analysis.Results.All(check => check.Valid || check.Identifier is not CheckIdentifier.Encounter);

    /// <summary>A repair is legal, of the same species, and as shiny as it was: a shiny is never lost to a repair.</summary>
    private static bool IsRepairOf(PKM current, PKM repaired) =>
        repaired.Species == current.Species && repaired.IsShiny == current.IsShiny && repaired.IsEgg == current.IsEgg
        && new LegalityAnalysis(repaired).Valid;

    private static PKM InPlace(SaveFile save, PKM current)
    {
        if (AtItsOwnPlace(save, current) is { } stayed) return Whole(stayed);
        var pk = LegalityAssistService.FixAllSafe(Tidied(current), save).Candidate;
        pk.RefreshChecksum();
        if (new LegalityAnalysis(pk).Valid) return Whole(pk);
        pk = LegalityAssistService.FixAllSafe(Tidied(WithPossibleLevel(save, WithPossibleAbility(current))), save).Candidate;
        pk.RefreshChecksum();
        if (!new LegalityAnalysis(pk).Valid) pk = Tidied(pk);
        return new LegalityAnalysis(pk).Valid ? Whole(pk) : pk;

        // An egg's moves are its parents', in their order: nothing to put back.
        PKM Whole(PKM mended) => mended.IsEgg ? mended : WithItsRecords(WithItsMoves(mended, current), current);
    }

    /// <summary>
    /// A level that doesn't go with its catch or its evolution: met a little lower, or grown just enough, at the
    /// place it already comes from. The suggestions would move the catch elsewhere and take its training with it.
    /// </summary>
    private static PKM? AtItsOwnPlace(SaveFile save, PKM current)
    {
        if (current.IsEgg || current.Format < 3 || !AboutLevel(current)) return null;
        var able = WithPossibleAbility(current);
        for (var met = current.CurrentLevel; met < current.MetLevel && met > 0; met--)
        {
            var trial = able.Clone();
            trial.MetLevel = met;
            if (Mended(trial) is { } sooner) return sooner;
        }
        int[] levels = [current.MetLevel, current.MetLevel + 1, EvolvesAt(save, current), LeastLevel(save, current.Species, current.Form) ?? 0];
        foreach (var level in levels.Where(level => level > current.CurrentLevel && level <= 100).Distinct().Order())
        {
            var trial = able.Clone();
            trial.CurrentLevel = (byte)level;
            if (Mended(trial) is { } grown) return grown;
        }
        return null;

        PKM? Mended(PKM trial)
        {
            trial = Tidied(trial);
            if (AboutLevel(trial)) return null;
            trial = LegalityAssistService.FixAllSafe(trial, save).Candidate;
            trial.RefreshChecksum();
            return trial.MetLocation == current.MetLocation && new LegalityAnalysis(trial).Valid ? trial : null;
        }

        static bool AboutLevel(PKM pk) => new LegalityAnalysis(pk).Results.Any(check => !check.Valid
            && check.Identifier is CheckIdentifier.Level or CheckIdentifier.Evolution or CheckIdentifier.Encounter);
    }

    /// <summary>What no suggestion covers: ribbons it can't have, a mint that does nothing, Let's Go's growth.</summary>
    private static PKM Tidied(PKM current)
    {
        var pk = current.Clone();
        // The one neutral mint is Serious: the other neutral natures give the very same stats.
        if (pk.Format >= 8 && pk.StatAlignment != pk.Nature && (byte)pk.StatAlignment < 25 && (byte)pk.StatAlignment % 6 == 0)
            pk.StatAlignment = Nature.Serious;
        if (pk.Format >= 6 || pk.PersonalInfo.Genderless) pk.Gender = pk.GetSaneGender();
        if (FormFollowsGender(pk) && pk.Form != pk.Gender)
        {
            pk.Form = pk.Gender;
            pk.RefreshAbility(pk.AbilityNumber >> 1);
        }
        if (pk is PB7) Restat(pk);
        pk.RefreshChecksum();
        var analysis = new LegalityAnalysis(pk);
        if (analysis.Valid) return pk;
        bool Wrong(CheckIdentifier about) => analysis.Results.Any(check => !check.Valid && check.Identifier == about);
        // Bottle caps ask for a level: under it, the training it could not have had yet goes.
        if (pk is IHyperTrain { HyperTrainFlags: not 0 } trained && Wrong(CheckIdentifier.Training)) trained.HyperTrainFlags = 0;
        if (pk.HeldItem != 0 && (pk.IsEgg || Wrong(CheckIdentifier.HeldItem))) pk.HeldItem = 0;
        if (pk.IsEgg)
        {
            // Its format, not its origin: an egg of Scarlet or Violet doesn't say yet which game it comes from.
            var level = EggStateLegality.GetEggLevel(pk.Format);
            if (pk.CurrentLevel != level) pk.CurrentLevel = level;
            if (Wrong(CheckIdentifier.Egg) || Wrong(CheckIdentifier.Nickname)) NameTheEgg(pk);
        }
        else if (Wrong(CheckIdentifier.Nickname))
        {
            pk.ClearNickname();
        }
        if (pk is PA9 grown) WithPossiblePlusMoves(grown);
        pk.RefreshChecksum();
        analysis = new LegalityAnalysis(pk);
        if (analysis.Results.Any(check => !check.Valid && check.Identifier is CheckIdentifier.Ribbon or CheckIdentifier.RibbonMark))
        {
            RibbonApplicator.FixInvalidRibbons(new RibbonVerifierArguments(pk, analysis.EncounterMatch, analysis.Info.EvoChainsAllGens));
            pk.RefreshChecksum();
        }
        return pk;
    }

    private static bool FormFollowsGender(PKM pk) =>
        (Species)pk.Species is Species.Meowstic or Species.Indeedee or Species.Basculegion or Species.Oinkologne && pk.Form <= 1 && pk.Gender <= 1;

    private static void NameTheEgg(PKM egg)
    {
        // Generation 2 tells the language by the name, and an egg's own name says none.
        if (egg is GBPKM && Enumerable.Range(1, 8).Any(language => egg.Nickname == SpeciesName.GetEggName(language, egg.Format))) return;
        var name = SpeciesName.GetEggName(egg is GBPKM old ? old.GuessedLanguage() : egg.Language, egg.Format);
        var flag = EggStateLegality.IsNicknameFlagSet(egg);
        if (egg.Nickname == name && egg.IsNicknamed == flag) return;
        // The flag first: writing it puts the species' name back in Generation 2.
        egg.IsNicknamed = flag;
        egg.Nickname = name;
        if (egg.Format < 8) return;
        // What an old name left behind the new one is checked too: the species' name in some games, nothing in others.
        var best = egg.Clone();
        foreach (var under in new[] { SpeciesName.GetSpeciesNameGeneration(egg.Species, egg.Language, egg.Format), "" })
        {
            var trial = egg.Clone();
            trial.NicknameTrash.Clear();
            if (under.Length > 0) trial.Nickname = under;
            trial.Nickname = name;
            if (Faults(trial) < Faults(best)) best = trial;
        }
        best.NicknameTrash.CopyTo(egg.NicknameTrash);

        static int Faults(PKM pk)
        {
            pk.RefreshChecksum();
            return new LegalityAnalysis(pk).Results.Count(check => !check.Valid);
        }
    }

    /// <summary>Legends: Z-A's Plus moves come with levels: those it can't have yet go, those it must have come.</summary>
    private static void WithPossiblePlusMoves(PA9 pk)
    {
        if (pk.PersonalInfo is not IPermitPlus permit) return;
        pk.RefreshChecksum();
        PA9 most = (PA9)pk.Clone(), least = (PA9)pk.Clone();
        most.SetPlusFlags(permit, PlusRecordApplicatorOption.LegalSeedTM);
        least.SetPlusFlags(permit, PlusRecordApplicatorOption.LegalCurrent);
        for (var i = 0; i < permit.PlusCountTotal; i++)
            pk.SetMovePlusFlag(i, least.GetMovePlusFlag(i) || (pk.GetMovePlusFlag(i) && most.GetMovePlusFlag(i)));
    }

    private static PKM WithPossibleAbility(PKM current)
    {
        var pk = current.Clone();
        bool Wrong(PKM one) => new LegalityAnalysis(one).Results.Any(check => !check.Valid && check.Identifier is CheckIdentifier.Ability);
        if (pk.Format < 3 || !Wrong(pk)) return pk;
        foreach (var index in new[] { pk.AbilityNumber >> 1, 0, 1, 2 }.Where(i => i < pk.PersonalInfo.AbilityCount).Distinct())
        {
            var trial = current.Clone();
            trial.RefreshAbility(index);
            trial.RefreshChecksum();
            if (!Wrong(trial)) return trial;
        }
        // Judged on the whole Pokémon, which may be wrong elsewhere too: at least one of its own.
        pk.RefreshAbility(0);
        pk.RefreshChecksum();
        return pk;
    }

    private static PKM WithPossibleLevel(SaveFile save, PKM pk)
    {
        if (pk.IsEgg || LeastLevel(save, pk.Species, pk.Form) is not { } least || pk.CurrentLevel >= least) return pk;
        pk.CurrentLevel = (byte)least;
        if (pk.PartyStatsPresent || pk is PB7) Restat(pk);
        pk.RefreshChecksum();
        return pk;
    }

    /// <summary>The level its line has evolved at when it reaches this species.</summary>
    private static byte EvolvesAt(SaveFile save, PKM pk)
    {
        var tree = EvolutionTree.GetEvolutionTree(save.Context);
        var (species, form, level) = (pk.Species, pk.Form, 1);
        for (var i = 0; i < 3 && tree.Reverse.GetReverse(species, form).First is { Species: > 0 } link; i++)
        {
            level = Math.Max(level, link.Method.Level);
            (species, form) = (link.Species, link.Form);
        }
        return (byte)Math.Clamp(level, 1, 100);
    }

    private static string WhyStuck(SaveFile save, PKM current, PKM possible, bool late)
    {
        if (late) return $"No legal {NameOf(current)} like this one was found in this game.";
        if (current.IsShiny && !current.IsEgg)
        {
            var plain = possible.Clone();
            ShinySwitch.TurnOff(plain);
            plain.RefreshChecksum();
            var made = LegalizeKeepingOrigin(save, plain);
            if (made.Species == current.Species && !made.IsEgg && new LegalityAnalysis(made).Valid)
                return $"{NameOf(current)} can't be shiny here. Turn shiny off, then legalize it again.";
        }
        return $"{NameOf(current)} can't be made legal in this game.";
    }

    /// <summary>What a repair had to change, in one or two sentences; null when nothing the player would look for.</summary>
    internal static string? WhatChanged(PKM before, PKM after)
    {
        var said = new List<string>();
        if (OriginNote(before, after) is { } origin) said.Add(origin);
        if (before.CurrentLevel != after.CurrentLevel) said.Add($"It is now level {after.CurrentLevel}.");

        ushort[] MovesOf(PKM pk) => [.. new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 }.Where(move => move != 0)];
        var names = Names.movelist;
        var lost = MovesOf(before).Except(MovesOf(after)).Where(move => move < names.Length).Select(move => names[move]).ToList();
        if (lost.Count > 0) said.Add($"{And(lost)} {(lost.Count == 1 ? "was" : "were")} replaced.");

        var other = new List<string>();
        if (before.Format >= 3 && before.Ability != after.Ability) other.Add("ability");
        if (before.Format >= 3 && before.Ball != after.Ball) other.Add("Ball");
        if (before.Format >= 3 && before.Nature != after.Nature) other.Add("nature");
        if (before.Form != after.Form) other.Add("form");
        if (!IvsOf(before).SequenceEqual(IvsOf(after))) other.Add("IVs");
        if (!EvsOf(before).SequenceEqual(EvsOf(after))) other.Add(before.Format <= 2 ? "stat experience" : "EVs");
        if (before.HeldItem != after.HeldItem) other.Add("held item");
        if (before.Nickname != after.Nickname) other.Add("name");
        if (RibbonsOf(before) > RibbonsOf(after)) other.Add("ribbons");
        if (before is IHyperTrain trained && after is IHyperTrain still && trained.HyperTrainFlags != still.HyperTrainFlags) other.Add("hyper training");
        if (before.Language != after.Language) other.Add("language");
        if (before.ID32 != after.ID32 && before.OriginalTrainerName == after.OriginalTrainerName) other.Add("trainer ID");
        if (other.Count > 0) said.Add($"Its {And(other)} changed too.");
        if (before.OriginalTrainerName != after.OriginalTrainerName) said.Add($"Its Trainer is now {after.OriginalTrainerName}.");
        return said.Count == 0 ? null : string.Join(" ", said);
    }

    private static int RibbonsOf(PKM pk) => RibbonInfo.GetRibbonInfo(pk).Count(ribbon => ribbon.HasRibbon || ribbon.RibbonCount > 0);

    private static int[] IvsOf(PKM pk) => [pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPA, pk.IV_SPD, pk.IV_SPE];

    private static readonly GameStrings Names = GameInfo.GetStrings("en");

    private static string NameOf(PKM pk) => pk.Species < Names.specieslist.Length ? Names.specieslist[pk.Species] : "This Pokémon";

    private static string And(IReadOnlyList<string> words) =>
        words.Count == 1 ? words[0] : $"{string.Join(", ", words.Take(words.Count - 1))} and {words[^1]}";
}
