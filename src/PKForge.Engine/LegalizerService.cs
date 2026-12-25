using System.Diagnostics;
using System.Text;
using PKForge.Domain;
using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace PKForge.Engine;

/// <summary>
/// Adapts the pinned Auto Legality Mod. Everything runs fully offline, in-process.
/// A generated/repaired mon is placed into the session's slot; callers then serialize
/// and write through the usual safe path (validate → backup → atomic write).
/// </summary>
public sealed partial class LegalizerService : ILegalizerService
{
    private static readonly object TrainerGenerationLock = EncounterSearch.Gate;
    private readonly GameStrings _strings = GameInfo.GetStrings("en");
    private readonly IGenerationOwnershipSettings? _ownershipSettings;

    public LegalizerService(IGenerationOwnershipSettings? ownershipSettings = null) =>
        _ownershipSettings = ownershipSettings;

    static LegalizerService()
    {
        // Our AutoMod is source-built against the exact same Core revision, so the
        // NuGet-version mismatch gate does not apply.
        APILegality.EnableDevMode = true;
        // Auto-Legality reads "Level: 50" as a VGC export and makes the Pokémon level 100: here the
        // level asked (the wizard's, a random team's band, a pasted set's) is the level made.
        APILegality.ForceLevel100for50 = false;
        // Legends: Arceus has a Poké, a Great, an Ultra and a Heavy Ball of its own, under the same names:
        // without this the older ones are asked for there, refused, and another ball is given.
        LegalEdits.ReplaceBallPrefixLA = true;
    }

    public GenerationOutcome Generate(ISaveEngineSession session, int box, int slot, GenerationRequest request)
    {
        if (session is Unbound.UnboundEngineSession unbound)
            return unbound.GenerateInto(box, slot, request);
        if (session is RadicalRed.CfruEngineSession radicalRed)
            return radicalRed.GenerateInto(box, slot, request);
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
        {
            using var standIn = StandInFor(boundless, request, out var made, out var refusal);
            return standIn is null
                ? new GenerationOutcome(false, refusal)
                : MadeForBoundless(boundless, [(box, slot)], standIn, s => Generate(s, 0, 0, made), MadeKind.One);
        }
        if (session is not SaveEngineSession engine)
            return new GenerationOutcome(false, "Pokémon cannot be generated into this save.");
        var text = BuildShowdownText(request, engine.SaveFile.Context);
        return GenerateFromShowdown(session, box, slot, text, request.AllowUnsupportedSpecies, OptionsFor(request));
    }

    public GenerationOutcome GenerateFromShowdown(ISaveEngineSession session, int box, int slot, string showdownText,
        bool allowUnsupportedSpecies = false) =>
        // A pasted set says its own IVs (Showdown's default is 31); the ribbons follow the setting.
        GenerateFromShowdown(session, box, slot, showdownText, allowUnsupportedSpecies, OptionsFor(null) with { Ivs = GeneratedIvMode.Perfect });

    /// <summary>What a generation asks beyond the set: the IV mode, whether ribbons are added, and the form,
    /// by its number. A set only spells a form, and several do not survive the spelling ("Meowstic-♀",
    /// "Pumpkaboo-Super"): null leaves the form to the set's text. <paramref name="NoGifts"/> leaves the
    /// events out of the search, and <paramref name="Ball"/> all but what can come in the ball asked for.</summary>
    internal readonly record struct GenerationOptions(GeneratedIvMode Ivs, bool AddRibbons, int? Form = null, CreatableForm? Look = null, bool NoGifts = false, BallSources? Ball = null);

    private static byte FormAsked(ShowdownSet set, GenerationOptions options) => options.Form is { } asked ? (byte)asked : set.Form;

    private GenerationOptions OptionsFor(GenerationRequest? request) => new(
        request?.Ivs ?? _ownershipSettings?.GeneratedIvs ?? GeneratedIvMode.Perfect,
        request?.AddRibbons ?? _ownershipSettings?.AddRibbonsToGenerated ?? true,
        request?.Form, request?.Look);

    private GenerationOutcome GenerateFromShowdown(ISaveEngineSession session, int box, int slot, string showdownText,
        bool allowUnsupportedSpecies, GenerationOptions options)
    {
        if (session is Unbound.UnboundEngineSession unbound)
            return unbound.GenerateFromShowdownText(box, slot, showdownText);
        if (session is RadicalRed.CfruEngineSession radicalRed)
            return radicalRed.GenerateFromShowdownText(box, slot, showdownText);
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
        {
            using var standIn = StandInFor(boundless, showdownText, out var refusal);
            return standIn is null
                ? new GenerationOutcome(false, refusal)
                : MadeForBoundless(boundless, [(box, slot)], standIn, s => GenerateFromShowdown(s, 0, 0, showdownText, false, options), MadeKind.One);
        }
        if (session is not SaveEngineSession engineSession)
            return new GenerationOutcome(false, HackRefusal.Unsupported);
        var save = engineSession.SaveFile;

        var set = ParseSet(showdownText, save);
        if (set.Species == 0)
            return new GenerationOutcome(false, "That text can't be read: there's no Pokémon in it.");
        // No ROM hack can extend a save format's species table; reject with the real
        // reason instead of a misleading legalizer failure.
        if (set.Species > save.MaxSpeciesID)
        {
            if (!allowUnsupportedSpecies) return CannotStore(save);

            var forced = BuildUnsupportedMon(save, set);
            var forcedPlaced = PlaceGenerated(save, forced, box, slot);
            return forcedPlaced is not null
                ? new GenerationOutcome(false, forcedPlaced)
                : new GenerationOutcome(true,
                    "Made with HaX mode. This game doesn't have this Pokémon, so it may not work.");
        }

        if (BattleRevolutionTrainers.FormRefusal(save, set.Species, FormAsked(set, options)) is { } lacks)
            return new GenerationOutcome(false, lacks);

        var result = GenerateLegal(engineSession, set, options, out var evsLowered, out var levelRaised, out var nameLeftOut);
        if (result.Status is not LegalizationResult.Regenerated)
            return NotFound(result.Status, set.Species, options, save);

        var created = ConvertForSave(save, Refine(result.Created, options, out var ivsKept));
        var told = Told(save, created, set) + (levelRaised ? LevelRaisedNote : "") + (evsLowered ? EvsLoweredNote : "") + (nameLeftOut ? NameLeftOutNote : "")
            + (ivsKept ? IvsKeptNote : "");
        var placed = PlaceGenerated(save, created, box, slot);
        return placed is not null ? new GenerationOutcome(false, placed) : new GenerationOutcome(true, told);
    }

    /// <summary>What is said of a Pokémon that was made: whether it is legal, the game it comes from when this one
    /// couldn't give it as asked, and the ball it is in when that is not the one asked for.</summary>
    private string Told(SaveFile save, PKM made, ShowdownSet set)
    {
        var told = !new LegalityAnalysis(made).Valid ? "Created, but it's not legal."
            : save.IsFromTrainer(made) || IsCaughtHere(save, made) ? GenerationOutcome.MadeLegal
            : TrainerInfoExtensions.IsFromTrainerNoVersion(save, made) ? $"{GenerationOutcome.MadeLegal} It comes from {GameName(made.Version)}."
            : $"{GenerationOutcome.MadeLegal} Its trainer is the event's.";
        if (BallAsked(save, set) is not { } ball || IsIn(made, ball)) return told;
        var (asked, given) = (A(_strings.balllist[(int)ball]), A(_strings.balllist[made.Ball]));
        // Impossible is only said of a ball no encounter allows: the other choices may be what stops it.
        return SourcesOf(save, made.Species, made.Form, ball) is null ? $"{told} It can't come in {asked}, so it's in {given}."
            : $"{told} PKForge couldn't make it in {asked}, so it's in {given}.";
    }

    private static string A(string ball) => ("AEIOU".Contains(char.ToUpperInvariant(ball[0])) ? "an " : "a ") + ball;

