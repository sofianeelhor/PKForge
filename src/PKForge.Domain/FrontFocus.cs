using System.Globalization;
using System.Text;

namespace PKForge.Domain;

/// <summary>Where a Pokémon's face is on its large picture, in pixels of the picture cut to what is drawn.</summary>
/// <param name="LooksRight">Nearly all of them look left.</param>
/// <param name="Turns">False when mirroring it would be wrong: letters, or a side that matters.</param>
public readonly record struct FrontFace(float X, float Y, bool LooksRight = false, bool Turns = true);

/// <summary>
/// The faces of Showdown's front sprites, for pages that show a Pokémon larger than its place: what
/// is cut off is then never its face. The table was marked sprite by sprite.
/// </summary>
public static class FrontFocus
{
    private static readonly Lazy<IReadOnlyDictionary<string, FrontFace>> Table = new(Load);

    /// <summary>By sprite name; a star after it when the shiny one is another drawing.</summary>
    public static IReadOnlyDictionary<string, FrontFace> Faces => Table.Value;

    /// <summary>The face of a look, or where a face usually is on a picture of this size.</summary>
    public static FrontFace Of(SpriteLook look, int width, int height)
    {
        if (ShowdownCatalog.FrontPath(look) is { } path)
        {
            var stem = Path.GetFileNameWithoutExtension(path);
            if (path.Contains("front-shiny/", StringComparison.Ordinal) && Table.Value.TryGetValue(stem + "*", out var shiny)) return shiny;
            if (Table.Value.TryGetValue(stem, out var face)) return face;
        }
        return new FrontFace(width * 0.39f, height * 0.37f);
    }

    private static IReadOnlyDictionary<string, FrontFace> Load()
    {
        using var stream = typeof(FrontFocus).Assembly.GetManifestResourceStream("PKForge.Domain.frontfocus.tsv")
            ?? throw new InvalidOperationException("frontfocus.tsv is not embedded");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var faces = new Dictionary<string, FrontFace>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var p = line.Split('\t');
            if (p.Length < 3 || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var x) || !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var y)) continue;
            var flag = p.Length > 3 ? p[3] : "";
            faces[p[0]] = new FrontFace(x + 0.5f, y + 0.5f, flag == "r", flag != "n");
        }
        return faces;
    }
}
