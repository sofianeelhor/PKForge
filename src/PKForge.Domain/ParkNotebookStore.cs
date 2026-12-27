using System.Text.Json;

namespace PKForge.Domain;

/// <summary>Someone on a page, as it was that day.</summary>
public sealed record ParkPageFace(int Species, int Form, bool Shiny, string Name);

/// <summary>One page of the notebook: a scene seen, and its photo once there is one.</summary>
public sealed record ParkPage(string Scene, DateTime SeenAt)
{
    public ParkStars Stars { get; init; }
    public DateTime? TakenAt { get; init; }
    /// <summary>The photo's file, in the notebook's own folder.</summary>
    public string? Photo { get; init; }
    /// <summary>What was happening, as the park told it.</summary>
    public string Text { get; init; } = "";
    public IReadOnlyList<ParkPageFace> Faces { get; init; } = [];
    /// <summary>Where the scene is in the photo, 0 to 1 each way.</summary>
    public float FocusX { get; init; } = 0.5f;
    public float FocusY { get; init; } = 0.5f;
}

/// <summary>The player's notebook on disk: one small file, and one photo a page beside it. The album's photos are others:
/// deleting those empties no page.</summary>
public sealed class ParkNotebookStore(string folder, Action<string>? warn = null)
{
    private sealed record Book(Dictionary<string, ParkPage> Pages, HashSet<string> Hinted, ParkRank Reached = ParkRank.Copper, ParkRank? Statue = null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private Book? _book;

    private string File => Path.Combine(folder, "notebook.json");

    private Book Open()
    {
        if (_book is not null) return _book;
        try
        {
            if (System.IO.File.Exists(File) && JsonSerializer.Deserialize<Book>(System.IO.File.ReadAllText(File), Json) is { Pages: not null } known)
                return _book = known with { Hinted = known.Hinted ?? [] };
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            warn?.Invoke($"The park notebook could not be read: {error.Message}");
            // Set aside, never written over: its photos are still there.
            try { System.IO.File.Copy(File, File + ".bad", overwrite: true); } catch (Exception other) when (other is IOException or UnauthorizedAccessException) { }
        }
        return _book = new([], []);
    }

    /// <returns>Whether it is on the disk.</returns>
    private bool Write(Book book)
    {
        _book = book;
        try
        {
            Directory.CreateDirectory(folder);
            System.IO.File.WriteAllText(File + ".tmp", JsonSerializer.Serialize(book, Json));
            System.IO.File.Move(File + ".tmp", File, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { warn?.Invoke($"The park notebook could not be saved: {error.Message}"); return false; }
    }

    /// <summary>Whether there is a notebook yet: a new one starts with what the week's news remembers.</summary>
    public bool Started { get { lock (_gate) return _book is not null || System.IO.File.Exists(File); } }

    public ParkPage? Page(string scene) { lock (_gate) return Open().Pages.GetValueOrDefault(scene); }

    /// <summary>The pages of scenes that still exist, with a photo.</summary>
    public int Filled { get { lock (_gate) return Open().Pages.Values.Count(p => p.Photo is not null && ParkNotebook.Find(p.Scene) is not null); } }
    public int Stars { get { lock (_gate) return Total(Open()); } }

    private static int Total(Book book) => book.Pages.Values.Where(p => ParkNotebook.Find(p.Scene) is not null).Sum(p => ParkNotebook.Count(p.Stars));

    /// <summary>The best rank the park ever had: it is never taken back.</summary>
    public ParkRank Rank { get { lock (_gate) return Open().Reached; } }
    /// <summary>The statue on the plaza: the one picked, else the rank's.</summary>
    public ParkRank Statue { get { lock (_gate) { var book = Open(); return book.Statue is { } own && own <= book.Reached ? own : book.Reached; } } }

    public void SetStatue(ParkRank rank)
    {
        lock (_gate)
        {
            var book = Open();
            if (rank > book.Reached) return;
            // The rank's own follows the next ranks.
            Write(book with { Statue = rank == book.Reached ? null : rank });
        }
    }

    public bool Hinted(string scene) { lock (_gate) return Open().Hinted.Contains(scene); }
    public void Hint(string scene)
    {
        lock (_gate)
        {
            var book = Open();
            if (book.Hinted.Contains(scene)) return;
            Write(book with { Hinted = [.. book.Hinted, scene] });
        }
    }

    /// <summary>The scene happened in front of the player; true the first time.</summary>
    public bool See(string scene, DateTime at, string text, IReadOnlyList<ParkPageFace> faces)
    {
        lock (_gate)
        {
            var book = Open();
            if (ParkNotebook.Find(scene) is null || book.Pages.ContainsKey(scene)) return false;
            Write(book with { Pages = new(book.Pages) { [scene] = new ParkPage(scene, at) { Text = text, Faces = faces } } });
            return true;
        }
    }

    /// <summary>Starts the book with these pages seen, once.</summary>
    public void Start(IEnumerable<ParkPage> seen)
    {
        lock (_gate)
        {
            if (Started) return;
            Write(new(seen.GroupBy(p => p.Scene).ToDictionary(g => g.Key, g => g.MinBy(p => p.SeenAt)!), []));
        }
    }

    /// <summary>Puts a photo on its page. A page never loses a star: a second photo with fewer changes the picture alone.</summary>
    /// <returns>The rank it brings the park to, when it is a new one.</returns>
    /// <exception cref="IOException">The photo could not be written; the page is as before.</exception>
    public ParkRank? Keep(ParkPage page, byte[] jpeg)
    {
        lock (_gate)
        {
            var book = Open();
            var before = book.Pages.GetValueOrDefault(page.Scene);
            var name = $"{page.Scene}-{page.TakenAt ?? page.SeenAt:yyyyMMddHHmmssfff}.jpg";
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name);
            try { System.IO.File.WriteAllBytes(path, jpeg); }
            catch
            {
                // A full storage leaves a cut picture.
                try { System.IO.File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                throw;
            }
            var stars = before is not null && ParkNotebook.Count(before.Stars) > ParkNotebook.Count(page.Stars) ? before.Stars : page.Stars;
            var after = book with { Pages = new(book.Pages) { [page.Scene] = page with { Photo = name, Stars = stars, SeenAt = before?.SeenAt ?? page.SeenAt } } };
            var rank = ParkNotebook.RankOf(Total(after));
            var better = rank > book.Reached;
            // A new rank puts its own statue up.
            if (!Write(better ? after with { Reached = rank, Statue = null } : after))
            {
                // The page on the disk still names the old photo: it stays.
                _book = book;
                try { System.IO.File.Delete(path); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                throw new IOException("The notebook could not be written.");
            }
            if (before?.Photo is { } old && old != name)
                try { System.IO.File.Delete(Path.Combine(folder, Path.GetFileName(old))); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return better ? rank : null;
        }
    }

    public string? PhotoPath(ParkPage page) => page.Photo is { } name ? Path.Combine(folder, Path.GetFileName(name)) : null;
}
