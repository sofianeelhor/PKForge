using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>The park's news book (<see cref="ParkNews"/>) in a small file of its own: the last
/// week's news and the pieces the player kept. Not in the settings, which are read at every launch.</summary>
public sealed class PokeparkNewsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string _path = Path.Combine(FileSystem.AppDataDirectory, "pokepark-news.json");
    private ParkNewsItem[]? _book;

    public IReadOnlyList<ParkNewsItem> Book
    {
        get { lock (_gate) return _book ??= Read(); }
    }

    public void Add(IEnumerable<ParkNewsItem> news)
    {
        lock (_gate) Write(ParkNews.Add(Book, news, DateTimeOffset.Now));
    }

    public void Keep(ParkNewsItem item, bool kept)
    {
        lock (_gate) Write(ParkNews.Keep(Book, item, kept, DateTimeOffset.Now));
    }

    private ParkNewsItem[] Read()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            return JsonSerializer.Deserialize<ParkNewsItem[]>(File.ReadAllText(_path), Json) ?? [];
        }
        catch (Exception error)
        {
            AppLog.Warn("pokepark", $"Park news unreadable, starting over: {error.Message}");
            return [];
        }
    }

    private void Write(ParkNewsItem[] book)
    {
        _book = book;
        try
        {
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(book, Json));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception error)
        {
            AppLog.Warn("pokepark", $"Park news not saved: {error.Message}");
        }
    }
}
