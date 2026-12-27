namespace PKForge.Domain;

/// <summary>The four things a photo of a scene is judged on, one star each.</summary>
[Flags]
public enum ParkStars { None = 0, Everyone = 1, Close = 2, Middle = 4, Moment = 8, All = 15 }

/// <summary>Someone in the picture of a scene nobody has seen yet: a shape, where its feet are on the map.</summary>
public readonly record struct ParkFigure(int Species, float X, float Y, float Up);

/// <summary>One scene the park can play, as the notebook files it.</summary>
/// <param name="Id">Written in the player's notebook: never changed once released.</param>
/// <param name="Icon">Who stands for it on the contact sheet.</param>
/// <param name="Hint">The riddle under a page never seen.</param>
/// <param name="How">What it takes, said plainly: the second hint.</param>
/// <param name="Needs">Who it takes, each one of several species; empty when anyone will do.</param>
/// <param name="Figures">Who is on its negative, and where.</param>
public sealed record ParkScene(string Id, string Name, int Icon, string Hint, string How, IReadOnlyList<IReadOnlyList<int>> Needs, ParkPoint At,
    IReadOnlyList<ParkFigure> Figures);

/// <summary>One roll of film: the scenes of a kind.</summary>
public sealed record ParkFilm(string Name, IReadOnlyList<ParkScene> Scenes);

/// <summary>A rank of the park: the metal of its statue, and the stars it takes.</summary>
public enum ParkRank { Copper, Bronze, Silver, Gold, Platinum, Crystal }

/// <summary>
/// The park notebook: every scene the park can play, filed on rolls of film. A scene nobody has seen is a negative with
/// a hint; a photo of it develops its page, and the stars of the photos raise the park's rank.
/// </summary>
public static class ParkNotebook
{
    /// <summary>The stars each rank takes.</summary>
    public static readonly IReadOnlyList<int> StarsFor = [0, 10, 40, 90, 150, 200];

    public static ParkRank RankOf(int stars)
    {
        var rank = StarsFor.Count - 1;
        while (stars < StarsFor[rank]) rank--;
        return (ParkRank)rank;
    }

    public static int Count(ParkStars stars) => System.Numerics.BitOperations.PopCount((uint)(stars & ParkStars.All));

