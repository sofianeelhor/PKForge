using Android.Content;
using Android.OS;
using PKForge.Domain;

namespace PKForge.App;

/// <summary>Reads and writes save documents exclusively through Android's Storage Access Framework.</summary>
public sealed class AndroidSafFileAccess : ISaveFileAccess
{
    private static ContentResolver Resolver => Platform.AppContext.ContentResolver
        ?? throw new InvalidOperationException("Android ContentResolver is unavailable.");

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(string documentId, CancellationToken cancellationToken = default)
    {
        var uri = Parse(documentId);
        try
        {
            await using var input = Resolver.OpenInputStream(uri)
                ?? throw new IOException($"The document provider could not open {uri} for reading.");
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
        catch (Exception error) when (SafErrors.Translate(error) is { } said) { throw said; }
    }

    public ValueTask WriteAtomicallyAsync(string documentId, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default)
    {
        var uri = Parse(documentId);
        // Everything that can fail beforehand does so here: opening the file already empties it.
        var content = bytes.ToArray();
        cancellationToken.ThrowIfCancellationRequested();

        // SAF providers do not expose a portable rename-and-swap primitive. The descriptor must support
        // reliable truncate/write/flush; providers that reject this mode fail closed.
        ParcelFileDescriptor descriptor;
        try
        {
            descriptor = Resolver.OpenFileDescriptor(uri, "rwt")
                ?? throw new IOException($"The document provider does not support safe truncate/write access for {uri}.");
        }
        catch (Exception error) when (SafErrors.Translate(error) is { } said) { throw said; }

        using (descriptor)
        {
            try
            {
                var output = new ParcelFileDescriptor.AutoCloseOutputStream(descriptor);
                output.Write(content);
                output.Flush();
                // Not every provider can be asked to put the bytes on the storage; those written are read back anyway.
                try { descriptor.FileDescriptor?.Sync(); }
                catch (Java.IO.IOException) { }
                output.Close();
            }
            catch (Exception error)
            {
                try { descriptor.Close(); }
                catch (Java.IO.IOException) { }
                throw new SaveWriteInterruptedException("The save could not be written.", error);
            }
        }
        return ValueTask.CompletedTask;
    }

    public static void PersistPermission(Android.Net.Uri uri, Intent intent)
    {
        var grants = intent.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        if (grants == 0)
            throw new InvalidOperationException("Android didn't let PKForge open it. Choose it again.");
        Resolver.TakePersistableUriPermission(uri, grants);
    }

    private static Android.Net.Uri Parse(string documentId) => Android.Net.Uri.Parse(documentId)
        ?? throw new ArgumentException("The document identifier is not a valid content URI.", nameof(documentId));
}
