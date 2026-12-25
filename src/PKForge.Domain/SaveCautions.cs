namespace PKForge.Domain;

/// <summary>What to do before PKForge writes to a save. Nothing tells whether an emulator holds a file: the
/// layouts that need it always say so, and so does a file somebody else changed a moment ago. Never a refusal.</summary>
public static class SaveCautions
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);

    /// <param name="ownWrite">When PKForge itself last wrote this file: that is no game running.</param>
    public static string? Of(DetectedSave save, string emulatorName, DateTimeOffset now, DateTimeOffset? ownWrite = null)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.RequiresExtraCare) return $"Close {emulatorName} first";
        if (save.LastModified is not { } modified || now - modified >= Fresh) return null;
        // File systems round their times: a write is recognised within a few seconds.
        return ownWrite is { } own && modified <= own + TimeSpan.FromSeconds(5) ? null : "Close the game first";
    }
}
