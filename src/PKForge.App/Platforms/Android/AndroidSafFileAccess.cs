using Android.Content;
using Android.OS;
using Android.Provider;
using PKForge.Domain;
using PKForge.Infrastructure;

namespace PKForge.App;

/// <summary>Reads and writes save documents exclusively through Android's Storage Access Framework.</summary>
public sealed class AndroidSafFileAccess(IWatchedRootStore roots) : ISaveFileAccess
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

    /// <summary>
    /// Only a save found through a Peanuts Native link is checked: the lock its running game holds and
    /// its recovery journal, both beside the save folder.
    /// </summary>
    public ValueTask<string?> WhyWriteIsUnsafeAsync(string documentId, CancellationToken cancellationToken = default)
        => new(Task.Run(() =>
        {
            var uri = Parse(documentId);
            if (uri.PathSegments?.FirstOrDefault() != "tree" || !IsPeanutsTree(uri)) return null;
            // "primary:Peanuts/Sword/main": the save folder is Sword, its journal is beside it in Peanuts.
            var saveFolder = ParentOf(DocumentsContract.GetDocumentId(uri));
            if (saveFolder is null || NamesIn(uri, ParentOf(saveFolder)) is not { } siblings)
                return "Peanuts Native's save folder could not be checked. Link it again in PKForge.";
            if (siblings.Any(name => name.Equals(PeanutsSaveLayout.LockFile(ThreeDsSaveLayout.LastSegment(saveFolder)), StringComparison.OrdinalIgnoreCase))
                && IsLocked(DocumentsContract.BuildDocumentUriUsingTree(uri, PeanutsSaveLayout.LockFile(saveFolder))))
                return "The game is running in Peanuts Native. Stop it there, then open this save again.";
            if (PeanutsSaveLayout.HasPendingJournal(ThreeDsSaveLayout.LastSegment(saveFolder), siblings))
                return "Peanuts Native has not finished its last save. Start the game there, stop it, then open this save again.";
            return null;
        }, cancellationToken));

    /// <summary>
    /// True when another app holds the file's lock. Not every storage passes locks on: false then says
    /// nothing, and the question asked when the save is opened is what is left.
    /// </summary>
    private static bool IsLocked(Android.Net.Uri? uri)
    {
        if (uri is null) return false;
        try
        {
            using var descriptor = Resolver.OpenFileDescriptor(uri, "rw");
            if (descriptor is null) return false;
            using var stream = new Java.IO.FileOutputStream(descriptor.FileDescriptor);
            using var held = stream.Channel?.TryLock();
            held?.Release();
            return held is null;
        }
        catch (Exception error) when (error is Java.Lang.Exception or IOException)
        {
            return false;
        }
    }

    private bool IsPeanutsTree(Android.Net.Uri uri)
    {
        var tree = DocumentsContract.GetTreeDocumentId(uri);
        return roots.GetRoots().Any(root => root.Kind == EmulatorKind.PeanutsNative
            && Android.Net.Uri.Parse(root.TreeId) is { } linked
            && linked.Authority == uri.Authority
            && DocumentsContract.GetTreeDocumentId(linked) == tree);
    }

    /// <summary>The folder of a path-like document id ("primary:a/b" → "primary:a" → "primary:"), or null at the top.</summary>
    private static string? ParentOf(string? documentId)
    {
        if (documentId is null) return null;
        var slash = documentId.LastIndexOf('/');
        if (slash > 0) return documentId[..slash];
        var colon = documentId.IndexOf(':');
        return colon > 0 && colon < documentId.Length - 1 ? documentId[..(colon + 1)] : null;
    }

    /// <summary>The names in a folder of the grant, or null when it cannot be listed.</summary>
    private static List<string>? NamesIn(Android.Net.Uri tree, string? folder)
    {
        if (folder is null || DocumentsContract.BuildChildDocumentsUriUsingTree(tree, folder) is not { } children) return null;
        try
        {
            var cursor = Resolver.Query(children, [DocumentsContract.Document.ColumnDisplayName], null, null, null);
            if (cursor is null) return null;
            try
            {
                var names = new List<string>();
                while (cursor.MoveToNext())
                    if (cursor.GetString(0) is { } name) names.Add(name);
                return names;
            }
            finally
            {
                ContentCursors.Release(cursor);
            }
        }
        catch (Exception error) when (error is Java.Lang.Exception or IOException)
        {
            return null;
        }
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