    /// <summary>
    /// Reads a Showdown set in the context of the game it is made for. PKHeX's parser reads
    /// form, item and move names in the context of "the trainer loaded last" (a process-wide
    /// value any Bank transfer changes): after a transfer into HeartGold, "Typhlosion-Hisui"
    /// would read as a Gen 4 name and lose its form.
    /// </summary>
    private static ShowdownSet ParseSet(string text, SaveFile save)
    {
        lock (TrainerGenerationLock)
        {
            RecentTrainerCache.SetRecentTrainer(save);
            // PKHeX knows Showdown's Blue-Striped, not its White-Striped, and read a red one.
            return new ShowdownSet(text.Replace("Basculin-White-Striped", "Basculin-White", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Places a generated mon: boxes overwrite the slot; the party appends
    /// (capped at six, compact like the games). Null on success, else the failure.</summary>
    private static string? PlaceGenerated(SaveFile save, PKM created, int box, int slot)
    {
        // Auto-Legality raises the level after the stats are set: a level 100 would have those of its level 5.
        // Let's Go keeps them in its boxes too.
        if (box == -1 || save is SAV7b) created.ResetPartyStats();
        if (created is PB7 letsGo)
        {
            letsGo.ResetCP();
            letsGo.RefreshChecksum();
        }
        // Surgical append: the PartyData setter would also bump records and rewrite
        // handler data for every party member. Only the newcomer's Pokédex entry is set.
        if (box == -1) return SaveEngineSession.JoinParty(save, created, NewcomerImport.For(save, created));
        save.SetBoxSlotAtIndex(created, box, slot, NewcomerImport.For(save, created));
        return null;
    }

    /// <summary>HaX generation for species beyond the save's table: a plain mon of the
    /// save's own format carrying the set details, no encounter, no legality. The games
    /// have no data for the species, so behavior is explicitly not guaranteed.</summary>
    private static PKM BuildUnsupportedMon(SaveFile save, ShowdownSet set)
    {
        var template = EntityBlank.GetBlank(save);
        if (template.Version == 0)
            template.Version = BattleRevolutionTrainers.TaughtBy(save);
        // ApplySetDetails clamps the species to the format maximum; it still fills
        // level, moves, IVs, EVs, nature (PID-aware on Gen 3/4), shiny and EC.
        template.ApplySetDetails(set);
        template.Species = (ushort)set.Species; // the actual override
        if (template.Format >= 3)
            template.Ball = (byte)Ball.Poke;
        template.OriginalTrainerName = save.OT;
        template.TID16 = save.TID16;
        if (template is not GBPKM)
            template.SID16 = save.SID16;
        template.OriginalTrainerGender = (byte)Math.Clamp((int)save.Gender, 0, 1);
        template.RefreshChecksum();
        return template;
    }

    /// <summary>Why a ROM hack's Pokémon can't be legalized: PKHeX doesn't know the hack's rules.</summary>
    private const string NoLegality = "Legality can't be checked on this ROM hack.";

    public GenerationOutcome LegalizeSlot(ISaveEngineSession session, int box, int slot)
    {
        if (session is not SaveEngineSession { SupportsLegalityAnalysis: true } engineSession)
            return new GenerationOutcome(false, NoLegality);
        var save = engineSession.SaveFile;

        // Box -1 is the party: it has its own accessors, and the box path would go out
        // of range and abort the whole mutation behind the loading overlay.
        var current = box == -1 ? save.GetPartySlotAtIndex(slot) : save.GetBoxSlotAtIndex(box, slot);
        if (current.Species == 0)
            return new GenerationOutcome(false, "Empty slot.");
        if (new LegalityAnalysis(current).Valid)
            return new GenerationOutcome(true, "Already legal.");

        if (Repair(save, current, out var why) is not { } repaired)
            return new GenerationOutcome(false, why);

        if (box == -1)
            save.SetPartySlotAtIndex(repaired, slot, EntityImportSettings.None);
        else
            save.SetBoxSlotAtIndex(repaired, box, slot, EntityImportSettings.None);
        return new GenerationOutcome(true, WhatChanged(current, repaired) is { } note ? $"Legalized. {note}" : "Legalized.");
    }

    /// <summary>
    /// Encounter order for making or repairing a Pokémon: a catch (wild or static) first,
    /// then an egg, and only then events and in-game trades, which carry another trainer.
    /// Auto-Legality's default puts eggs first, and an egg fits almost any request (it allows
    /// any PID): a caught shiny would come back hatched.
    /// </summary>
    private static readonly EncounterTypeGroup[] CatchesFirst =
        [EncounterTypeGroup.Slot, EncounterTypeGroup.Static, EncounterTypeGroup.Egg, EncounterTypeGroup.Mystery, EncounterTypeGroup.Trade];

    internal static PKM LegalizeKeepingOrigin(SaveFile save, PKM current, Shiny shinyKind = Shiny.Always)
    {
        // The search knows the DS games only: a Battle Revolution Pokémon is repaired as the one it was there.
        if (save is SAV4BR && BattleRevolutionTrainers.Convert(current, typeof(PK4), out _) is { } ds)
            return BattleRevolutionTrainers.Native(save, LegalizeKeepingOrigin(PlatinumOf(save), ds, shinyKind));

        var analysis = new LegalityAnalysis(current);
        if (current.IsEgg || current.WasEgg)
        {
            lock (TrainerGenerationLock)
            using (new AutoModTrainerScope(save))
                return save.Legalize(current.Clone(), analysis);
        }
        if (RegenerateAtOrigin(save, current, analysis, shinyKind) is { } atOrigin)
            return atOrigin;
        // The analysis's best match for a broken caught Pokémon is often an egg (eggs fit any
        // PID): handing it over would put the egg first. Only a real catch leads the search.
        var lead = analysis.EncounterOriginal is IEncounterEgg ? null : analysis;

        PKM repaired;
        lock (TrainerGenerationLock)
        using (new AutoModTrainerScope(save))
        {
            var previous = EncounterMovesetGenerator.PriorityList;
            try
            {
                EncounterMovesetGenerator.PriorityList =
                    CatchesFirst;
                repaired = save.Legalize(current.Clone(), lead); // Legalize rewrites the mon it is given
            }
            finally { EncounterMovesetGenerator.PriorityList = previous; }
        }

        if (repaired.Ball != current.Ball)
        {
            var withBall = repaired.Clone();
            withBall.Ball = current.Ball;
            withBall.RefreshChecksum();
            if (new LegalityAnalysis(withBall).Valid) repaired = withBall;
        }
        return repaired;
    }

    /// <summary>
    /// Rebuilds the Pokémon from an encounter at its own met location and game, keeping what
    /// the player asked for (shiny, gender, nature) and, where still legal, its ball, level,
    /// moves and nickname. Auto-Legality walks every encounter of the species first and ran
    /// out of time before reaching the right place; this goes straight there. Null when no
    /// encounter there yields a legal Pokémon.
    /// </summary>
    private static PKM? RegenerateAtOrigin(SaveFile save, PKM current, LegalityAnalysis analysis, Shiny shinyKind)
    {
        if (current.MetLocation == 0) return null;
        // Only the moves it can really know: an unlearnable one would rule out every encounter.
        var moves = new[] { current.Move1, current.Move2, current.Move3, current.Move4 }
            .Where((m, i) => m != 0 && analysis.Info.Moves[i].Valid).ToArray();
        // Its own trainer first: the shine is worked out from the trainer's ID, so one that was traded
        // could only stay shiny by becoming the player's.
        var its = new SimpleTrainerInfo(save)
        {
            OT = current.OriginalTrainerName, TID16 = current.TID16, SID16 = current.SID16,
            Gender = current.OriginalTrainerGender, Language = current.Language,
        };
        var mine = its.ID32 == save.ID32 && its.OT == save.OT;
        var clock = Stopwatch.StartNew();
        ITrainerInfo[] trainers = mine ? [save] : [its, save];
        // One brought from an older game says where it arrived, not where it was caught: a shadow Pokémon's
        // own catch can't be found again by its place.
        var older = analysis.EncounterMatch is { } caught and not IEncounterEgg && caught.Generation != current.Format ? caught : null;
        foreach (var trainer in trainers)
        foreach (var known in moves.Length > 0 ? new[] { moves, [] } : [moves])
            if (RegenerateAtOrigin(save, trainer, current, known, shinyKind, clock, older) is { } made) return made;
        return null;
    }

    /// <summary>What Auto-Legality needs comes after: this search leaves it the time.</summary>
    private const int OriginSeconds = 6;

    private static PKM? RegenerateAtOrigin(SaveFile save, ITrainerInfo trainer, PKM current, ushort[] moves, Shiny shinyKind, Stopwatch clock, IEncounterable? older)
    {
        if (clock.Elapsed.TotalSeconds >= OriginSeconds) return null;
        var template = current.Clone();
        var here = EncounterSearch.Find(template, save, moves,
            e => e is not IEncounterEgg && e is ILocation l && l.Location == current.MetLocation
                // Every letter of Unown has its own chamber: the others would all be rolled for nothing.
                && !(e.Species == (int)Species.Unown && e.Form != current.Form && e.Form < 28), 32, current.Version);
        if (older is not null) here.Insert(0, older);
        var criteria = new EncounterCriteria
        {
            Shiny = current.IsShiny ? shinyKind : Shiny.Never,
            Nature = current.Nature,
        };
        var gender = current.GetSaneGender();
        foreach (var encounter in here)
        {
            if (clock.Elapsed.TotalSeconds >= OriginSeconds) return null;
            PKM made;
            // PKHeX rolls until the gender asked comes, forever when the species met there never has it.
            criteria = criteria with
            {
                Gender = gender is 0 or 1 && EntityGender.GetGenderRatio(encounter.Species) is > PersonalInfo.RatioMagicMale and < PersonalInfo.RatioMagicFemale
                    ? (Gender)gender : Gender.Random,
            };
            try { made = encounter.ConvertToPKM(trainer, criteria); }
            catch (ArgumentException) { continue; }
            if (made.GetType() != current.GetType())
            {
                if (EntityConverter.ConvertToType(made, current.GetType(), out _) is not { } brought) continue;
                made = brought;
            }
            // Sword/Shield overworld catches derive the PID from a seed and the generator
            // ignores the shiny request: search for a seed that gives the asked shininess.
            if (!IsShinyAsAsked(made, current.IsShiny, shinyKind) && made is PK8 pk8
                && encounter is EncounterSlot8 slot8 && slot8.GetRequirement(pk8) == OverworldCorrelation8Requirement.MustHave)
                Overworld8RNG.ApplyDetails(pk8, criteria, current.IsShiny ? shinyKind : Shiny.Never);

            // Some generators (Gen 5 wild slots) ignore the shiny request; set it afterwards.
            // Each try rolls a new PID, and only some meet the origin's PID rules.
            for (var tries = 0; tries < 64 && !IsShinyAsAsked(made, current.IsShiny, shinyKind); tries++)
                made = TryKeep(made, pk => { if (current.IsShiny) pk.SetShiny(shinyKind); else ShinySwitch.TurnOff(pk); });
            if (!IsShinyAsAsked(made, current.IsShiny, shinyKind) || !new LegalityAnalysis(made).Valid) continue;

            // What lives there is often what it evolved from (a Pichu for a Pikachu): it grows up again.
            if (made.Species != current.Species)
            {
                made = TryKeep(made, pk => Evolve(pk, current));
                if (made.Species != current.Species) continue;
            }

            // Put back what the player chose wherever the result stays legal.
            made = TryKeep(made, pk => pk.Ball = current.Ball);
            if (current.CurrentLevel > made.CurrentLevel) made = TryKeep(made, pk => { pk.CurrentLevel = current.CurrentLevel; pk.ResetPartyStats(); });
            if (moves.Length > 0) made = TryKeep(made, pk => { pk.SetMoves(moves); pk.HealPP(); });
            if (current.IsNicknamed) made = TryKeep(made, pk => pk.SetNickname(current.Nickname));
            return made;
        }
        return null;
    }

    private static void Evolve(PKM pk, PKM into)
    {
        // Asked first: Generation 3 tells a nickname by comparing it with the species.
        var named = pk.IsNicknamed;
        (pk.Species, pk.Form) = (into.Species, into.Form);
        if (pk.CurrentLevel < into.CurrentLevel) pk.CurrentLevel = into.CurrentLevel;
        pk.RefreshAbility(pk.AbilityNumber >> 1);
        if (!named) pk.ClearNickname();
        Restat(pk);
    }

    private static bool IsShinyAsAsked(PKM pk, bool shiny, Shiny kind) => !shiny ? !pk.IsShiny : kind switch
    {
        Shiny.AlwaysSquare => pk.ShinyXor == 0,
        Shiny.AlwaysStar => pk.IsShiny && pk.ShinyXor != 0,
        _ => pk.IsShiny,
    };

    /// <summary>
    /// <paramref name="change"/> applied to a copy, returned only if it stays legal; otherwise
    /// the Pokémon as it was. The copy itself is kept, so a random change (a new PID) is the
    /// one that was checked.
    /// </summary>
    private static PKM TryKeep(PKM pk, Action<PKM> change)
    {
        var trial = pk.Clone();
        change(trial);
        trial.RefreshChecksum();
        return new LegalityAnalysis(trial).Valid ? trial : pk;
    }

    /// <summary>Says so when the only legal repair had to change the origin, so it is never a surprise.</summary>
    private static string? OriginNote(PKM before, PKM after)
    {
        if (!before.IsEgg && !before.WasEgg && (after.WasEgg || after.IsEgg))
            return "No legal version keeps its catch origin, so it is now hatched from an egg.";
        if (before.MetLocation != after.MetLocation && !after.WasEgg)
            return "Its met location changed to one where it can legally appear.";
        return null;
    }

    public GenerationOutcome LegalizeSlots(ISaveEngineSession session, IReadOnlyList<(int Box, int Slot)> slots,
        Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        if (session is not SaveEngineSession { SupportsLegalityAnalysis: true } engineSession)
            return new GenerationOutcome(false, NoLegality);
        var save = engineSession.SaveFile;

        var repaired = 0;
        var stuck = 0;
        var reasons = new List<string>();
        for (var i = 0; i < slots.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (box, slot) = slots[i];
            // Party (-1) and boxes have different accessors; the box path would go out
            // of range and abort the whole batch behind the loading overlay.
            var current = box == -1 ? save.GetPartySlotAtIndex(slot) : save.GetBoxSlotAtIndex(box, slot);
            if (current.Species != 0 && !new LegalityAnalysis(current).Valid)
            {
                if (Repair(save, current, out var why) is { } candidate)
                {
                    if (box == -1)
                        save.SetPartySlotAtIndex(candidate, slot, EntityImportSettings.None);
                    else
                        save.SetBoxSlotAtIndex(candidate, box, slot, EntityImportSettings.None);
                    repaired++;
                }
                else
                {
                    stuck++;
                    if (reasons.Count < 3 && !reasons.Contains(why)) reasons.Add(why);
                }
            }
            onProgress?.Invoke(i + 1, slots.Count);
        }

        return repaired switch
        {
            > 0 => new GenerationOutcome(true, $"Legalized {repaired} Pokémon." +
                (stuck > 0 ? $" {stuck} couldn't be and stayed as they were. {string.Join(" ", reasons)}" : string.Empty)),
            0 when stuck > 0 => new GenerationOutcome(false,
                stuck == 1 ? reasons[0] : $"None of these {stuck} Pokémon can be made legal. {string.Join(" ", reasons)}"),
            _ => new GenerationOutcome(false, "Nothing to legalize."),
        };
    }

    public GeneratedEntity? GenerateData(ISaveEngineSession session, GenerationRequest request) => GenerateData(session, request, out _);

    public GeneratedEntity? GenerateData(ISaveEngineSession session, GenerationRequest request, out GenerationOutcome outcome)
    {
        // Boundless Black 2's import takes what is made for it in an official game (see MadeForBoundless).
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
        {
            using var standIn = StandInFor(boundless, request, out var made, out var refusal);
            outcome = new(false, refusal);
            return standIn is null ? null : FitForBoundless(standIn, GenerateData(standIn, made, out outcome), ref outcome);
        }
        if (session is SaveEngineSession engine)
            return GenerateDataFromShowdown(engine, BuildShowdownText(request, engine.SaveFile.Context), request.AllowUnsupportedSpecies, OptionsFor(request), out outcome);
        outcome = new(false, HackRefusal.Unsupported);
        return null;
    }

    public GeneratedEntity? GenerateDataFromShowdown(ISaveEngineSession session, string showdownText,
        bool allowUnsupportedSpecies = false) => GenerateDataFromShowdown(session, showdownText, allowUnsupportedSpecies, out _);

    public GeneratedEntity? GenerateDataFromShowdown(ISaveEngineSession session, string showdownText, bool allowUnsupportedSpecies, out GenerationOutcome outcome)
    {
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
        {
            using var standIn = StandInFor(boundless, showdownText, out var refusal);
            outcome = new(false, refusal);
            return standIn is null ? null : FitForBoundless(standIn, GenerateDataFromShowdown(standIn, showdownText, false, out outcome), ref outcome);
        }
        if (session is SaveEngineSession engine)
            return GenerateDataFromShowdown(engine, showdownText, allowUnsupportedSpecies, OptionsFor(null) with { Ivs = GeneratedIvMode.Perfect }, out outcome);
        outcome = new(false, HackRefusal.Unsupported);
        return null;
    }

    private GeneratedEntity? GenerateDataFromShowdown(SaveEngineSession engineSession, string showdownText,
        bool allowUnsupportedSpecies, GenerationOptions options, out GenerationOutcome outcome)
    {
        outcome = new(true, "");
        var set = ParseSet(showdownText, engineSession.SaveFile);
        if (set.Species == 0)
        {
            outcome = new(false, "That text can't be read: there's no Pokémon in it.");
            return null;
        }

        // A blank "generation" session (the Bank's "create for which era?") stands for every
        // game of that generation: a form its main game lacks is made in the one that has it
        // (Gen 8 opens as Sword/Shield; Hisuian forms only exist in Legends: Arceus).
        SaveEngineSession? routed = null;
        if (engineSession.BlankGeneration is { } generation
            && SaveEngine.BlankGameFor(generation, set.Species, options.Form is { } asked ? (byte)asked : set.Form) is { } game)
            routed = new SaveEngineSession(BlankSaveFile.Get(game, "PKForge", LanguageID.English), null);
        using var routedScope = routed;
        var target = routed ?? engineSession;
        var save = target.SaveFile;
        if (routed is not null)
            set = ParseSet(showdownText, save); // items and moves read in the game it is made for

        if (set.Species > save.MaxSpeciesID)
        {
            if (allowUnsupportedSpecies) return BuildGeneratedEntity(BuildUnsupportedMon(save, set));
            outcome = CannotStore(save);
            return null;
        }
        if (BattleRevolutionTrainers.FormRefusal(save, set.Species, FormAsked(set, options)) is { } lacks)
        {
            outcome = new(false, lacks);
            return null;
        }
        var result = GenerateLegal(target, set, options, out var evsLowered, out var levelRaised, out var nameLeftOut);
        if (result.Status is not LegalizationResult.Regenerated)
        {
            outcome = NotFound(result.Status, set.Species, options, save);
            return null;
        }

        var created = ConvertForSave(save, Refine(result.Created, options, out var ivsKept));
        outcome = new(true, Told(save, created, set) + (levelRaised ? LevelRaisedNote : "") + (evsLowered ? EvsLoweredNote : "") + (nameLeftOut ? NameLeftOutNote : "")
            + (ivsKept ? IvsKeptNote : ""));
        return BuildGeneratedEntity(created);
    }

    private GeneratedEntity BuildGeneratedEntity(PKM created)
    {
        var data = new byte[created.SIZE_PARTY];
        created.WriteDecryptedDataParty(data);
        var info = new BankEntryInfo(
            created.Species, created.Form, created.IsShiny,
            created.IsNicknamed ? created.Nickname : _strings.specieslist[created.Species],
            created.CurrentLevel, created.Format, "Generated", EntityBytes.FormatOf(created), created.HeldItem, EntitySprite.Traits(created));
        return new GeneratedEntity(data, info);
    }

    public GenerationOutcome FillSpecies(ISaveEngineSession session, IReadOnlyList<int> species, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
            return FillSpecies(boundless, species, onProgress, cancellationToken);
        if (session is not SaveEngineSession engineSession)
            return new GenerationOutcome(false, HackRefusal.Unsupported);
        var save = engineSession.SaveFile;

        var placed = 0;
        foreach (var id in species)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = FindEmptySlot(save);
            if (slot is null)
                return placed > 0
                    ? new GenerationOutcome(true, $"Generated {placed}; storage is now full.")
                    : new GenerationOutcome(false, "No empty PC slots.");

            var name = _strings.specieslist[Math.Clamp(id, 1, _strings.specieslist.Length - 1)];
            var outcome = GenerateFromShowdown(session, slot.Value.Box, slot.Value.Slot, name, false, OptionsFor(null));
            if (outcome.Success) placed++;
            onProgress?.Invoke(placed, species.Count);
        }
        return placed > 0
            ? new GenerationOutcome(true, $"Generated {placed} legal Pokémon into empty slots.")
            : new GenerationOutcome(false, "PKForge could not make any of those species in this game.");
    }

    /// <summary>Mass egg factory in the spirit of CDNRae's PKHeX bulk egg generator:
    /// a legal template per species, converted to an authentic egg state for the
    /// target generation, then placed into the first empty PC slots.</summary>
    public GenerationOutcome GenerateEggs(ISaveEngineSession session, IReadOnlyList<int> species, EggOptions options, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        if (session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
            return BoundlessEggs(boundless, species, options, onProgress, cancellationToken);
        if (session is not SaveEngineSession engineSession)
            return new GenerationOutcome(false, HackRefusal.Unsupported);
        var save = engineSession.SaveFile;
        if (save.Generation is < 3)
            return new GenerationOutcome(false, "Eggs are only supported from Gen 3 onward here.");
        if (save is SAV4BR)
            return new GenerationOutcome(false, "Battle Revolution has no eggs.");

        var placed = 0;
        var lines = new HashSet<(ushort, byte)>();
        foreach (var id in species)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // An evolved species hatches as its line's first stage: one egg per line.
            var (baseSpecies, baseForm) = EvolutionTree.GetEvolutionTree(save.Context).GetBaseSpeciesForm((ushort)Math.Clamp(id, 1, ushort.MaxValue), 0);
            if (!lines.Add((baseSpecies, baseForm)))
                continue;
            var slot = FindEmptySlot(save);
            if (slot is null)
                return placed > 0
                    ? new GenerationOutcome(true, $"Generated {Words.Count(placed, "egg")}; storage is now full.")
                    : new GenerationOutcome(false, "No empty PC slots.");

            // A real egg, as the Day Care hands it over (the game's egg encounter, unhatched,
            // with a full hatch counter), never a legalized level-100 Pokémon marked as an egg.
            var criteria = EncounterCriteria.Unrestricted with
            {
                Shiny = options.Shiny ? Shiny.Always : Shiny.Random,
            };
            if (options.MaxIv)
                criteria = criteria with { IV_HP = 31, IV_ATK = 31, IV_DEF = 31, IV_SPA = 31, IV_SPD = 31, IV_SPE = 31 };
            if (EggService.CreateEgg(save, baseSpecies, baseForm, criteria, out var kept) is not { } egg)
                continue;
            if (!kept)
            {
                // The criteria could not be met by a generated egg: set them.
                if (options.MaxIv) egg.SetIVs(0x7FFF_FFFF);
                if (options.Shiny && !egg.IsShiny) egg.SetShiny();
            }
            egg.RefreshChecksum();
            save.SetBoxSlotAtIndex(egg, slot.Value.Box, slot.Value.Slot, EntityImportSettings.None);
            placed++;
            onProgress?.Invoke(placed, species.Count);
        }
        return placed > 0
            ? new GenerationOutcome(true, $"Generated {Words.Count(placed, "egg")} into empty slots.")
            : new GenerationOutcome(false, "PKForge could not make any of those species in this game.");
    }

    // ── Boundless Black 2: made in an official game, then brought in ──

    private enum MadeKind { One, Many }

    /// <summary>
    /// The blank official game a requested Pokémon is made in for Boundless Black 2 (Black 2 first, see
    /// <c>BoundlessBlack2EngineSession.MakingGames</c>), with the save's trainer, and the request in that
    /// game's terms (the hack numbers its forms its own way); null with the reason when none can make it.
    /// </summary>
    private static SaveEngineSession? StandInFor(BoundlessBlack2.BoundlessBlack2EngineSession hack, GenerationRequest request,
        out GenerationRequest made, out string refusal)
    {
        made = request;
        refusal = "";
        var form = hack.PkhexForm(request.Species, request.Form);
        var name = GameInfo.GetStrings("en").specieslist.ElementAtOrDefault(request.Species) ?? $"#{request.Species}";
        if (form < 0 || BoundlessBlack2.BoundlessBlack2EngineSession.MakingGameFor(request.Species, form) is not { } game)
        {
            refusal = form < 0 && request.Form != 0
                ? $"PKForge can't make {name} in that form: no official game has it."
                : $"PKForge can't make {name}: no official game has it.";
            return null;
        }
        made = request with { Form = form };
        return new SaveEngineSession(hack.StandIn(game), null);
    }

    /// <summary>The game a pasted set is made in for Boundless Black 2: the first that has its species and form.</summary>
    private static SaveEngineSession? StandInFor(BoundlessBlack2.BoundlessBlack2EngineSession hack, string text, out string refusal)
    {
        refusal = "That text can't be read: there's no Pokémon in it.";
        foreach (var game in BoundlessBlack2.BoundlessBlack2EngineSession.MakingGames)
        {
            var save = hack.StandIn(game);
            var set = ParseSet(text, save);
            if (set.Species == 0) return null;
            if (set.Species <= save.MaxSpeciesID && save.Personal.IsPresentInGame(set.Species, set.Form))
                return new SaveEngineSession(save, null);
            refusal = "No official game has this Pokémon, so PKForge can't make it.";
        }
        return null;
    }

    /// <summary>
    /// Boundless Black 2 keeps Black 2's record, and Auto-Legality knows the official games' encounters,
    /// not the hack's: <paramref name="make"/> runs in <paramref name="standIn"/>, and what it made then
    /// comes into <paramref name="targets"/> in order, as a trade does, with every change the hack makes
    /// told. Legality is the official game's: the hack's own is never judged.
    /// </summary>
    private static GenerationOutcome MadeForBoundless(BoundlessBlack2.BoundlessBlack2EngineSession hack,
        IReadOnlyList<(int Box, int Slot)> targets, SaveEngineSession standIn, Func<SaveEngineSession, GenerationOutcome> make, MadeKind kind)
    {
        if (targets.Count == 0) return new GenerationOutcome(false, "No empty PC slots.");
        var made = make(standIn);
        if (!made.Success) return made;
        var save = standIn.SaveFile;
        var adjustments = new List<string>();
        var refused = new List<string>();
        var placed = 0;
        for (var box = 0; box < save.BoxCount && placed < targets.Count; box++)
        for (var slot = 0; slot < save.BoxSlotCount && placed < targets.Count; slot++)
        {
            var pk = save.GetBoxSlotAtIndex(box, slot);
            if (pk.Species == 0) continue;
            if (hack.Receive(targets[placed].Box, targets[placed].Slot, pk, adjustments) is { } why) refused.Add(why);
            else placed++;
        }
        var told = adjustments.Count == 0 ? "" : " " + string.Join(" ", adjustments.Distinct());
        if (kind == MadeKind.One)
            return placed == 1
                ? new GenerationOutcome(true, $"Generated: legal in {GameName(save)}." + (made.Message.Contains(IvsKeptNote, StringComparison.Ordinal) ? IvsKeptNote : "") + told)
                : new GenerationOutcome(false, refused.FirstOrDefault() ?? NothingFound);
        var full = placed == targets.Count && placed > 0 ? " Storage is now full." : "";
        var left = refused.Count == 0 ? "" : $" {refused.Count} could not come into Boundless Black 2: {string.Join(" ", refused.Distinct())}";
        return placed > 0
            ? new GenerationOutcome(true, $"Generated {placed} Pokémon into empty slots.{full}{left}")
            : new GenerationOutcome(false, left.Length > 0 ? left.Trim() : "PKForge could not make any of those species in this game.");
    }

    /// <summary>Made bytes the hack's import takes: the moves and the item it lacks left out (see
    /// <c>BoundlessBlack2Entity.FitMade</c>); null when nothing was made or no move is left.</summary>
    private GeneratedEntity? FitForBoundless(SaveEngineSession standIn, GeneratedEntity? made, ref GenerationOutcome outcome)
    {
        if (made is null) return null;
        if (EntityFormat.GetFromBytes(made.Data.ToArray(), standIn.SaveFile.Context) is { } pk
            && BoundlessBlack2.BoundlessBlack2Entity.FitMade(pk, [], out _) is { } fitted)
        {
            // What was said is about the official game it was made in.
            outcome = new(true, "");
            return BuildGeneratedEntity(fitted);
        }
        outcome = new(false, "Boundless Black 2 has none of the moves it is made with.");
        return null;
    }

    /// <summary>
    /// Eggs for Boundless Black 2, one per line: its first stage made as the wizard makes one, then turned
    /// into an egg by the hack's own tables (see <c>BoundlessBlack2EngineSession.MakeEgg</c>), in a Poké
    /// Ball as a Black 2 egg hatches. Every species the hack has can come as an egg this way, the newer
    /// ones too.
    /// </summary>
    private GenerationOutcome BoundlessEggs(BoundlessBlack2.BoundlessBlack2EngineSession hack, IReadOnlyList<int> species,
        EggOptions options, Action<int, int>? onProgress, CancellationToken cancellationToken)
    {
        var free = new Queue<(int Box, int Slot)>(hack.EmptyBoxSlots());
        var lines = new HashSet<(int, int)>();
        var placed = 0;
        for (var i = 0; i < species.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (hack.EggLineOf(species[i]) is not { } line || !lines.Add(line)) continue;
            if (!free.TryPeek(out var slot))
                return placed > 0
                    ? new GenerationOutcome(true, $"Generated {Words.Count(placed, "egg")}; storage is now full.")
                    : new GenerationOutcome(false, "No empty PC slots.");
            var request = new GenerationRequest(line.Species, null, options.Shiny, null, null, null, null, line.Form,
                Ivs: options.MaxIv ? GeneratedIvMode.Perfect : GeneratedIvMode.Random);
            if (Generate(hack, slot.Box, slot.Slot, request).Success)
            {
                if (EggService.MakeEgg(hack, slot.Box, slot.Slot).Success)
                {
                    hack.ApplyEdit(slot.Box, slot.Slot, new EntityEdit(Ball: (int)Ball.Poke));
                    free.Dequeue();
                    placed++;
                }
                else
                {
                    hack.ReleaseSlot(slot.Box, slot.Slot);
                }
            }
            onProgress?.Invoke(i + 1, species.Count);
        }
        return placed > 0
            ? new GenerationOutcome(true, $"Generated {Words.Count(placed, "egg")} into empty slots.")
            : new GenerationOutcome(false, "PKForge could not make any of those species in this game.");
    }

    /// <summary>The species one by one into the save's first empty box slots, each made as the wizard makes one.</summary>
    private GenerationOutcome FillSpecies(BoundlessBlack2.BoundlessBlack2EngineSession hack, IReadOnlyList<int> species,
        Action<int, int>? onProgress, CancellationToken cancellationToken)
    {
        var free = new Queue<(int Box, int Slot)>(hack.EmptyBoxSlots());
        var placed = 0;
        foreach (var id in species)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!free.TryPeek(out var slot))
                return placed > 0
                    ? new GenerationOutcome(true, $"Generated {placed}; storage is now full.")
                    : new GenerationOutcome(false, "No empty PC slots.");
            if (Generate(hack, slot.Box, slot.Slot, new GenerationRequest(id, null, false, null, null, null, null)).Success)
            {
                free.Dequeue();
                placed++;
            }
            onProgress?.Invoke(placed, species.Count);
        }
        return placed > 0
            ? new GenerationOutcome(true, $"Generated {placed} Pokémon into empty slots.")
            : new GenerationOutcome(false, "PKForge could not make any of those species in this game.");
    }

    private static (int Box, int Slot)? FindEmptySlot(SaveFile save)
    {
        for (var box = 0; box < save.BoxCount; box++)
        for (var slot = 0; slot < save.BoxSlotCount; slot++)
            if (save.GetBoxSlotAtIndex(box, slot).Species == 0)
                return (box, slot);
        return null;
    }

    /// <summary>
    /// <see cref="GenerateLegal"/>, then, for a Gen 3/4 set Auto-Legality could not make legal,
    /// one more try with each EV capped at 100. PKHeX checks Gen 3/4 EVs against the experience
    /// gained since the catch (EffortExpLegality): a fresh low-level Pokémon can only hold what
    /// vitamins give, 100 per stat. <paramref name="evsLowered"/> tells the caller to say so.
    /// </summary>
    private APILegality.AsyncLegalizationResult GenerateLegal(SaveEngineSession session, ShowdownSet set, GenerationOptions options,
        out bool evsLowered, out bool levelRaised, out bool nameLeftOut)
    {
        // Neither side of the ocean can write the other's names in a Game Boy game: no Pokémon there can have this one.
        nameLeftOut = !CanWrite(session.SaveFile, set.Nickname);
        if (nameLeftOut)
        {
            var asked = set.Nickname;
            SetNickname(set, "");
            try { return GenerateLegal(session, set, options, out evsLowered, out levelRaised, out _); }
            finally { SetNickname(set, asked); }
        }
        evsLowered = false;
        var result = AtLevelAsked(session, set, options, out levelRaised);
        if (result.Status is LegalizationResult.Regenerated || session.SaveFile.Generation is not (3 or 4)
            || !set.EVs.Any(ev => ev > EffortValues.MaxVitamins34))
            return result;

        var requested = set.EVs.ToArray();
        for (var i = 0; i < set.EVs.Length; i++)
            set.EVs[i] = Math.Min(set.EVs[i], EffortValues.MaxVitamins34);
        var capped = AtLevelAsked(session, set, options, out var cappedRaised);
        if (capped.Status is LegalizationResult.Regenerated)
        {
            (evsLowered, levelRaised) = (true, cappedRaised);
            return capped;
        }
        requested.CopyTo(set.EVs, 0);
        return result;
    }

    /// <summary>
    /// The level asked is the level made (see the constructor). Level 50 is the one exception kept
    /// from before: when no encounter of the game allows it (Zacian is met at 70, Solgaleo at 55),
    /// Auto-Legality's own reading of it, level 100, makes the Pokémon rather than nothing.
    /// </summary>
    private APILegality.AsyncLegalizationResult AtLevelAsked(SaveEngineSession session, ShowdownSet set, GenerationOptions options,
        out bool levelRaised)
    {
        levelRaised = false;
        var result = InBallAsked(session, set, options);
        if (result.Status is not (LegalizationResult.Failed or LegalizationResult.Timeout) || set.Level != 50)
            return result;
        lock (TrainerGenerationLock)
        {
            APILegality.ForceLevel100for50 = true;
            try
            {
                var raised = InBallAsked(session, set, options);
                if (raised.Status is not LegalizationResult.Regenerated) return result;
                levelRaised = true;
                return raised;
            }
            finally
            {
                APILegality.ForceLevel100for50 = false;
            }
        }
    }

    /// <summary>
    /// Auto-Legality stops at the first catch or gift that fits the rest, and puts it in another ball when it
    /// can't have the one asked for: Scarlet's own Sprigatito is always in a Poké Ball, one hatched there can be
    /// in a Love Ball. Then it is looked for among what can come in that ball, and kept unless another choice is lost.
    /// </summary>
    private APILegality.AsyncLegalizationResult InBallAsked(SaveEngineSession session, ShowdownSet set, GenerationOptions options)
    {
        var result = OwnFirst(session, set, options);
        if (result.Status is not LegalizationResult.Regenerated || BallAsked(session.SaveFile, set) is not { } ball || IsIn(result.Created, ball)
            || SourcesOf(session.SaveFile, result.Created.Species, result.Created.Form, ball) is not { } sources)
            return result;
        var inBall = OwnFirst(session, set, options with { Ball = sources });
        return inBall.Status is LegalizationResult.Regenerated && IsIn(inBall.Created, ball)
            && inBall.Created.CurrentLevel == result.Created.CurrentLevel && Unkept(set, inBall.Created) <= Unkept(set, result.Created) ? inBall : result;
    }

    /// <summary>
    /// Auto-Legality goes through one game after the other, its gifts included: a stranger's Hisuian Growlithe
    /// (Legends: Arceus, levels 26 to 28) comes before the player's own from Violet. It also takes HOME's shiny
    /// gifts for any request: an Enamorus asked for at level 50 comes out shiny. The gifts are then left out, and
    /// kept only when nothing else does better. The other games keep the gifts they give, but for a ball's sake.
    /// </summary>
    private APILegality.AsyncLegalizationResult OwnFirst(SaveEngineSession session, ShowdownSet set, GenerationOptions options)
    {
        var save = session.SaveFile;
        var owned = (save is SAV8LA || options.Ball is not null) && (_ownershipSettings?.UseCurrentTrainerForGeneration ?? true);
        (int Unkept, bool Strangers) Faults(PKM pk) => (Unkept(set, pk), owned && !TrainerInfoExtensions.IsFromTrainerNoVersion(save, pk));

        var result = GenerateLegal(session, set, options);
        if (result.Status is not LegalizationResult.Regenerated) return result;
        var faults = Faults(result.Created);
        if (!faults.Strangers && (set.Shiny || !result.Created.IsShiny)) return result;
        var plain = GenerateLegal(session, set, options with { NoGifts = true });
        return plain.Status is LegalizationResult.Regenerated && Faults(plain.Created).CompareTo(faults) < 0 ? plain : result;
    }

    /// <summary>How many of the choices a legal result can miss (shiny, nature, ability, gender) it misses.</summary>
    private static int Unkept(ShowdownSet set, PKM pk) =>
        (pk.IsShiny != set.Shiny ? 1 : 0) + (set.Nature is not Nature.Random && pk.StatAlignment != set.Nature ? 1 : 0)
        + (set.Ability > 0 && pk.Ability != set.Ability ? 1 : 0) + (set.Gender is { } gender && pk.Gender != gender ? 1 : 0);

    /// <summary>The ball a set asks for, null when it asks for none Auto-Legality knows.</summary>
    private static Ball? BallAsked(SaveFile save, ShowdownSet set)
    {
        if (save.Generation < 3) return null;
        var line = set.InvalidLines.Select(line => line.Value).FirstOrDefault(line => line.StartsWith("Ball:", StringComparison.OrdinalIgnoreCase));
        var ball = line is null ? Ball.None : Aesthetics.GetBallFromString(line["Ball:".Length..].Trim());
        return ball is Ball.None or Ball.Strange ? null : ball;
    }

    /// <summary>Hisui's own Poké, Great, Ultra and Heavy Balls answer to the older ones' names.</summary>
    private bool IsIn(PKM pk, Ball ball) => _strings.balllist[pk.Ball] == _strings.balllist[(int)ball];

    /// <summary>The games, and the kinds of encounters, a species can come from in a given ball.</summary>
    internal sealed record BallSources(IReadOnlyList<GameVersion> Games, IReadOnlyList<EncounterTypeGroup> Groups);

    /// <summary>Where PKHeX's encounters allow a species in a ball; null when nowhere does.</summary>
    internal static BallSources? SourcesOf(SaveFile save, ushort species, byte form, Ball ball)
    {
        // As in LeastLevel: Luminescent's Pokémon are made in Brilliant Diamond, Battle Revolution's in Platinum.
        if (save is SAV8BSLuminescent) save = new SAV8BS(save.Data.ToArray());
        else if (save is SAV4BR) save = PlatinumOf(save);
        var blank = EntityBlank.GetBlank(save);
        (blank.Species, blank.Form, blank.CurrentLevel) = (species, form, 100);
        var hisuis = ball switch { Ball.Poke => Ball.LAPoke, Ball.Great => Ball.LAGreat, Ball.Ultra => Ball.LAUltra, Ball.Heavy => Ball.LAHeavy, _ => ball };
        var (games, groups) = (new List<GameVersion>(), new List<EncounterTypeGroup>());
        lock (TrainerGenerationLock)
        {
            var previous = EncounterMovesetGenerator.PriorityList;
            try
            {
                foreach (var game in GameUtil.GetVersionsWithinRange(blank, save.Context).Where(game => game.Generation >= 3 || game is GameVersion.GO).ToList())
                foreach (var group in CatchesFirst)
                {
                    EncounterMovesetGenerator.PriorityList = [group];
                    if (!EncounterMovesetGenerator.GenerateEncounters(blank, save, default, game).Any(met =>
                            BallVerifier.VerifyBall(met, met.Version is GameVersion.PLA && blank is not PK8 ? hisuis : ball, blank).IsValid)) continue;
                    if (!games.Contains(game)) games.Add(game);
                    if (!groups.Contains(group)) groups.Add(group);
                }
            }
            finally { EncounterMovesetGenerator.PriorityList = previous; }
        }
        return games.Count == 0 ? null : new(games, groups);
    }

    private const string LevelRaisedNote = " No encounter in this game allows level 50, so it is level 100.";
    private const string EvsLoweredNote = " EVs lowered to 100 per stat: a Pokémon this new can only have vitamin EVs in Gen 3/4.";
    private const string NameLeftOutNote = " This game can't write its nickname, so it has none.";
    private const string IvsKeptNote = " Its IVs stay as its encounter sets them.";

    /// <summary>
    /// The generator options applied to a legal result: ribbons the player did not want come
    /// off (those its legality requires stay), then the IVs follow the chosen mode. Each step is
    /// kept only if the Pokémon stays legal. <paramref name="ivsKept"/> says the encounter fixes
    /// the IVs, so the mode could not apply.
    /// </summary>
    internal static PKM Refine(PKM created, GenerationOptions options, out bool ivsKept)
    {
        ivsKept = false;
        if (!new LegalityAnalysis(created).Valid)
            return created; // nothing legal to keep: leave Auto-Legality's result as it is
        var pk = created;
        if (!options.AddRibbons)
        {
            var stripped = pk.Clone();
            SaveEngineSession.StripRibbons(stripped);
            if (new LegalityAnalysis(stripped).Valid) pk = stripped;
        }
        // The move a battle look comes from (Relic Song, Dragon Ascent) takes the last place, unless it is known.
        if (options.Look is { Move: > 0 and var needed } && !pk.HasMove((ushort)needed))
        {
            var taught = pk.Clone();
            var place = Math.Max(0, Array.IndexOf(new[] { taught.Move1, taught.Move2, taught.Move3, taught.Move4 }, (ushort)0) is >= 0 and var free ? free : 3);
            taught.SetMove(place, (ushort)needed);
            taught.HealPP();
            if (new LegalityAnalysis(taught).Valid) pk = taught;
        }
        if (options.Ivs != GeneratedIvMode.Perfect)
            pk = GeneratedIvs.Apply(pk, options.Ivs, out ivsKept);
        return pk;
    }

    private APILegality.AsyncLegalizationResult GenerateLegal(SaveEngineSession session, ShowdownSet set, GenerationOptions options)
    {
        lock (TrainerGenerationLock)
        {
            var save = session.SaveFile;
            // Auto-Legality has no encounter/evolution tables for Luminescent's
            // distinct context yet. Its save layout and trainer identity are BDSP,
            // so generate through an isolated retail-BDSP view and place the result
            // back into the real Luminescent session. This keeps the generator usable
            // without teaching AutoMod that mod-specific encounters are official.
            // Nothing is caught in Battle Revolution either: its Pokémon are made in Platinum.
            var generationSave = save switch
            {
                SAV8BSLuminescent => new SAV8BS(save.Data.ToArray()),
                SAV4BR => PlatinumOf(save),
                _ => save,
            };
            // The lines only Auto-Legality reads (Ball, Language, Shiny: Square...) leave the set as a template
            // takes them: every try after the first would lose the ball that was asked for.
            var asides = set.InvalidLines.ToArray();
            void SayAgain()
            {
                set.InvalidLines.Clear();
                set.InvalidLines.AddRange(asides);
            }
            var previousPriority = APILegality.GameVersionPriority;
            var previousOrder = APILegality.PriorityOrder;
            var previousGroups = EncounterMovesetGenerator.PriorityList;
            var previousRibbons = APILegality.SetAllLegalRibbons;
            var previousForced = APILegality.ForceSpecifiedBall;
            // Auto-Legality's own trainer has a name no Japanese Game Boy game can write.
            var useOwner = (_ownershipSettings?.UseCurrentTrainerForGeneration ?? true)
                || save is { Generation: 1 or 2, Language: (int)LanguageID.Japanese };
            // PKHeX's converters read "the trainer loaded last", a process-wide value a Bank
            // transfer leaves on whatever save it last wrote to (a HeartGold trainer makes every
            // Legends: Arceus encounter fail, and the Hisuian form come back Johto). While a
            // Pokémon is made, that trainer is the game it is made for.
            RecentTrainerCache.SetRecentTrainer(generationSave);
            // "Generated Pokémon obey trainer: OFF" asks for Auto-Legality's own trainers.
            using var trainer = useOwner ? new AutoModTrainerScope(generationSave) : default;
            try
            {
                // Auto-Legality tries eggs first, and an egg fits any request (any PID, any
                // shiny), so every generated Pokémon would come out hatched. A created Pokémon is
                // looked for as a catch, a gift or a trade first; eggs only when nothing else fits.
                EncounterMovesetGenerator.PriorityList = !options.NoGifts && options.Ball is null ? CatchesFirst
                    : [.. CatchesFirst.Where(group => !(options.NoGifts && group is EncounterTypeGroup.Mystery) && options.Ball?.Groups.Contains(group) is not false)];
                APILegality.ForceSpecifiedBall = options.Ball is not null;
                // "Add ribbons: OFF": Auto-Legality awards none (Refine then strips any left over).
                APILegality.SetAllLegalRibbons = options.AddRibbons;

                // Auto-Legality's trainers speak English, whatever the save: a French Black's Pokémon would
                // be named in English, and in Japanese when the first gift found was only given out in
                // Japan (the Kanto starters of the Global Link). They are made in the save's language, and
                // in another one only when nothing in it fits (an event of one country).
                if (TrainerLanguage.Of(save) is not { } spoken) return Made(null, out _);
                // A nickname longer than the language holds (five characters in Japanese) would be cut: one that holds it is used.
                if (save.Generation > 2 && set.Nickname.Length > Legal.GetMaxLengthNickname(save.Generation, spoken)
                    && Legal.GetMaxLengthNickname(save.Generation, spoken) < Legal.GetMaxLengthNickname(save.Generation, LanguageID.English))
                    return Made(null, out _);
                var inOwnTongue = Made(spoken, out var owned);
                if (owned) return inOwnTongue;
                var found = inOwnTongue.Status is LegalizationResult.Regenerated;
                var understood = found && inOwnTongue.Created.Language == (int)spoken;
                // The same search again: the set says its language itself, or English is the one it is already in.
                if (asides.Any(line => line.Value.StartsWith("Language:", StringComparison.OrdinalIgnoreCase)) || understood && spoken is LanguageID.English)
                {
                    if (found) return inOwnTongue;
                }
                else
                {
                    var inAnother = Made(null, out owned);
                    if (owned || !understood && inAnother.Status is LegalizationResult.Regenerated) return inAnother;
                    if (inOwnTongue.Status is LegalizationResult.Failed && inAnother.Status is LegalizationResult.Timeout) inOwnTongue = inAnother;
                }
                if (!found && TradedInGame(save, set, spoken) is { } traded)
                    return new(traded, LegalizationResult.Regenerated);
                return inOwnTongue;

                // owner: whether the Pokémon is as good as it gets, the player's own (or Auto-Legality's trainer's
                // when asked for), as opposed to an event's.
                APILegality.AsyncLegalizationResult Made(LanguageID? language, out bool owner)
                {
                    owner = false;
                    if (save is SAV8BSLuminescent)
                    {
                        // Lumi's own forms are unknown to the games its Pokémon are made in: the usual look, dressed after.
                        var template = Template(generationSave, language);
                        if (options.Form is not { } lumi || lumi == 0 || PersonalTable.BDSP.IsPresentInGame(template.Species, (byte)lumi))
                            return AsIs(Asked(generationSave.GetLegalFromSet(template)), out owner);
                        template.Form = 0;
                        var made = generationSave.GetLegalFromSet(template);
                        if (made.Status is LegalizationResult.Regenerated) made.Created.Form = (byte)lumi;
                        return AsIs(made, out owner);
                    }

                    if (!useOwner)
                        return AsIs(Asked(save.GetLegalFromSet(Template(save, language))), out owner);

                    APILegality.GameVersionPriority = GameVersionPriorityType.PriorityOrder;

                    var eligible = GameUtil.GameVersions
                        .Where(z => (generationSave.Generation < 3 || z.Generation >= 3) && options.Ball?.Games.Contains(z) is not false)
                        .ToList();
                    // Pokémon GO is of no generation: asked last, for what no other game gives as the player's own.
                    GameVersion[] last = generationSave.Generation >= 7 && options.Ball?.Games.Contains(GameVersion.GO) is not false ? [GameVersion.GO] : [];

                    // Try the open game first: common species get a native encounter and an
                    // exact trainer/version match. Some species are transfer-only, so keep a
                    // legal fallback that still carries the full modern trainer identity.
                    var editions = EditionsOf(generationSave);
                    APILegality.PriorityOrder = [.. editions.Where(z => options.Ball?.Games.Contains(z) is not false), .. eligible.Where(z => !editions.Contains(z)), .. last];
                    var native = Asked(generationSave.GetLegalFromSet(Template(generationSave, language)));
                    owner = TryOwn(session, native, out var ownedNative);
                    // What both versions of a pair have can be made as the other one's: a Scarlet's Pokémon as
                    // Violet's is not its player's, and one from Sapphire would be sent for instead.
                    if (owner && !editions.Contains(ownedNative.Created.Version))
                        foreach (var edition in editions)
                        {
                            var local = ownedNative.Created.Clone();
                            local.Version = edition;
                            local.RefreshChecksum();
                            if (!new LegalityAnalysis(local).Valid) continue;
                            ownedNative = ownedNative with { Created = local };
                            break;
                        }
                    // Meltan's only gift was Chinese: one sent over from another game can speak the save's language.
                    bool Speaks(PKM pk) => language is null || pk.Language == (int)language;
                    var here = owner && (generationSave.IsFromTrainer(ownedNative.Created) || IsCaughtHere(save, ownedNative.Created));
                    if (here && Speaks(ownedNative.Created))
                        return ownedNative;

                    // A Gen 1/2 origin cannot carry a modern SID, and oldest-first search
                    // steers transfer species toward ordinary catchable encounters instead
                    // of fixed-OT distributions.
                    APILegality.PriorityOrder = [.. eligible.OrderBy(z => z), .. last];
                    var transfer = Asked(generationSave.GetLegalFromSet(Template(generationSave, language)));
                    if (TryOwn(session, transfer, out var ownedTransfer)
                        && (!owner || Speaks(ownedTransfer.Created) || !here && !Speaks(ownedNative.Created)))
                    {
                        owner = true;
                        return ownedTransfer;
                    }

                    // Event-only species (Marshadow, Zeraora, Diancie...) have no
                    // player-OT origin in any version: their only legal form is the
                    // distribution itself. Keep the authentic event OT rather than
                    // failing a request the legalizer actually satisfied.
                    if (owner)
                        return ownedNative;
                    if (native.Status is LegalizationResult.Regenerated)
                        return native;
                    if (transfer.Status is LegalizationResult.Regenerated)
                        return transfer;
                    // Given up on for lack of time is not the same as impossible.
                    return native with { Status = native.Status is LegalizationResult.Timeout || transfer.Status is LegalizationResult.Timeout ? LegalizationResult.Timeout : LegalizationResult.Failed };
                }

                static APILegality.AsyncLegalizationResult AsIs(APILegality.AsyncLegalizationResult result, out bool found)
                {
                    found = result.Status is LegalizationResult.Regenerated;
                    return result;
                }

                // What Auto-Legality is given: the set, in the form asked by number, with what that form
                // cannot be without (an Arceus's plate, a Battle Bond Greninja's ability).
                RegenTemplate Template(SaveFile game, LanguageID? language)
                {
                    SayAgain();
                    var template = new RegenTemplate(set, game.Generation);
                    // Without such lines every template shares one RegenSet: it gets its own before anything is written there.
                    if (ReferenceEquals(template.Regen, RegenSet.Default))
                        template.Regen = new RegenSet([], game.Generation, template.Shiny ? Shiny.Always : Shiny.Never);
                    // A pasted set may say its own ("Language: Japanese").
                    template.Regen.Extra.Language ??= language;
                    if (options.Form is { } form && (form > 0 || HasUsual())) template.Form = (byte)form;
                    // Asked for by its name alone: Auto-Legality makes nothing in a form the game lacks.
                    else if (template.Form == 0) template.Form = PokemonForms.UsualIn(game, template.Species);
                    // Meowstic, Indeedee, Basculegion, Oinkologne: the form is the gender.
                    if (PokemonForms.GenderFor(template.Species, template.Form) is { } gender) template.Gender = gender;
                    if (PokemonForms.AbilityFor(template.Species, template.Form) is > 0 and var ability) template.Ability = ability;
                    if (options.Look is { } look)
                    {
                        if (look.Item > 0) template.HeldItem = look.Item;
                        if (look.Ability > 0) template.Ability = look.Ability;
                        if (look.Gigantamax) template.CanGigantamax = true;
                    }
                    if (template.HeldItem == 0) template.HeldItem = PokemonForms.ItemFor(template.Species, template.Form, game.Context);
                    return template;
                }

                // A caught Minior is always one of its Cores: there the usual form is no form to ask for.
                bool HasUsual() => PokemonForms.Offered(session, set.Species) is not { Count: > 0 } offered || offered.Any(choice => choice.Form == 0);

                // Auto-Legality falls back to the species' other forms when the asked one has no
                // encounter it can satisfy (a Hisuian form searched oldest-first comes back Johto):
                // a result in another form than the one asked is not what was asked. The usual form
                // counts only where the game has it: elsewhere, asking for none is asking for any.
                APILegality.AsyncLegalizationResult Asked(APILegality.AsyncLegalizationResult result)
                {
                    if (result.Status is not LegalizationResult.Regenerated) return result;
                    // A Game Boy save can't write the name of a Pokémon from the other side of the ocean.
                    if (result.Created is GBPKM { Japanese: var japanese } && japanese != (save.Language is (int)LanguageID.Japanese))
                        return result with { Status = LegalizationResult.Failed };
                    var form = options.Form ?? set.Form;
                    if (result.Created.Form == form || options.Form is null && FormInfo.IsBattleOnlyForm(set.Species, set.Form, save.Generation)) return result;
                    if (form == 0 && (options.Form is null || !HasUsual())) return result;
                    return result with { Status = LegalizationResult.Failed };
                }
            }
            finally
            {
                SayAgain();
                APILegality.GameVersionPriority = previousPriority;
                APILegality.PriorityOrder = previousOrder;
                EncounterMovesetGenerator.PriorityList = previousGroups;
                APILegality.SetAllLegalRibbons = previousRibbons;
                APILegality.ForceSpecifiedBall = previousForced;
            }
        }
    }

    /// <summary>
    /// The games a save can be of. Diamond and Pearl share one format that says neither (nor do Colosseum and
    /// XD), and no Pokémon is caught in "both": the one its own Pokémon come from, or either.
    /// </summary>
    private static GameVersion[] EditionsOf(SaveFile save) =>
        GameUtil.GameVersions.Contains(save.Version) ? [save.Version]
        : SaveParser.EditionFromOwnPokemon(save) is { } own ? [own]
        : [.. GameUtil.GameVersions.Where(game => save.Version.Contains(game)).Order()];

    /// <summary>The player's own from this very game, when the save can't say which of two it is.</summary>
    private static bool IsCaughtHere(SaveFile save, PKM pk) =>
        save is SAV4BR ? TrainerInfoExtensions.IsFromTrainerNoVersion(save, pk) : !GameUtil.GameVersions.Contains(save.Version) && EditionsOf(save).Contains(pk.Version) && TrainerInfoExtensions.IsFromTrainerNoVersion(save, pk);

    /// <summary>Whether a Game Boy save has the letters of a nickname; later games write every alphabet, or the closest to it.</summary>
    private static bool CanWrite(SaveFile save, string nickname)
    {
        if (save.Generation > 2 || nickname.Length == 0) return true;
        try
        {
            var most = save.Language is (int)LanguageID.Japanese ? 5 : 10;
            NameCharset.FitForSave(save, save.Language is (int)LanguageID.Japanese ? nickname : nickname[..Math.Min(most, nickname.Length)], NameField.Nickname, most);
            return true;
        }
        catch (NameNotStorableException) { return false; }
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = "set_Nickname")]
    private static extern void SetNickname(ShowdownSet set, string nickname);

