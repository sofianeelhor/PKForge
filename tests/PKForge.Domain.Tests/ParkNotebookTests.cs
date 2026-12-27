using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

/// <summary>The park notebook: its pages are scenes the park really plays, and a photo of one is judged and kept.</summary>
public sealed class ParkNotebookTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pkforge-notebook-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
    private ParkNotebookStore Store() => new(_folder);
    private static readonly DateTime Noon = new(2026, 12, 26, 12, 0, 0);
    private static ParkPage Photo(string scene, ParkStars stars, int minute = 0) => new(scene, Noon) { Stars = stars, TakenAt = Noon.AddMinutes(minute) };

    [Fact]
    public void Every_page_is_a_scene_the_park_plays_and_every_scene_has_its_page()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src", "PKForge.Domain"))) root = Path.GetDirectoryName(root)!;
        var code = string.Concat(Directory.GetFiles(Path.Combine(root, "src", "PKForge.Domain"), "ParkLife*.cs").Select(File.ReadAllText));
        foreach (var scene in ParkNotebook.Scenes) Assert.Contains($"\"{scene.Id}\"", code);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(code, "[Ss]cene: \"([a-z-]+)\""))
            Assert.NotNull(ParkNotebook.Find(m.Groups[1].Value));
    }

    [Fact]
    public void Pages_are_told_apart_and_fit()
    {
        Assert.Equal(ParkNotebook.Scenes.Count, ParkNotebook.Scenes.Select(s => s.Id).Distinct().Count());
        Assert.Equal(ParkNotebook.Scenes.Count, ParkNotebook.Scenes.Select(s => s.Name).Distinct().Count());
        foreach (var scene in ParkNotebook.Scenes)
        {
            Assert.InRange(scene.Hint.Length, 5, 90);
            Assert.InRange(scene.How.Length, 5, 100);
            Assert.NotEmpty(scene.Figures);
            Assert.InRange(scene.At.X, 0, ParkMap.Park.Width);
            Assert.InRange(scene.At.Y, 0, ParkMap.Park.Height);
            foreach (var f in scene.Figures) Assert.True(MathF.Abs(f.X - scene.At.X) < 80 && MathF.Abs(f.Y - scene.At.Y) < 60, scene.Id);
        }
    }

    [Fact]
    public void Ranks_go_up_with_the_stars_and_the_last_can_be_reached()
    {
        Assert.Equal(ParkRank.Copper, ParkNotebook.RankOf(0));
        Assert.Equal(ParkRank.Copper, ParkNotebook.RankOf(9));
        Assert.Equal(ParkRank.Bronze, ParkNotebook.RankOf(10));
        Assert.Equal(ParkRank.Crystal, ParkNotebook.RankOf(ParkNotebook.Scenes.Count * 4));
        Assert.Equal(Enum.GetValues<ParkRank>().Length, ParkNotebook.StarsFor.Count);
    }

    [Fact]
    public void A_photo_is_judged_on_four_things()
    {
        var frame = new ParkBox(0, 0, 320, 180);
        Assert.Equal(ParkStars.None, ParkNotebook.Judge([new(400, 80, 430, 110)], frame, true));
        Assert.Equal(ParkStars.All, ParkNotebook.Judge([new(110, 70, 150, 110), new(170, 70, 210, 110)], frame, true));
        Assert.Equal(ParkStars.All & ~ParkStars.Moment, ParkNotebook.Judge([new(110, 70, 150, 110), new(170, 70, 210, 110)], frame, false));
        // One of the two left out.
        Assert.False(ParkNotebook.Judge([new(130, 70, 190, 110), new(330, 70, 370, 110)], frame, true).HasFlag(ParkStars.Everyone));
        // Far away, and in a corner.
        var small = ParkNotebook.Judge([new(10, 10, 34, 34)], frame, false);
        Assert.Equal(ParkStars.Everyone, small);
    }

    [Fact]
    public void A_page_keeps_its_best_stars_and_its_last_photo()
    {
        var store = Store();
        Assert.True(store.See("dojo", Noon, "Training", []));
        Assert.False(store.See("dojo", Noon.AddDays(1), "Training", []));
        Assert.False(store.See("nothing-like-it", Noon, "", []));
        store.Keep(Photo("dojo", ParkStars.All), [1]);
        store.Keep(Photo("dojo", ParkStars.Everyone, 5), [2, 2]);
        var page = Store().Page("dojo")!;
        Assert.Equal(ParkStars.All, page.Stars);
        Assert.Equal(Noon, page.SeenAt);
        Assert.Equal(2, File.ReadAllBytes(Store().PhotoPath(page)!).Length);
        Assert.Single(Directory.GetFiles(_folder, "*.jpg"));
        Assert.Equal((1, 4), (Store().Filled, Store().Stars));
    }

    [Fact]
    public void A_notebook_that_cannot_be_written_keeps_its_old_photo()
    {
        var store = Store();
        store.Keep(Photo("dojo", ParkStars.Everyone), [1]);
        var old = store.PhotoPath(store.Page("dojo")!)!;
        // Something in the way of the file it writes first.
        Directory.CreateDirectory(Path.Combine(_folder, "notebook.json.tmp"));
        Assert.ThrowsAny<IOException>(() => store.Keep(Photo("dojo", ParkStars.All, 5), [2, 2]));
        Assert.Equal(1, store.Stars);
        Assert.Equal(old, store.PhotoPath(store.Page("dojo")!));
        Assert.Equal([1], File.ReadAllBytes(old));
        Assert.Single(Directory.GetFiles(_folder, "*.jpg"));
    }

    [Fact]
    public void A_new_rank_is_told_once_puts_its_statue_up_and_an_older_one_can_come_back()
    {
        var store = Store();
        Assert.Null(store.Keep(Photo("dojo", ParkStars.All), [1]));
        Assert.Null(store.Keep(Photo("party", ParkStars.All), [1]));
        Assert.Equal(ParkRank.Bronze, store.Keep(Photo("jab", ParkStars.Everyone | ParkStars.Close), [1]));
        Assert.Null(store.Keep(Photo("dittos", ParkStars.Close), [1]));
        Assert.Equal(ParkRank.Bronze, store.Statue);
        store.SetStatue(ParkRank.Gold);
        Assert.Equal(ParkRank.Bronze, store.Statue);
        store.SetStatue(ParkRank.Copper);
        Assert.Equal((ParkRank.Copper, ParkRank.Bronze), (Store().Statue, Store().Rank));
        foreach (var scene in ParkNotebook.Scenes.Take(10)) store.Keep(Photo(scene.Id, ParkStars.All), [1]);
        Assert.Equal(ParkRank.Silver, Store().Statue);
    }

    [Fact]
    public void A_notebook_starts_once_with_what_the_news_remembers()
    {
        Assert.Equal("great-dam", ParkNotebook.FromNews("Special event: The Great Dam")!.Id);
        Assert.Equal("growing-up", ParkNotebook.FromNews("The wild Pidgey evolved into Pidgeotto! Everyone came to look.")!.Id);
        Assert.Null(ParkNotebook.FromNews("Someone took a nap."));
        var store = Store();
        Assert.False(store.Started);
        store.Start([new("dojo", Noon), new("dojo", Noon.AddDays(-1))]);
        Assert.True(Store().Started);
        Assert.Equal(Noon.AddDays(-1), Store().Page("dojo")!.SeenAt);
        Store().Start([new("party", Noon)]);
        Assert.Null(Store().Page("party"));
    }

    [Fact]
    public void A_broken_file_is_set_aside()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "notebook.json"), "{ broken");
        var store = Store();
        Assert.Equal(0, store.Stars);
        store.Hint("dojo");
        Assert.True(Store().Hinted("dojo"));
        Assert.True(File.Exists(Path.Combine(_folder, "notebook.json.bad")));
    }

    [Fact]
    public void Scenes_carry_their_page_and_all_have_their_moment()
    {
        var moments = new Dictionary<string, bool>();
        void Watch(ParkDayPhase phase, ParkWeather weather, int seed, int hours, params (int Species, int Type, bool Shiny, int Form)[] who)
        {
            var life = new ParkLife(ParkMap.Park, who.Select((w, i) => new ParkLifeResident($"r{i}", $"N{i}", w.Species, [w.Type], (ParkPersonality)(i % 4), Shiny: w.Shiny, Form: w.Form)).ToArray(), seed)
                { Today = new DateOnly(2026, 10, 15), Phase = phase, Weather = weather };
            for (long t = 0; t <= hours * 3_600_000L; t += 250)
            {
                life.Advance(t);
                foreach (var h in life.Highlights)
                    if (h.Scene is { } id) { Assert.NotNull(ParkNotebook.Find(id)); moments[id] = moments.GetValueOrDefault(id) || life.InTheMoment(h); }
            }
        }
        static (int, int, bool, int) W(int species, int type = ParkType.Normal, bool shiny = false, int form = 0) => (species, type, shiny, form);
        Watch(ParkDayPhase.Day, ParkWeather.Sunny, 3, 5, W(81, ParkType.Electric), W(81, ParkType.Electric), W(81, ParkType.Electric), W(50, ParkType.Ground), W(50, ParkType.Ground), W(50, ParkType.Ground),
            W(133), W(136, ParkType.Fire), W(134, ParkType.Water), W(106, ParkType.Fighting), W(107, ParkType.Fighting), W(68, ParkType.Fighting), W(448, ParkType.Fighting), W(149, ParkType.Dragon));
        Watch(ParkDayPhase.Day, ParkWeather.Sunny, 5, 5, W(131, ParkType.Water), W(54, ParkType.Water), W(54, ParkType.Water), W(132), W(132), W(25, ParkType.Electric), W(26, ParkType.Electric), W(25, ParkType.Electric, true),
            W(399), W(39), W(92, ParkType.Ghost), W(352), W(570, ParkType.Dark), W(150, ParkType.Psychic), W(143));
        Watch(ParkDayPhase.Night, ParkWeather.Sunny, 7, 4, W(133), W(700), W(4, ParkType.Fire), W(94, ParkType.Ghost), W(25, ParkType.Electric), W(163, ParkType.Flying), W(491, ParkType.Dark), W(313, ParkType.Bug), W(314, ParkType.Bug));
        Watch(ParkDayPhase.Day, ParkWeather.Rain, 9, 3, W(186, ParkType.Water), W(60, ParkType.Water), W(60, ParkType.Water), W(185, ParkType.Rock), W(300), W(321, ParkType.Water), W(129, ParkType.Water));
        Watch(ParkDayPhase.Morning, ParkWeather.Sunny, 11, 2, W(25, ParkType.Electric), W(4, ParkType.Fire), W(133), W(1, ParkType.Grass), W(7, ParkType.Water));
        var never = moments.Where(m => !m.Value).Select(m => m.Key).ToArray();
        Assert.True(never.Length == 0, "No good moment in: " + string.Join(", ", never));
        Assert.True(moments.Count >= 24, $"{moments.Count}: " + string.Join(", ", moments.Keys.Order()));
    }
}
