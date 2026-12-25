using System.Text.Json;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// The sprite a player picked for one Bank Pokémon in its Sprites tab: which game's art, shiny or
/// not, female art or not. Kept by the entry's id in a small file of its own; a Pokémon without a
/// pick shows its own game's art in the card and its usual icon in the box. UI thread only.
/// </summary>
public static class BankSpriteChoices
{
    public sealed record Choice(string Game, bool Shiny, bool Female);

    private static Dictionary<Guid, Choice>? _choices;

    private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "bank-sprites.json");

    private static Dictionary<Guid, Choice> All
    {
        get
        {
            if (_choices is { } known) return known;
            try
            {
                return _choices = File.Exists(FilePath)
                    ? JsonSerializer.Deserialize<Dictionary<Guid, Choice>>(File.ReadAllText(FilePath)) ?? []
                    : [];
            }
            catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
            {
                if (error is JsonException) AtomicFile.KeepDamaged(FilePath);
                return _choices = [];
            }
        }
    }

    /// <summary>Reads the picks again: a data import added some to the file.</summary>
    public static void Reload() => _choices = null;

    public static Choice? Of(Guid entry) => All.GetValueOrDefault(entry);

    /// <summary>The game and look the pick stands for, or null without a pick.</summary>
    public static (VersionSprites.Game Game, SpriteLook Look)? Applied(Guid entry, SpriteLook look) =>
        Of(entry) is { } choice && VersionSprites.ByKey(choice.Game) is { } game
            ? (game, look with { Shiny = choice.Shiny, Traits = look.Traits with { Female = choice.Female } })
            : null;

    public static void Set(Guid entry, Choice? choice)
    {
        if (choice is null) All.Remove(entry);
        else All[entry] = choice;
        try
        {
            AtomicFile.WriteText(FilePath, JsonSerializer.Serialize(All));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("bank", $"Sprite pick not saved: {error.Message}");
        }
    }
}