    private static bool TryOwn(SaveEngineSession session, APILegality.AsyncLegalizationResult result,
        out APILegality.AsyncLegalizationResult owned)
    {
        // The stamp mutates in place; work on a clone so a rejected stamp (fixed-OT
        // event mon, or a rewrite that turns out illegal) leaves the pristine
        // legal result usable for the event-OT fallback above.
        owned = result with { Created = result.Created.Clone() };
        return owned.Status is LegalizationResult.Regenerated && session.MakeOwned(owned.Created, null, out _);
    }

    private static string GameName(SaveFile save) => GameName(save.Version);

    private static string GameName(GameVersion version)
    {
        if (version is GameVersion.GO) return "Pokémon GO";
        var index = (int)version;
        var names = GameInfo.GetStrings("en").gamelist;
        return index > 0 && index < names.Length && names[index].Length > 0 ? names[index] : version.ToString();
    }

    /// <summary>A blank Platinum of the trainer whose Battle Revolution save this is.</summary>
    private static SaveFile PlatinumOf(SaveFile save)
    {
        var platinum = BlankSaveFile.Get(GameVersion.Pt, save.OT, (LanguageID)save.Language);
        (platinum.TID16, platinum.SID16, platinum.Gender) = (save.TID16, save.SID16, save.Gender);
        return platinum;
    }

