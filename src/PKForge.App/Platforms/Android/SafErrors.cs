namespace PKForge.App;

/// <summary>
/// Android's file errors are not .NET's: a file that is gone, a folder no longer allowed and a card pulled out all
/// come as Java exceptions, whose text means nothing to a player. Told as .NET's, <see cref="Domain.ErrorText"/> says them in words.
/// </summary>
internal static class SafErrors
{
    /// <summary>The same failure as a .NET one, or null when it is not one of a file.</summary>
    public static Exception? Translate(Exception error)
    {
        var said = error.Message ?? "";
        return error switch
        {
            Java.IO.FileNotFoundException when said.Contains("EACCES", StringComparison.Ordinal) || said.Contains("EPERM", StringComparison.Ordinal)
                => new UnauthorizedAccessException(said, error),
            // The storage refused to open a file that is there.
            Java.IO.FileNotFoundException when said.Contains("open failed", StringComparison.Ordinal) && !said.Contains("ENOENT", StringComparison.Ordinal)
                => new IOException(said, error),
            Java.IO.FileNotFoundException => new FileNotFoundException(said, error),
            // How a provider says that a document or a folder is gone.
            Java.Lang.IllegalArgumentException when said.Contains("FileNotFoundException", StringComparison.Ordinal) || said.Contains("Missing file", StringComparison.Ordinal)
                => new FileNotFoundException(said, error),
            Java.Lang.SecurityException => new UnauthorizedAccessException(said, error),
            Java.IO.IOException or Java.Lang.IllegalArgumentException or Java.Lang.IllegalStateException => new IOException(said, error),
            _ => null,
        };
    }
}
