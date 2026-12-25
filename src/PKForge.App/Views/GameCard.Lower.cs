using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// Under the card: the game's logo on its banner, and the wheel of the rim seen from above: the team
/// on its edge, and what else the save says on the rings under it.
/// </summary>
internal sealed partial class GameCard
{
    private static readonly DialWheel LowWheel = new(206.5f, -494);

    /// <summary>The save the lower screen is about: the open blade's, or the card's.</summary>
    private DetectedSave Below => Face == GameCardFace.Saves && Blade is { } save ? save : _save;

    protected override void PaintLower(ChipArt a)
    {
        // It follows a blade once it is open, not while it opens.
        Keep(a, "all", (_news, Face, _point, _blade, _choice, _lookRow), art =>
        {
            if (Face == GameCardFace.Look) { LowerLook(art); return; }
            var save = Below;
            var (game, named) = (CardGame.Of(save), TitleOf(save));
            if (Face == GameCardFace.WhichGame && Choices() is { Count: > 0 } choices)
            {
                // A hack with no picture shows the game it is built on, in the shade.
                var label = choices[_choice].ArtLabel;
                (game, named) = (CardGame.Of(label ?? choices.FirstOrDefault(choice => choice.ArtLabel is not null)?.ArtLabel), label is null ? "A ROM hack" : Plain(label));
            }
            var (wheel, scale) = Fit(art);
            LowerPicture(art, wheel, 676 * scale, game, save, 220, 92, new SKPoint(290, 84), 214, named, shaded: named == "A ROM hack");
            var reading = _model.Known(save);
            var past = Face == GameCardFace.Points && Point is { } point ? _then.GetValueOrDefault(point.BackupId) : null;
            var team = Face == GameCardFace.Points ? past?.Team : reading?.Now.Team;
            LowerTeam(art, wheel, 676 * scale, team ?? []);
            if (Face == GameCardFace.Points) Ringed(art, wheel, 744 * scale, 140, past is null && Point is { } gone && _then.ContainsKey(gone.BackupId) ? [("Restore point", "Can't be read")] : ThenAndNow(past, reading?.Now), dark: true);
            else
            {
                Ringed(art, wheel, 744 * scale, 53, FirstRing(save, reading), dark: true);
                Ringed(art, wheel, 800 * scale, 90, [("Emulator", save.IsCopy ? "Backup copy" : SaveDescriptions.EmulatorName(save.Emulator)), ("File", save.FileName), ("Folder", save.FolderHint ?? "None")], dark: false);
            }
        });
    }

    /// <summary>The wheel of a lower screen wider or taller than the usual one stays in its middle, and lower by what there is to spare.</summary>
    private static (DialWheel Wheel, float Scale) Fit(ChipArt a) => (new DialWheel(a.Page.Width / 2, LowWheel.Y + a.Page.Spare * .6f), 1);

    private void LowerPicture(ChipArt a, DialWheel wheel, float radius, CardGame game, DetectedSave save, int height, float at, SKPoint logoAt, int logoWidth, string named, bool shaded = false)
    {
        var (width, roof) = (a.Page.Width, -a.Page.Spare - 1);
        using var edge = wheel.Arc(radius, 66, 114);
        using var shape = wheel.Arc(radius, 60, 120);
        shape.LineTo(-40, roof - 20);
        shape.LineTo(width + 40, roof - 20);
        shape.Close();
        var (none, turned) = (false, false);
        a.Inside(shape, () =>
        {
            a.Rect(-1, roof, width + 1, 400, T.Panel);
            var tall = height + a.Page.Spare * 1.6f;
            if (CardPictures.Banner(game, width, tall, Arrived, out none) is { } banner)
            {
                var left = Math.Clamp(at / 413 * width - banner.Width * banner.Focus, MathF.Min(0, width - banner.Width), 0);
                banner.Draw(a, left, roof + (height > 250 ? -8 : 0));
                // A picture whose subject stands at its end leaves the other side to the logo.
                turned = left + banner.Width * banner.Focus > width * .55f;
            }
            else if (none)
                a.Beams(y => -4, roof, wheel.Y + radius, Spread(width + 8), ColoursOf(save), .6f, 0, 1);
            if (shaded) a.Rect(-1, roof, width + 1, 400, Dim.WithAlpha(150));
        });
        // Without a picture beside it, the name stands in the middle.
        var (x, y) = (none || shaded ? width / 2 : (turned ? 413 - logoAt.X : logoAt.X) / 413 * width, logoAt.Y - a.Page.Spare * .3f);
        var plain = shaded;
        if (!shaded && CardPictures.Logo(game, logoWidth, 124, Arrived, out plain) is { } logo)
            // A tall one goes up, clear of the heads of the team below.
            logo.Middle(a, x, MathF.Max(logo.Height / 2 + 6 - a.Page.Spare, MathF.Min(y, 113 - logo.Height / 2)));
        else if (plain) Words(a, named, x, y, 2 * MathF.Min(x, width - x) - 28, 40, SKColors.White);
        a.Outline(edge, T.Rim, 1.6f);
    }

