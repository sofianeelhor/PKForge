using System.Text.RegularExpressions;

namespace PKForge.Infrastructure;

/// <summary>
/// How Peanuts Native (dev.nxnative.android.peanuts) keeps Switch saves on shared storage. Since 0.2.1 the
/// player picks one saves folder for every game (Settings, Library, Add folder, Saves), with a folder named
/// after its title id for each; a game can also have a folder of its own, under any name. The save's files
/// sit directly in the game's folder. Another user's save is the folder <c>&lt;save&gt;_user_&lt;32 hex digits&gt;</c>
/// beside it. The working copies and the recovery journal are its siblings too:
/// <list type="bullet">
/// <item><c>&lt;save&gt;.work</c>, the copy the running game writes in, brought back in line with the
/// save (by content) at every start;</item>
/// <item><c>&lt;save&gt;.new</c>, a commit on its way into the save, with <c>&lt;save&gt;.pend1</c> then
/// <c>&lt;save&gt;.pend2</c> while it is being put there;</item>
/// <item><c>&lt;save&gt;.restore</c> and <c>&lt;save&gt;.restore-set</c>, the same for a backup being restored.</item>
/// </list>
/// A journal left by a stop is finished at the game's next start, over whatever the save holds by
/// then: an edit made before that would be undone, so the folder holding the save must be readable.
/// </summary>
public static partial class PeanutsSaveLayout
{
    /// <summary>Levels of folders looked into below the linked one: a save folder, or a folder of them.</summary>
    private const int MaxDepth = 3;

    /// <summary>Peanuts' own checked backups: it refuses one whose files no longer match, so they are never offered.</summary>
    private const string BackupsFolder = "save-backups";

    private static readonly string[] WorkingCopies = [".work", ".new", ".re", ".restore", ".old"];
    private static readonly string[] Journals = [".pend1", ".pend2", ".restore-set"];

    /// <summary>A game dump kept beside the saves: its exefs also holds a file named "main".</summary>
    private static readonly string[] GameFolders = ["exefs", "romfs"];

    /// <summary>
    /// The save files below a linked folder. Files directly in it are left out: the journal of a save
    /// folder is beside it, where a grant of that folder alone does not reach.
    /// </summary>
    public static IEnumerable<TNode> FindSaves<TNode>(TNode root, Func<TNode, IEnumerable<TreeEntry<TNode>>> list,
        Action<string>? trace = null, CancellationToken cancellationToken = default)
        => Walk(root, MaxDepth, isRoot: true, list, trace, cancellationToken);

    private static IEnumerable<TNode> Walk<TNode>(TNode folder, int depth, bool isRoot,
        Func<TNode, IEnumerable<TreeEntry<TNode>>> list, Action<string>? trace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var children = list(folder).ToList();
        var folders = children.Where(x => x.IsDirectory).Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var child in children)
        {
            if (!child.IsDirectory)
            {
                if (!EmulatorSaveHeuristics.IsEdenSaveFileName(child.Name)) continue;
                if (isRoot) trace?.Invoke($"SKIP {child.Name}: the linked folder is the save folder itself, its journal is out of reach");
                else yield return child.Node;
                continue;
            }
            // Hidden: a copy Peanuts is still making (".Sword.copying"), or the old versions a sync app keeps (".stversions").
            if (depth == 0 || child.Name.StartsWith('.') || IsWorkingCopy(child.Name, folders)
                || child.Name.Equals(BackupsFolder, StringComparison.OrdinalIgnoreCase)
                || GameFolders.Contains(child.Name, StringComparer.OrdinalIgnoreCase))
            {
                trace?.Invoke($"SKIP folder {child.Name}");
                continue;
            }
            foreach (var save in Walk(child.Node, depth - 1, isRoot: false, list, trace, cancellationToken))
                yield return save;
        }
    }

    /// <summary>True for the working copy of a save folder that stands beside it.</summary>
    private static bool IsWorkingCopy(string name, HashSet<string> folders) =>
        WorkingCopies.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            && folders.Contains(name[..^suffix.Length]));

    /// <summary>
    /// The file whose lock Peanuts holds while the game runs, for a save folder's name or path. It stays
    /// after the game, so only the lock says something. Every user's save is under the first one's lock.
    /// </summary>
    public static string LockFile(string saveFolder) => FirstUser(saveFolder) + ".lock";

    /// <summary>The first user's save folder, for any user's.</summary>
    public static string FirstUser(string saveFolder) => OtherUser().Replace(saveFolder, "");

    /// <summary>
    /// True when Peanuts has yet to finish putting a commit or a restore into <paramref name="saveFolder"/>,
    /// from the names beside it. The first user's counts for every user: a restore puts them all back under it.
    /// </summary>
    public static bool HasPendingJournal(string saveFolder, IEnumerable<string> siblingNames) =>
        siblingNames.Any(name => Journals.Any(suffix =>
            name.Equals(saveFolder + suffix, StringComparison.OrdinalIgnoreCase)
            || name.Equals(FirstUser(saveFolder) + suffix, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// "Switch saves/0100ABF008968000_user_1a2b…" as "User 1A2B, Switch saves": neither the title id
    /// nor the 32 digits fit on a line, the game is named beside it, and the end of a long line is cut.
    /// </summary>
    public static string? ShortFolder(string? folder)
    {
        if (folder is null) return null;
        var user = UserFolder().Match(folder);
        var place = TitleId().Replace(user.Success ? folder[..user.Index] : folder, "");
        return user.Success ? $"User {user.Groups[1].Value.ToUpperInvariant()}, {place}" : place;
    }

    [GeneratedRegex("_user_[0-9a-f]{32}$")]
    private static partial Regex OtherUser();

    [GeneratedRegex(@"(?<=[^/])/[0-9A-Fa-f]{16}$")]
    private static partial Regex TitleId();

    [GeneratedRegex("_user_([0-9a-f]{4})[0-9a-f]{28}$")]
    private static partial Regex UserFolder();
}
