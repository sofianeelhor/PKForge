using Xunit;

namespace PKForge.Domain.Tests;

public sealed class FrontFocusTests
{
    [Fact]
    public void Every_front_sprite_has_its_face_marked()
    {
        var missing = ShowdownCatalog.Entries.Values.Concat(ShowdownCatalog.HackEntries.Values)
            .Where(e => e.Front && !FrontFocus.Faces.ContainsKey(e.Stem)).Select(e => e.Stem).Distinct().ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void A_look_finds_its_own_face()
    {
        var absol = FrontFocus.Of(new SpriteLook(359, 0, false), 60, 90);
        Assert.Equal((15.5f, 19.5f), (absol.X, absol.Y));
        Assert.Equal(absol, FrontFocus.Of(new SpriteLook(359, 0, true), 60, 90));
    }

    [Fact]
    public void A_shiny_that_is_another_drawing_has_its_own()
    {
        Assert.Contains(FrontFocus.Faces.Keys, key => key.EndsWith('*'));
        var stem = FrontFocus.Faces.Keys.First(key => key.EndsWith('*'))[..^1];
        Assert.NotEqual(FrontFocus.Faces[stem], FrontFocus.Faces[stem + "*"]);
    }

    [Fact]
    public void Without_a_large_sprite_the_face_is_where_faces_usually_are()
    {
        var face = FrontFocus.Of(new SpriteLook(0, 0, false), 100, 100);
        Assert.Equal(39, face.X, 0.01f);
        Assert.Equal(37, face.Y, 0.01f);
    }
}