    /// <summary>Six places on the rim, a Pokémon and its level in each.</summary>
    private void LowerTeam(ChipArt a, DialWheel wheel, float radius, IReadOnlyList<RestoreMember> team)
    {
        const float last = 107.4f, step = (107.4f - 72.6f) / 6;
        for (var i = 0; i < 6; i++)
        {
            var high = last - i * step;
            a.Plate(wheel.Slice(radius + 4, radius + 64, high - step + .2f, high - .2f, 4), i < team.Count ? DialPlate.Cold : DialPlate.Rest);
            if (i >= team.Count) continue;
            var at = wheel.At(radius + 28, high - step / 2);
            var mon = team[i];
            Member(a, mon.Look, mon.IsEgg, at.X, at.Y + (mon.IsEgg ? 13 : 15), mon.IsEgg ? 5 : 6);
            a.Say(mon.IsEgg ? "Egg" : mon.Level?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", at.X, at.Y + 24, T.ColdInk, SKTextAlign.Center, mon.IsEgg ? 12 : 16);
        }
    }

    private IReadOnlyList<(string, string)> FirstRing(DetectedSave save, GameReading? reading)
    {
        var ring = new List<(string, string)>();
        // The scan read the ID too, but not how the game writes it.
        if ((reading?.Insight.Ids.TidText ?? save.TrainerId?.ToString("00000", System.Globalization.CultureInfo.InvariantCulture)) is { } id) ring.Add(("ID", id));
        if (SaveLanguages.NameOf(save.Language) is { } language) ring.Add(("Language", language));
        // The hour says nothing any more of a save from another year.
        ring.Add(("Saved", GameCardModel.WrittenAt(save, save.DocumentId == _save.DocumentId ? Points : []) is not { } at ? "Unknown"
            : RestorePoints.Day(at, DateTimeOffset.Now) + (at.ToLocalTime().Year == DateTimeOffset.Now.Year ? at.ToLocalTime().ToString("', 'HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "")));
        return ring;
    }

    /// <summary>The numbers of a point beside what they have become.</summary>
    private static IReadOnlyList<(string, string)> ThenAndNow(RestoreState? then, RestoreState? now)
    {
        var (was, has) = (PastFacts(then), PastFacts(now));
        return [.. was.Select(fact => (fact.Item1, fact.Item2.Length == 0 ? "" : has.FirstOrDefault(other => other.Item1 == fact.Item1).Item2 is { Length: > 0 } today && today != fact.Item2 ? $"{fact.Item2}\nnow {today}" : fact.Item2))];
    }

    /// <summary>A ring of the wheel: labels over their values, turned with it.</summary>
    private static void Ringed(ChipArt a, DialWheel wheel, float inner, float high, IReadOnlyList<(string Label, string Value)> parts, bool dark)
    {
        const float first = 72.6f, last = 107.4f;
        // The middle one has the longest words where there are three; of four, those at the ends are cut by the screen's edges.
        float[] shares = parts.Count switch { 3 when !dark => [.29f, .42f, .29f], 4 => [.28f, .21f, .23f, .28f], _ => [.. parts.Select(_ => 1f / parts.Count)] };
        // A ring that goes on under the screen's foot has air between its lines.
        var (labelAt, valueAt, pace) = high > 100 ? (18, 48, 27) : (13, 34, 16);
        var at = last;
        for (var i = 0; i < parts.Count; i++)
        {
            var step = (last - first) * shares[i];
            var (from, to) = (at - step, at);
            at = from;
            a.Plate(wheel.Slice(inner, inner + high, from + .2f, to - .2f, 4), dark ? new DialPlate(T.Dark, T.Dark, T.Line, 1) : DialPlate.Rest);
            // What is cut by the edge of the screen is not counted when its words are centred.
            float Middle(float y)
            {
                var (left, right) = (MathF.Max(6, wheel.At(y, to).X + 5), MathF.Min(a.Page.Width - 6, wheel.At(y, from).X - 5));
                return -wheel.Above(y, (left + right) / 2);
            }
            var room = MathF.Min(a.Page.Width - 6, wheel.At(inner + 24, from).X - 5) - MathF.Max(6, wheel.At(inner + 24, to).X + 5);
            var lines = parts[i].Value.Split('\n');
            if (lines.Length == 1 && ChipArt.Measure(lines[0]) > room) lines = [.. Broken(lines[0], room)];
            // Two lines close up, or the second goes under the screen's foot.
            var (label, value, line) = high <= 100 && lines.Length > 1 ? (11, 27, 14) : (labelAt, valueAt, pace);
            a.SayAt(parts[i].Label, wheel.At(inner + label, Middle(inner + label)), Middle(inner + label) - 90, Label, SKTextAlign.Center, 16);
            var size = lines.Length > 1 ? lines.Max(line => ChipArt.Measure(line, 16)) <= room ? 16 : 12 : DialShapes.SizeFor(lines[0], room, 20);
            for (var n = 0; n < lines.Length; n++)
            {
                if (high > 100) size = DialShapes.SizeFor(lines[n], room, n == 0 ? 24 : 16);
                var (y, middle) = (inner + value + n * line, Middle(inner + value + n * line));
                a.SayAt(ChipArt.Fit(lines[n], room, size), wheel.At(y, middle), middle - 90, n > 0 && dark ? T.Best : T.Value, SKTextAlign.Center, size);
            }
        }
    }

    /// <summary>Words on two lines; what is longer still loses its middle, never its end.</summary>
    private static IEnumerable<string> Broken(string text, float room)
    {
        var cut = 1;
        while (cut < text.Length && ChipArt.Measure(text[..(cut + 1)]) <= room) cut++;
        // After a space or a mark when there is one near.
        var soft = text.LastIndexOfAny([' ', '_', '-', '/', '.'], cut - 1);
        if (soft > cut / 2) cut = soft + 1;
        yield return text[..cut].TrimEnd();
        var rest = text[cut..].TrimStart();
        if (ChipArt.Measure(rest) > room)
        {
            var from = 1;
            while (from < rest.Length && ChipArt.Measure("…" + rest[from..]) > room) from++;
            rest = "…" + rest[from..];
        }
        yield return rest;
    }

    /// <summary>The logo and the banner as Home's lower screen shows them, and the three pictures to touch.</summary>
    private void LowerLook(ChipArt a)
    {
        const float radius = 776, last = 105.6f, step = (105.6f - 74.4f) / 3;
        var (wheel, _) = Fit(a);
        LowerPicture(a, wheel, radius, Game, _save, 300, 212, new SKPoint(206.5f, 206), 236, TitleOf(_save));
        (string Word, string Icon)[] parts = [("Cover", "game"), ("Logo", "alpha"), ("Banner", "scan")];
        for (var i = 0; i < 3; i++)
        {
            var (row, high) = (CoverRow + i, last - i * step);
            var on = _lookRow == row;
            var shape = wheel.Slice(radius + 6, 910, high - step + .25f, high - .25f, 4);
            a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold);
            var at = wheel.At(radius + 34, high - step / 2);
            Icon(a, parts[i].Icon, at.X, at.Y - 10, on ? T.Ink : Idle);
            a.Say(parts[i].Word, at.X, at.Y + 16, on ? T.Ink : T.ColdInk, SKTextAlign.Center, 20, on ? Under : null);
            Tap(shape, () => ChooseLook(row));
        }
    }

    /// <summary>A finger across the lower screen turns the blades of the upper one.</summary>
    protected override bool DragLow(SKPoint from, SKPoint to, bool ended) => Face switch
    {
        GameCardFace.Points => DragBlades(from, to, 40, MovePoint, PointPlace),
        GameCardFace.Saves => DragBlades(from, to, 110, MoveBlade, () => _blade),
        GameCardFace.WhichGame => DragBlades(from, to, 110, MoveChoice, () => _choice),
        _ => false,
    };

    // ── The same without a second screen ───────────────────────────────────

    private void PaintDetails(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        if (away is not null) { Slid(a, away(2), () => Draw(a)); return; }
        Keep(a, "details", (_news, k), Draw, new SKRect(k - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));

        void Draw(ChipArt art)
        {
            var up = Up(art);
            var width = art.Page.Width;
            var reading = _reading;
            art.Plate(Hung(art, k, 46 + up, 106 + up), DialPlate.Rest);
            var team = reading?.Now.Team ?? [];
            var (left, right) = (k + Dial.E(80 + up) + 8, width - 8);
            for (var i = 0; i < team.Count; i++)
            {
                var x = left + (right - left) / 6 * (i + .5f);
                Member(art, team[i].Look, team[i].IsEgg, x, 88 + up, 3);
                art.Say(team[i].IsEgg ? "Egg" : $"Lv. {team[i].Level}", x, 96 + up, Label, SKTextAlign.Center);
            }
            if (team.Count == 0 && reading is not null) art.Say("Nobody in the party.", left + 8, 76 + up, Label, size: 16);
            List<(string, string)> facts = [.. FirstRing(_save, reading), ("Emulator", SaveDescriptions.EmulatorName(_save.Emulator)), ("File", _save.FileName), ("Folder", _save.FolderHint ?? "None")];
            var h = (Foot(art) - 2 - 109 - up) / facts.Count;
            for (var i = 0; i < facts.Count; i++)
            {
                var (y0, y1) = (109 + up + i * h, 109 + up + (i + 1) * h - 3);
                var y = (y0 + y1) / 2;
                art.Plate(Hung(art, k, y0, y1), DialPlate.Cold);
                var x = k + Dial.E(y) + 16;
                art.Say(facts[i].Item1, x, y, Idle, size: 16);
                var room = width - 14 - x - 76;
                var value = ChipArt.Measure(facts[i].Item2, 16) <= room ? facts[i].Item2 : string.Join(' ', Broken(facts[i].Item2, room * .72f));
                var size = DialShapes.SizeFor(value, room, 16);
                art.Say(ChipArt.Fit(value, room, size), width - 14, y, T.Value, SKTextAlign.Right, size);
            }
            Title(art, k, "Details", TitleOf(_save));
        }
    }
}