    private static PKM ConvertForSave(SaveFile save, PKM created)
    {
        if (save is not SAV8BSLuminescent || created is PB8LUMI)
            return BattleRevolutionTrainers.Native(save, created);

        var data = new byte[created.SIZE_PARTY];
        created.WriteDecryptedDataParty(data);
        return new PB8LUMI(data);
    }


    public GenerationOutcome FillLivingDex(ISaveEngineSession session, byte[] compressedBundle, Action<int, int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        // Boundless Black 2 takes Black 2's living dex the way it takes a trade.
        if (session is not (SaveEngineSession or BoundlessBlack2.BoundlessBlack2EngineSession))
            return new GenerationOutcome(false, HackRefusal.Unsupported);
        if (compressedBundle is not { Length: > 0 })
            return new GenerationOutcome(false, "PKForge has no living dex for this game. Nothing was written.");

        var capacity = session is SaveEngineSession engineSession
            ? engineSession.SaveFile.BoxCount * engineSession.SaveFile.BoxSlotCount
            : session.Snapshot.Slots.Count(slot => slot.Box >= 0);
        int placed;
        try
        {
            placed = session.PlaceLivingDex(compressedBundle);
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException or EndOfStreamException)
        {
            return new GenerationOutcome(false, ErrorText.Plain(error));
        }
        // The hack has the newer species too: they follow Black 2's.
        if (placed > 0 && session is BoundlessBlack2.BoundlessBlack2EngineSession boundless)
            placed += NewerForBoundless(boundless, placed, onProgress, cancellationToken);
        onProgress?.Invoke(placed, capacity);
        return placed == 0
            ? new GenerationOutcome(false, "None of these Pokémon fit this game. Nothing was written.")
            : new GenerationOutcome(true, $"Living dex: {placed} Pokémon placed.");
    }

