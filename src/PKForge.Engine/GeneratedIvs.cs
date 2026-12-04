using System.Diagnostics;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// The generator's IV modes on a legal Pokémon. Auto-Legality asks for 31 everywhere, and in
/// Gen 3/4 it even searches the PID that gives six 31s, so every created Pokémon came out
/// perfect. "Random" and "legal minimum" re-roll the IVs within what the encounter allows: its
/// guaranteed perfect IVs stay, fixed IVs stay, and where the PID and IVs come from one seed
/// (Gen 3/4, Sword/Shield overworld) the encounter itself rolls a new matching pair with the
/// same nature, gender, ability and shininess. Every candidate must stay legal, or the Pokémon
/// is returned as it was.
/// </summary>
internal static class GeneratedIvs
{
    private const int DirectTries = 12;
    private const int RerollTries = 48;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(3);

    /// <param name="kept">True when the encounter fixes the IVs, so they stay as generated.</param>
    public static PKM Apply(PKM pk, GeneratedIvMode mode, out bool kept) => Apply(pk, mode, Util.Rand, out kept);

    public static PKM Apply(PKM pk, GeneratedIvMode mode, Random random, out bool kept)
    {
        kept = false;
        if (mode == GeneratedIvMode.Perfect)
            return pk;
        var analysis = new LegalityAnalysis(pk);
        if (!analysis.Valid)
            return pk;
        var encounter = analysis.EncounterMatch;
        if (encounter is IFixedIVSet { IVs.IsSpecified: true })
        {
            kept = true;
            return pk;
        }

        var minimum = mode == GeneratedIvMode.LegalMinimum;
        var flawless = encounter is IFlawlessIVCount f ? f.FlawlessIVCount : 0;
        var timer = Stopwatch.StartNew();
        PKM? best = null;

        // 1. Most origins store the IVs apart from the PID: write them, the guaranteed 31s kept.
        var direct = pk.Format <= 2 ? (minimum ? 16 : 32) : (minimum ? 6 : DirectTries);
        for (var i = 0; i < direct && timer.Elapsed < Budget; i++)
        {
            var trial = pk.Clone();
            if (pk.Format <= 2)
                RollDvs(trial, minimum, i, random);
            else
                (minimum ? Zeros : EncounterCriteria.Unrestricted).SetRandomIVs(trial, flawless, random);
            if (!Keeps(pk, trial)) continue;
            if (!minimum) return trial;
            if (best is null || Sum(trial) < Sum(best)) best = trial;
        }
        if (best is not null)
            return best;

        // 2. PID and IVs from one seed: the encounter rolls a new pair that matches.
        if (pk.Format >= 3)
        {
            var criteria = Criteria(pk, minimum);
            var trainer = new SimpleTrainerInfo(pk.Version)
            {
                OT = pk.OriginalTrainerName,
                ID32 = pk.ID32,
                Gender = pk.OriginalTrainerGender,
                Language = pk.Language,
            };
            Span<int> ivs = stackalloc int[6];
            for (var i = 0; i < RerollTries && timer.Elapsed < Budget; i++)
            {
                PKM made;
                try { made = encounter.ConvertToPKM(trainer, criteria); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
                {
                    break;
                }
                var trial = pk.Clone();
                trial.PID = made.PID;
                trial.EncryptionConstant = made.EncryptionConstant;
                made.GetIVs(ivs);
                trial.SetIVs(ivs);
                if (!Keeps(pk, trial)) continue;
                if (!minimum) return trial;
                if (best is null || Sum(trial) < Sum(best)) best = trial;
            }
        }
        if (best is not null)
            return best;

        kept = true;
        return pk;
    }

    private static readonly EncounterCriteria Zeros = EncounterCriteria.Unrestricted with
    {
        IV_HP = 0, IV_ATK = 0, IV_DEF = 0, IV_SPA = 0, IV_SPD = 0, IV_SPE = 0,
    };

    /// <summary>What the encounter must reproduce: everything the PID decides on this Pokémon.</summary>
    private static EncounterCriteria Criteria(PKM pk, bool minimum)
    {
        var criteria = (minimum ? Zeros : EncounterCriteria.Unrestricted) with
        {
            Nature = pk.Nature,
            Gender = pk.Gender is 0 or 1 ? (Gender)pk.Gender : Gender.Random,
            Ability = pk.AbilityNumber switch
            {
                1 => AbilityPermission.OnlyFirst,
                2 => AbilityPermission.OnlySecond,
                4 => AbilityPermission.OnlyHidden,
                _ => AbilityPermission.Any12H,
            },
            Shiny = !pk.IsShiny ? Shiny.Never
                : pk.Format < 8 ? Shiny.Always
                : pk.ShinyXor == 0 ? Shiny.AlwaysSquare : Shiny.AlwaysStar,
        };
        return criteria;
    }

    /// <summary>Game Boy DVs (0-15). The minimum walks Attack up from 0: on Gen 2 it decides
    /// gender and shininess, so the lowest value that keeps them wins.</summary>
    private static void RollDvs(PKM pk, bool minimum, int attempt, Random random)
    {
        pk.IV_ATK = minimum ? attempt : random.Next(16);
        pk.IV_DEF = minimum ? 0 : random.Next(16);
        pk.IV_SPE = minimum ? 0 : random.Next(16);
        pk.IV_SPA = minimum ? 0 : random.Next(16); // Special
    }

    /// <summary>The trial is kept only if it is still the same Pokémon and still legal.</summary>
    private static bool Keeps(PKM original, PKM trial)
    {
        if (trial is IHyperTrain training)
            training.HyperTrainClear(); // the new IVs are its own, not bottle caps
        if (trial is IGanbaru ganbaru)
            ganbaru.SetSuggestedGanbaruValues(trial);
        trial.ResetPartyStats();
        trial.RefreshChecksum();
        return trial.Species == original.Species && trial.Form == original.Form
            && trial.Nature == original.Nature && trial.Gender == original.Gender
            && trial.IsShiny == original.IsShiny && (!trial.IsShiny || (trial.ShinyXor == 0) == (original.ShinyXor == 0))
            && trial.AbilityNumber == original.AbilityNumber && trial.Ability == original.Ability
            && new LegalityAnalysis(trial).Valid;
    }

    private static int Sum(PKM pk) => pk.IV_HP + pk.IV_ATK + pk.IV_DEF + pk.IV_SPA + pk.IV_SPD + pk.IV_SPE;
}