    // Needs: "a|b c" is a or b, and c. Figures: "species@x,y^lift".
    private static ParkScene Scene(string id, string name, int icon, string needs, float x, float y, string figures, string hint, string how) => new(id, name, icon, hint, how,
        [.. needs.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => (IReadOnlyList<int>)[.. n.Split('|').Select(int.Parse)])], new ParkPoint(x, y),
        [.. figures.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(f =>
        {
            var p = f.Split('@', ',', '^');
            return new ParkFigure(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), p.Length > 3 ? int.Parse(p[3]) : 0);
        })]);

    public static readonly IReadOnlyList<ParkFilm> Films =
    [
        new("Legends",
        [
            Scene("land-sea", "Land Against Sea", 383, "383 382", 622, 890, "383@590,896 382@654,934",
                "Two giants never agreed on where the shore should be.", "Groudon and Kyogre meet at the shore, any time but at night. Rayquaza would stop them."),
            Scene("rayquaza", "Rayquaza Descends", 384, "383 382 384", 622, 876, "383@582,896 382@662,934 384@624,890^14",
                "Fight long enough and the sky loses patience.", "Groudon and Kyogre fight at the shore, and Rayquaza is in the park to hear it."),
            Scene("distortion", "The Distortion World", 487, "483 484 487", 504, 132, "483@474,150 484@534,150",
                "When time and space argue, something listens behind the air.", "Dialga and Palkia fight, any time but at night, with Giratina in the park."),
            Scene("three-dragons", "The Three Dragons", 646, "643 644 646", 880, 124, "643@850,140 644@912,140",
                "Truth and ideals meet, and the cold comes to see.", "Reshiram and Zekrom fight, any time but at night, with Kyurem in the park."),
            Scene("mew-mewtwo", "Neither Can Win", 150, "151 150", 504, 420, "150@478,440^4 151@532,436^14",
                "The oldest and its copy. Nobody has ever kept the score.", "Mew and Mewtwo meet, any time but at night."),
            Scene("regigigas", "Regigigas Awakens", 486, "377 378 379 486", 870, 398, "486@870,396 377@826,410 378@914,410 379@870,432",
                "Bring stone, ice and steel together.", "Regirock, Regice and Registeel gather round Regigigas, in the morning or by day."),
            Scene("burned-tower", "The Burned Tower", 250, "250 243|244|245", 110, 190, "250@112,186^18 243@74,214 244@150,214",
                "The beasts lie down, and the colors of a rainbow come after.", "Ho-Oh comes down among the legendary beasts, by day and never in the rain."),
            Scene("lake-spirits", "The Lake Spirits", 482, "480 481 482", 604, 712, "480@566,720^8 481@604,736^8 482@642,720^8",
                "Three lakes, one dusk.", "Uxie, Mesprit and Azelf meet by the water in the evening."),
        ]),
        new("Rare sights",
        [
            Scene("red-gyarados", "The Red Gyarados", 130, "", 250, 1252, "130@250,1268",
                "Something red under the waves.", "A shiny Gyarados lives in the sea, and comes up now and then."),
            Scene("shiny-visitor", "A Shiny Visitor", 263, "", 190, 866, "263@190,880",
                "One wild guest in a hundred.", "Wild Pokémon walk in on their own while the park is open. Very few of them are shiny."),
            Scene("familiar-face", "A Familiar Face", 1, "", 330, 1112, "1@330,1122",
                "The ones you let go remember the way.", "Send a Pokémon to the Wilds, then keep the park open. It may come by to visit."),
            Scene("great-leap", "The Great Leap", 129, "129", 660, 960, "129@660,970^26",
                "It splashes. It splashes. And one day...", "Magikarp leaps out of the water all the time. One leap in a few is enormous."),
            Scene("overboard", "Overboard!", 54, "54", 640, 930, "54@640,938",
                "Its head hurts too much to remember it can't swim.", "Psyduck goes wading, any time but at night."),
            Scene("great-dam", "The Great Dam", 400, "399|400", 590, 960, "399@562,930",
                "Give the little builder time.", "Bidoof brings one stick at a time to the lake. The dam takes twelve, and Bidoof is proud of it."),
            Scene("odd-one-out", "The Odd One Out", 25, "", 440, 900, "25@424,906 25@458,906",
                "Same face, other colors.", "Two Pokémon of the same species, only one of them shiny."),
            Scene("sparkles", "Comparing Sparkles", 196, "", 300, 890, "196@282,898 6@322,898",
                "It takes two very rare ones.", "Two shiny Pokémon of different species."),
        ]),
        new("Together",
        [
            Scene("skitty-wailord", "An Unlikely Friendship", 300, "300 321", 330, 1180, "300@338,1166 321@338,1216",
                "One fits in your hand. The other could swallow the beach.", "Skitty and Wailord meet at the water's edge."),
            Scene("magneton", "Magneton Assembles", 82, "81 81 81", 600, 860, "81@592,868^6 81@608,868^6 81@600,868^20",
                "One is a magnet. Three is a decision.", "Three Magnemite in the park, any time but at night."),
            Scene("dugtrio", "Dugtrio?", 51, "50 50 50", 160, 880, "50@152,892 50@168,892 50@160,886",
                "Three holes, very close together.", "Three Diglett in the park, any time but at night."),
            Scene("eevee-picnic", "The Eevee Picnic", 133, "133|134|135|136|196|197|470|471|700 133|134|135|136|196|197|470|471|700", 428, 862, "133@410,872 134@448,874 135@430,858",
                "Enough of the family, and a sunny lawn.", "Two or more of the Eevee family, any time but at night."),
            Scene("crossing", "The Crossing", 131, "131|270|226", 620, 950, "131@612,966 25@616,950",
                "Someone needs a ride.", "Lapras, Mantine or Lotad, and someone near the shore who can't swim."),
            Scene("morning-call", "The Morning Call", 294, "", 504, 912, "294@504,914 25@476,934 133@504,938 263@532,934",
                "Be on the plaza early.", "In the morning, with three residents or more awake around the plaza."),
            Scene("eight-ways", "Eight Ways to Grow", 136, "134|135|136|196|197|470|471|700 134|135|136|196|197|470|471|700", 300, 880, "133@300,900 134@270,880 136@300,866 196@330,880",
                "The little one is choosing.", "Eevee's evolutions show off, any time but at night. It is better with Eevee there to watch."),
            Scene("curled-up", "Curled Up", 700, "133|134|135|136|196|197|470|471|700 133|134|135|136|196|197|470|471|700", 442, 836, "700@442,836 133@428,844 197@458,844",
                "The family sleeps in one pile.", "Two or more of the Eevee family, at night."),
            Scene("cousins", "Distant Cousins", 37, "", 840, 440, "37@822,450 37@858,450",
                "Same name, another region.", "Two forms of the same species."),
        ]),
        new("Day and night",
        [
            Scene("sleeping-giant", "The Sleeping Giant", 143, "143", 652, 1128, "143@650,1146 25@606,1146 163@700,1146",
                "You can't cross the bridge. Play something.", "Snorlax falls asleep right across the way."),
            Scene("nightmares", "A Night of Nightmares", 491, "491", 504, 760, "491@504,748^8 25@476,770 163@534,772",
                "Don't fall asleep near the shadow.", "Darkrai at night, near someone asleep outside."),
            Scene("lights", "Lights in the Dark", 313, "313 314", 500, 640, "313@484,650^14 314@522,650^14",
                "At dusk, look for a heart.", "Volbeat and Illumise, once the evening comes."),
            Scene("rain-chorus", "The Rain Chorus", 186, "186|62 60|61|186|62|194|195|270|271|418|535|536|537", 800, 1130, "186@800,1130 60@830,1134 60@850,1140",
                "Someone has to lead the choir.", "Politoed or Poliwrath in the rain, with other Pokémon of the pond."),
            Scene("campfire", "The Campfire", 4, "", 510, 616, "4@504,610 25@530,626 163@482,630",
                "A dry evening, and someone with a flame.", "A Fire type lights it in the evening or at night, if it isn't raining."),
            Scene("lullaby", "The Lullaby", 39, "39|174", 430, 920, "39@430,924 25@404,930 133@458,930",
                "Nobody hears the end of it.", "Jigglypuff or Igglybuff, with someone awake close by."),
            Scene("tree-ran", "The Tree That Ran", 185, "185|438", 240, 880, "185@240,892",
                "Trees like rain. This one doesn't.", "Sudowoodo is pretending to be a tree when the rain starts."),
            Scene("on-the-hour", "On the Hour", 163, "163|164", 580, 850, "163@580,856",
                "It has never been late.", "Hoothoot or Noctowl hoots once for every hour the park stays open."),
        ]),
        new("Rivals",
        [
            Scene("sparring", "In Front of a Crowd", 68, "", 504, 660, "68@484,668 62@526,668 25@466,686 133@506,690 263@546,686",
                "Two rivals, and a lot of friends watching.", "Two fighters like Machamp, Hawlucha or Lucario, and an audience."),
            Scene("dojo", "The Dojo", 107, "106|107|237 106|107|237", 470, 700, "106@448,710 107@492,710 237@470,692",
                "Kicks on the left, punches on the right.", "Two or three of Hitmonlee, Hitmonchan and Hitmontop, any time but at night."),
            Scene("staring", "Staring Contest", 384, "", 500, 124, "448@482,130 445@518,130",
                "Neither will be the first to blink.", "Two of the cool ones, like Lucario, Garchomp or Greninja, meet somewhere high."),
            Scene("getting-even", "Getting Even", 52, "", 330, 880, "52@316,888 25@344,888",
                "It didn't forget.", "Someone plays tricks on the same Pokémon, over and over. The fifth is one too many."),
            Scene("standing-up", "Standing Up", 448, "", 440, 700, "448@440,706 25@416,714 261@468,706",
                "Pick on someone your own size.", "Someone gets picked on, and a friend or a brave one is around."),
            Scene("barrier", "Behind the Barrier", 122, "122|282|439|475|866", 380, 1090, "122@380,1096 25@360,1100 335@410,1096",
                "Nothing there? Try walking through it.", "Mr. Mime, Gardevoir or Gallade, when someone close by is running from another."),
            Scene("jab", "A Quick Jab", 453, "453|454", 590, 700, "453@576,708 25@604,708",
                "Being too charming has a price.", "Croagunk or Toxicroak, when someone near it falls in love."),
        ]),
        new("Mischief",
        [
            Scene("shadow", "In Your Shadow", 94, "94", 210, 860, "25@210,872",
                "Count the shadows. One is smiling.", "Gengar in the evening or at night. Look at who it follows."),
            Scene("drawing", "Drawing on Faces", 39, "39|174", 442, 836, "39@462,844 25@432,846",
                "Never sleep through its song.", "Jigglypuff or Igglybuff sings, and somebody close by falls asleep."),
            Scene("wake-up-dig", "Wake-up Dig", 50, "50|51", 120, 846, "50@120,852 25@120,838",
                "The nap was going so well.", "Diglett or Dugtrio, and someone napping outside."),
            Scene("thin-air", "Into Thin Air", 92, "", 470, 190, "92@470,200^8",
                "It was right there.", "Any Ghost type. It comes back a few seconds later."),
            Scene("camouflage", "Find It If You Can", 352, "352", 860, 160, "352@860,168",
                "Only its belt gives it away.", "Kecleon blends in where Pokémon nap or hide."),
            Scene("dittos", "Double Double", 132, "132 132", 420, 1100, "132@404,1106 132@438,1106",
                "Two of them. Who copies whom?", "Two Ditto, any time but at night."),
            Scene("headache", "A Shared Headache", 54, "54 54", 600, 910, "54@586,904 54@616,904",
                "Two of them, one pain.", "Two Psyduck, any time but at night."),
            Scene("best-bed", "The Best Bed", 143, "143", 586, 852, "143@586,858 25@568,860 133@606,862",
                "Warm, soft, and it snores.", "At night, Snorlax asleep outside, and two little ones who haven't evolved yet. Never in the rain."),
            Scene("copycats", "Copycats", 311, "", 340, 1110, "311@324,1116 311@356,1116",
                "Twins from the same family.", "Two Pokémon of the same species, any time but at night."),
            Scene("too-close", "Too Close to a Legend", 25, "", 880, 128, "150@896,134 54@860,138",
                "The small ones have no fear.", "One of the dozy ones, like Psyduck or Slowpoke, and a legendary Pokémon."),
            Scene("dramatic-pose", "Strike a Pose", 6, "", 96, 150, "6@96,160",
                "The crater makes a good stage.", "One of the cool ones, like Charizard, Lucario or Umbreon, poses somewhere high."),
            Scene("not-me", "It Wasn't Me", 570, "570|571", 260, 1100, "570@246,1106 25@274,1106",
                "The wrong one got the blame.", "Zorua or Zoroark, with at least two others to fool."),
        ]),
        new("Family",
        [
            Scene("looking-up", "Looking Up", 175, "", 860, 880, "175@846,888 176@874,888",
                "One day, it will be that tall.", "A young Pokémon and what it will become, any time but at night."),
            Scene("growing-up", "Growing Up", 2, "", 504, 860, "2@538,880",
                "Don't look away.", "A wild visitor evolves in the middle of the park. Keep it open."),
            Scene("not-today", "Not Today", 25, "", 460, 930, "25@460,936",
                "It stopped. It looks pleased.", "A resident who could still evolve. It happens once in a long while."),
            Scene("party", "The Party", 113, "", 504, 930, "113@504,934 25@480,944 133@528,944 175@504,956",
                "You've known each other a year.", "The day you met one of your residents comes round again."),
        ]),
    ];

    public static readonly IReadOnlyList<ParkScene> Scenes = [.. Films.SelectMany(f => f.Scenes)];

    private static readonly Dictionary<string, ParkScene> ById = Scenes.ToDictionary(s => s.Id);

    public static ParkScene? Find(string? id) => id is not null && ById.TryGetValue(id, out var scene) ? scene : null;

    /// <summary>The scene an event of the news was, by its name; an evolution carries the Pokémon's.</summary>
    public static ParkScene? FromNews(string text) =>
        text.EndsWith("stopped evolving! It looks rather pleased with itself.", StringComparison.Ordinal) ? ById["not-today"]
        : text.Contains(" evolved into ", StringComparison.Ordinal) ? ById["growing-up"]
        : Scenes.FirstOrDefault(s => text == $"Special event: {s.Name}");

    // ── Judging a photo ────────────────────────────────────────────────────

    /// <summary>What a photo of a scene is worth.</summary>
    /// <param name="cast">What each of the scene's Pokémon covers.</param>
    /// <param name="frame">What the photo shows, in the same units.</param>
    /// <param name="moment">Whether something is happening right now.</param>
    public static ParkStars Judge(IReadOnlyList<ParkBox> cast, ParkBox frame, bool moment)
    {
        var inside = cast.Where(b => b.Right > frame.Left && b.Left < frame.Right && b.Bottom > frame.Top && b.Top < frame.Bottom).ToArray();
        // Nobody of the scene in it: no photo of the scene at all.
        if (inside.Length == 0) return ParkStars.None;
        var stars = moment ? ParkStars.Moment : ParkStars.None;
        // A little over the edge is still in: half of each is enough.
        if (inside.Length == cast.Count && cast.All(b => frame.Contains((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2))) stars |= ParkStars.Everyone;
        var all = new ParkBox(inside.Min(b => b.Left), inside.Min(b => b.Top), inside.Max(b => b.Right), inside.Max(b => b.Bottom));
        if (all.Height >= frame.Height * 0.25f || all.Width >= frame.Width * 0.3f) stars |= ParkStars.Close;
        if (MathF.Abs((all.Left + all.Right - frame.Left - frame.Right) / 2) <= frame.Width * 0.1f &&
            MathF.Abs((all.Top + all.Bottom - frame.Top - frame.Bottom) / 2) <= frame.Height * 0.14f) stars |= ParkStars.Middle;
        return stars;
    }
}

/// <summary>A rectangle of the map.</summary>
public readonly record struct ParkBox(float Left, float Top, float Right, float Bottom)
{
    public float Width => Right - Left;
    public float Height => Bottom - Top;
    public bool Contains(float x, float y) => x >= Left && x <= Right && y >= Top && y <= Bottom;
}
