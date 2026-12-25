namespace PKForge.Domain;

/// <summary>A cartridge's language in words, from the two letters a save's reading gives.</summary>
public static class SaveLanguages
{
    /// <summary>"French" for "FR"; null when the save doesn't say which.</summary>
    public static string? NameOf(string? tag) => tag switch
    {
        "JA" => "Japanese",
        "EN" => "English",
        "FR" => "French",
        "IT" => "Italian",
        "DE" => "German",
        "ES" => "Spanish",
        "KO" => "Korean",
        "ZH" => "Chinese",
        _ => null,
    };
}
