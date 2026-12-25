using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>What stands in the way of a Pokémon that can't go to a game.</summary>
public enum TransferBarKind { NoRoom, SpeciesTooNew, SpeciesAbsent, OnlyItsOwn, Lacks, Unreadable }

/// <param name="Sentence">The whole sentence, with the Pokémon and the game.</param>
/// <param name="Reason">Why, without naming either again; empty when the kind says it all.</param>
/// <param name="LastSpecies">The last number the game's data knows, for <see cref="TransferBarKind.SpeciesTooNew"/>.</param>
public sealed record TransferBar(TransferBarKind Kind, string Sentence, string Reason = "", int LastSpecies = 0);

/// <summary>
/// Explains why an entity cannot enter a save's format, for the refusals
/// <see cref="PKForge.Domain.ISaveEngineSession.ImportSlot"/> reports as a bare false.
/// Transfers go either direction (<see cref="CrossFormatConverter"/> downgrades newer
/// formats with warnings), so the only refusals left are physical: the file is not a
/// Pokémon, or the species does not exist in the target game's data at all.
/// </summary>
public static class TransferCompatibility
{
    /// <summary>
    /// Plain-language reason <paramref name="entityBytes"/> cannot go to a save whose
    /// snapshot reports <paramref name="targetFormat"/> / <paramref name="targetGeneration"/>,
    /// or null when no specific reason is known (the caller keeps its generic message).
    /// Bytes are parsed with the target's context, exactly like the import itself.
    /// </summary>
    public static string? ExplainRefusal(byte[] entityBytes, string nickname, string targetFormat, int targetGeneration, string targetLabel, string? format = null) =>
        Judge(entityBytes, nickname, targetFormat, targetGeneration, targetLabel, format)?.Sentence;

    /// <summary><see cref="ExplainRefusal"/> with what kind of refusal it is, for a screen that words it itself.</summary>
    public static TransferBar? Judge(byte[] entityBytes, string nickname, string targetFormat, int targetGeneration, string targetLabel, string? format = null)
    {
        ArgumentNullException.ThrowIfNull(entityBytes);
        var context = Enum.TryParse<EntityContext>(targetFormat, out var parsed) ? parsed : EntityContext.None;
        var hack = HackEntity.Recognize(format, entityBytes);
        if (hack is not null && HackEntity.Describe(entityBytes, hack, nickname) is null)
            return Unreadable();
        if (HackEntity.TakesOnlyItsOwn(targetFormat) is { } game)
        {
            if (hack == HackEntity.FormatOfSnapshot(targetFormat)) return Lacks(HackEntity.HomeRefusal(entityBytes, hack!));
            return Bar(TransferBarKind.OnlyItsOwn, $"PKForge can only bring {game}'s own Pokémon into that game.");
        }
        // A hack that fits other games' Pokémon to its own record judges them as its import does.
        if (HackEntity.TakesArrivals(targetFormat))
        {
            var why = hack == HackEntity.FormatOfSnapshot(targetFormat)
                ? HackEntity.HomeRefusal(entityBytes, hack!)
                : HackEntity.Arrival(entityBytes, format, targetFormat);
            return Lacks(why);
        }
        // Between two CFRU games the record crosses as it is, so only the target's own tables can refuse it.
        if (hack is not null && RadicalRed.CfruEntity.FormatOfSnapshot(targetFormat) is { } other && HackEntity.Crosses(hack, other))
        {
            if (RadicalRed.CfruEntity.Arrive(entityBytes, hack, other, out var lacks) is not null) return null;
            return lacks is null ? Unreadable() : Lacks(lacks);
        }
        var target = TargetFor(context, targetGeneration);
        PKM? entity;
        if (hack is not null && target is not null)
        {
            entity = HackEntity.For(entityBytes, hack, target, out var lost)?.Entity;
            if (lost is not null) return Lacks(lost);
        }
        else
        {
            entity = EntityBytes.Parse(entityBytes, format, context);
        }
        if (entity is null || entity.Species == 0)
            return Unreadable();
        // A CFRU game takes a Pokémon only when every id has a twin in its own tables.
        if (RadicalRed.CfruEntity.ImportRefusal(entity, targetFormat) is { } hackRefusal)
            return Lacks(hackRefusal);
        // It has said what it takes: its Generation 3 save has nothing to add.
        if (RadicalRed.CfruEntity.FormatOfSnapshot(targetFormat) is not null) return null;

        if (target is null)
            return null;
        if (CrossFormatConverter.ExplainImpossible(entity, target) is not { } reason) return null;
        return entity.Species > target.MaxSpeciesID
            ? Bar(TransferBarKind.SpeciesTooNew, reason) with { LastSpecies = target.MaxSpeciesID }
            : Bar(TransferBarKind.SpeciesAbsent, reason);

        TransferBar Bar(TransferBarKind kind, string why) => new(kind, $"{nickname} can't go to {targetLabel}. {why}", why);
        TransferBar? Lacks(string? why) => why is null ? null : Bar(TransferBarKind.Lacks, why);
        TransferBar Unreadable() => new(TransferBarKind.Unreadable, $"{nickname} is not a readable Pokémon file.");
    }

    /// <summary>A blank save standing in for the target's species data, or null when the context is unknown.</summary>
    private static SaveFile? TargetFor(EntityContext context, int generation)
    {
        try
        {
            if (context.IsValid)
                return BlankSaveFile.Get(context);
            if (generation is >= 1 and <= 9)
                return BlankSaveFile.Get((EntityContext)generation);
        }
        catch (Exception)
        {
            // No blank for this context: the caller keeps its generic message.
        }
        return null;
    }
}
