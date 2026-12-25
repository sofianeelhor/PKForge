namespace PKForge.App.Services;

/// <summary>
/// A picture kept in memory, as the image loader wants it. MAUI closes the stream it was given while the loader may still
/// have to read it (a page coming back, a request started again): closing this one only takes it back to its start.
/// </summary>
public sealed class IconStream(byte[] bytes) : MemoryStream(bytes, writable: false)
{
    protected override void Dispose(bool disposing) => Position = 0;

    public static ImageSource Source(Func<byte[]> bytes) => ImageSource.FromStream(() => new IconStream(bytes()));
}
