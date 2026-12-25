using PKHeX.Core;

namespace PKForge.Engine;

public sealed partial class LegalizerService
{
    /// <summary>
    /// A Pokémon a Game Boy game only gives in a trade (Red's Mr. Mime and Jynx), under the name the
    /// trade gives it. Auto-Legality renames it, which no trade does, and was left with the Japanese
    /// one, whose name an international save can't write: it arrived without any. Null when no trade
    /// has it as asked.
    /// </summary>
    private static PKM? TradedInGame(SaveFile save, ShowdownSet set, LanguageID spoken)
    {
        if (save.Generation > 2) return null;
        var wanted = save.BlankPKM;
        (wanted.Species, wanted.CurrentLevel) = (set.Species, set.Level);
        var moves = set.Moves.Where(move => move != 0).ToArray();
        var versions = GameUtil.GetVersionsWithinRange(wanted, save.Context).ToArray();
        EncounterMovesetGenerator.OptimizeCriteria(wanted, save);
        Span<ushort> known = stackalloc ushort[4];
        // The file calls every international game English: the trade gives the name it has in the game's own language.
        var trainer = new SimpleTrainerInfo(save) { Language = (int)spoken };
        foreach (var met in EncounterMovesetGenerator.GenerateEncounters(wanted, save, moves, versions))
        {
            if (met is not (EncounterTrade1 or EncounterTrade2) || met.LevelMin > set.Level) continue;
            var criteria = EncounterCriteria.Unrestricted with { Shiny = set.Shiny ? Shiny.Always : Shiny.Never };
            if (EntityConverter.ConvertToType(((IEncounterConvertible)met).ConvertToPKM(trainer, criteria), save.PKMType, out _) is not GBPKM made
                || made.Japanese != wanted.Japanese) continue;
            made.Species = set.Species;
            made.CurrentLevel = set.Level;
            if (!set.Shiny && met is EncounterTrade1) (made.IV_ATK, made.IV_DEF, made.IV_SPE, made.IV_SPC) = (15, 15, 15, 15);
            made.SetEVs(set.EVs);
            // The moves it could know by now are drawn at random, and some don't go together: its own level's last.
            for (var attempt = 0; attempt < (moves.Length > 0 ? 1 : 5); attempt++)
            {
                known.Clear();
                if (moves.Length > 0) moves.CopyTo(known);
                else new LegalityAnalysis(made).GetSuggestedCurrentMoves(known, attempt < 4 ? MoveSourceType.All : MoveSourceType.LevelUp);
                made.SetMoves(known);
                made.HealPP();
                made.ResetPartyStats();
                if (new LegalityAnalysis(made).Valid) return made;
            }
        }
        return null;
    }
}