    /// <summary>
    /// Boundless Black 2's species past Black 2's (national 650 on), in national order in the box slots
    /// after Black 2's living dex, each made as the wizard makes one, over what those slots held; how many
    /// were placed.
    /// </summary>
    private int NewerForBoundless(BoundlessBlack2.BoundlessBlack2EngineSession hack, int from, Action<int, int>? onProgress, CancellationToken cancellationToken)
    {
        var slots = hack.Snapshot.Slots.Where(s => s.Box >= 0).Select(s => (s.Box, s.Slot)).Order().Skip(from).ToList();
        var data = BoundlessBlack2.BoundlessBlack2Data.Instance;
        var newer = data.SpeciesIds.Select(data.NationalIdOf).Where(national => national > (int)PKHeX.Core.Species.Genesect).Distinct().Order().ToList();
        var placed = 0;
        for (var i = 0; i < newer.Count && placed < slots.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (box, slot) = slots[placed];
            hack.ReleaseSlot(box, slot);
            if (Generate(hack, box, slot, new GenerationRequest(newer[i], null, false, null, null, null, null)).Success) placed++;
            onProgress?.Invoke(from + placed, from + newer.Count);
        }
        return placed;
    }

    /// <summary>Builds standard Showdown-format text from the wizard's structured request.</summary>
    private string BuildShowdownText(GenerationRequest request, EntityContext context)
    {
        var text = new StringBuilder();
        var speciesName = _strings.specieslist[request.Species];
        // Showdown names spell the Nidoran pair with a suffix; the gender sign alone
        // misparses as the wrong sibling.
        if (request.Species is (int)PKHeX.Core.Species.NidoranM) speciesName = "Nidoran-M";
        else if (request.Species is (int)PKHeX.Core.Species.NidoranF) speciesName = "Nidoran-F";
        if (request.Form > 0)
        {
            // "Rotom" + "-" + "Wash" => "Rotom-Wash"; the showdown parser matches form
            // names ignoring case and dash/space differences, so the display name works.
            var forms = FormConverter.GetFormList((ushort)request.Species, _strings.Types, _strings.forms, context);
            if (request.Form < forms.Length && forms[request.Form].Length > 0)
                speciesName = $"{speciesName}-{ShowdownParsing.GetShowdownFormName((ushort)request.Species, forms[request.Form])}";
        }
        text.AppendLine(speciesName);
        if (request.Level is { } level)
            text.AppendLine($"Level: {Math.Clamp(level, 1, 100)}");
        if (request.Shiny)
            text.AppendLine("Shiny: Yes");
        if (request.Nature is { } nature && nature < _strings.natures.Length)
            text.AppendLine($"{_strings.natures[nature]} Nature");
        if (request.Ability is { } ability && ability < _strings.abilitylist.Length)
            text.AppendLine($"Ability: {_strings.abilitylist[ability]}");
        if (request.Ball is { } ball && ball < _strings.balllist.Length)
            text.AppendLine($"Ball: {_strings.balllist[ball]}");
        foreach (var move in request.Moves ?? [])
        {
            if (move > 0 && move < _strings.movelist.Length)
                text.AppendLine($"- {_strings.movelist[move]}");
        }
        return text.ToString();
    }
}
