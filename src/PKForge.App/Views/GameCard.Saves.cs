using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>The saves of one game, or the older files of one adventure: one blade each, in the colours of the Pokémon that leads it.</summary>
internal sealed partial class GameCard
{
    /// <summary>The most blades side by side; the others come in as the open one moves.</summary>
    private const int MostBlades = 12;

    private IReadOnlyList<DetectedSave> _blades = [];
    private int _blade, _bladeFrom = -1;
    // The older files of one adventure rather than the game's saves; and the save they are compared with.
    private bool _versions;
    private string _mine = "";
    private CancellationTokenSource? _bladeLook;
    private readonly HashSet<string> _bladeUnread = new(StringComparer.Ordinal);

    private DetectedSave? Blade => _blade < _blades.Count ? _blades[_blade] : null;

    private void OpenSaves()
    {
        (_versions, _mine, _blades) = (false, _save.DocumentId, [.. _ofGame.Select(group => SaveLibrary.Holds(group, _save.DocumentId) ? _save : group.Lead.Save)]);
        ShowSaves(1);
    }

    /// <summary>Every file of this adventure, when it is the game's only one.</summary>
    private IReadOnlyList<DetectedSave> Files => _ofGame is [var only] ? [only.Lead.Save, .. only.Versions.Select(version => version.Save)] : [];

    /// <summary>The older files of this adventure, after the one the card is of.</summary>
    private void OpenVersions(IReadOnlyList<DetectedSave> versions)
    {
        (_versions, _mine, _blades) = (true, _save.DocumentId, [_save, .. versions]);
        ShowSaves(1);
    }

    private void ShowSaves(int open)
    {
        (_blade, _bladeFrom) = (Math.Min(open, _blades.Count - 1), -1);
        Go(GameCardFace.Saves);
        LookAtBlade();
    }

    /// <summary>Reads the file under the open blade once it stays there.</summary>
    private async void LookAtBlade()
    {
        _bladeLook?.Cancel();
        if (Blade is not { } save || _model.Known(save) is not null) return;
        var look = _bladeLook = CancellationTokenSource.CreateLinkedTokenSource(_looking.Token);
        try
        {
            await Task.Delay(180, look.Token);
            var reading = await _model.ReadAsync(save, [], _ => { if (!look.IsCancellationRequested) News(); }, look.Token);
            if (reading is null) _bladeUnread.Add(save.DocumentId); else _bladeUnread.Remove(save.DocumentId);
            if (!look.IsCancellationRequested && !Closed) News();
        }
        catch (OperationCanceledException) { }
    }

    // ── Painting ───────────────────────────────────────────────────────────

    /// <summary>What tells a save from the others of its game: its trainer, or its file when two share the name.</summary>
    private string WhoOf(DetectedSave save) => save.TrainerName is { Length: > 0 } who ? who : Path.GetFileNameWithoutExtension(save.FileName);

    /// <summary>Said under a trainer's name that two saves share: their language, or the file.</summary>
    private string? TwinOf(DetectedSave save)
    {
        var twins = _blades.Where(other => other != save && WhoOf(other) == WhoOf(save)).ToList();
        if (_versions || twins.Count == 0) return null;
        return save.Language is { Length: > 0 } tag && twins.All(twin => twin.Language != tag) ? SaveLanguages.NameOf(tag) ?? save.FileName : save.FileName;
    }

    private static string TagOf(DetectedSave save) => save.Identity?.IsHidden == true ? save.IsCopy ? "Backup copy" : "Hidden" : save.IsCopy ? "Copy on Home" : "On Home";
    private static string DayOf(DetectedSave save) => save.LastModified is { } at ? RestorePoints.Day(at, DateTimeOffset.Now) : "";
    private static string SeenAt(DetectedSave save) => save.LastModified is { } at
        ? (DateTimeOffset.Now.Date - at.ToLocalTime().Date).Days <= 1 ? $"{DayOf(save)}, {at.ToLocalTime():HH:mm}" : DayOf(save) : "";

    private void PaintSaves(ChipArt a, float spread, float rise)
    {
        if (spread >= 1 && rise >= 1 && !Playing("blade")) Keep(a, "wide", (_news, Face, _blade), art => DrawSaves(art, 1, 1, 1));
        else DrawSaves(a, spread, rise, DialShapes.Settle(At("blade")));
    }

    private void DrawSaves(ChipArt a, float spread, float rise, float turned)
    {
        var (first, count) = RestoreBlades.Window(_blades.Count, _blade, MostBlades);
        var (open, from) = (_blade - first, _bladeFrom < first || _bladeFrom >= first + count ? -1 : _bladeFrom - first);
        // Many are narrow: the first and the last then get what the screen's edges take from them.
        var (width, inset) = count > 4 ? (a.Page.Width + 8, 26) : (a.Page.Width + 34, 0);
        var wide = (count switch { 2 => 380, <= 4 => 316, _ => 290 }) + MathF.Min(60, Extra(a) * .3f);
        var edges = Edges(count, open, from, from < 0 ? 1 : turned, width - inset, wide);
        // They come from the rim, where the window ends.
        for (var i = 0; i <= count; i++) edges[i] = i == 0 ? -60 : DialShapes.Between(Window + i * 2, i == count ? Beyond(a) : edges[i] + inset, spread);
        var strips = count > 1 && (width - inset - wide) / (count - 1) < 60;
        for (var i = 0; i < count; i++) if (i != open && !(i == from && turned < 1)) ShutSave(a, _blades[first + i], first + i, edges[i], edges[i + 1], strips);
        if (from >= 0 && turned < 1) OpenSaveBlade(a, _blades[_bladeFrom], edges[from], edges[from + 1], 1 - turned, rise);
        OpenSaveBlade(a, _blades[_blade], edges[open], edges[open + 1], from < 0 ? 1 : turned, rise);
        Rims(a, edges[open], edges[open + 1]);
        if (rise <= .02f) return;
        var up = ChipArt.Round((1 - rise) * -58);
        var save = _blades[_blade];
        Ring(a, Enumerable.Range(0, count).Select(i =>
        {
            var place = first + i;
            return new Hoop(edges[i], edges[i + 1], _versions ? _blades[place].FileName : TagOf(_blades[place]), i == open, Act: () => OpenBladeAt(place));
        }), up);
        var top = up - a.Page.Spare;
        NamePlate(a, edges[open], edges[open + 1], WhoOf(save), SeenAt(save), 21 + top, 53 + top, 28, from < 0 || turned >= 1 ? 0 : wide);
        if ((from < 0 || turned > .7f) && TwinOf(save) is { } twin)
        {
            var y = 63 + top;
            a.Say(ChipArt.Fit(twin, edges[open + 1] - edges[open] - 24), (edges[open] + edges[open + 1]) / 2 + Dial.E(y), y, T.Value, SKTextAlign.Center, shade: Cut);
        }
    }

    private (float Left, float Right) Seen(ChipArt a, float from, float to, float y) => (MathF.Max(0, from + Dial.E(y)), MathF.Min(a.Page.Width, to + Dial.E(y)));

    /// <summary>The colours of who leads a save, across its blade; without anybody, its console's and the game's cover.</summary>
    private void SaveColours(ChipArt a, DetectedSave save, float from, float to)
    {
        var (left, right) = (MathF.Max(from, -20), MathF.Min(to, a.Page.Width + 60));
        a.Rect(MathF.Max(-1, left - 60), Roof(a), right + 1, Foot(a) + 1, T.Panel);
        a.Beams(y => left + Dial.E(y), Roof(a), Foot(a), Spread(right - left), ColoursOf(save), .6f, 0, 1);
    }

    /// <param name="strip">Too narrow for a Pokémon: only the trainer's name, along the blade.</param>
    private void ShutSave(ChipArt a, DetectedSave save, int place, float from, float to, bool strip)
    {
        var shape = Dial.Arc(from, to, Roof(a), Foot(a) + 1);
        var low = a.Page.Spare;
        var wide = to - from - (from < 0 ? 40 : 0);
        a.Inside(shape, () =>
        {
            SaveColours(a, save, from, to);
            using (var shade = new SKPaint { Color = Dim.WithAlpha(76) }) a.Canvas.DrawRect(-1, Roof(a), a.Page.Width + 2, Foot(a) - Roof(a) + 2, shade);
            var (l, r) = Seen(a, from, to, 180 + low);
            if (!strip)
            {
                if (LeadOf(save) is { } lead) { if (Front(lead) is { } body) a.Body(body, new SKPoint((l + r) / 2, 272 + low), body.Step(400, 200, 6)); }
                else CardPictures.Cover(CardGame.Of(save), 72, Arrived, out _)?.Middle(a, (l + r) / 2, 200 + low);
            }
        });
        Shut(a, from, to, 0);
        if (strip)
        {
            Spine(a, MathF.Max(from, 0), MathF.Min(to, a.Page.Width), 166, WhoOf(save), T.Value);
            Tap(shape, () => OpenBladeAt(place));
            return;
        }
        Panel(a, from, to, 270 + low, on: false);
        void Line(string text, float y, float size, SKColor ink)
        {
            var (l, r) = Seen(a, from, to, y + low + 6);
            size = DialShapes.SizeFor(text, r - l - 8, size);
            a.Say(ChipArt.Fit(text, r - l - 8, size), (l + r) / 2, y + low, ink, SKTextAlign.Center, size);
        }
        bool Holds(string text)
        {
            var (l, r) = Seen(a, from, to, 308 + low);
            return ChipArt.Measure(text) <= r - l - 8;
        }
        Line(WhoOf(save), 284, wide > 110 ? 20 : 16, T.Value);
        if (TwinOf(save) is { } twin && Holds(twin)) Line(twin, 302, 12, T.Label);
        else if (wide >= 80 && save.PlayTime is { Length: > 0 } time && Holds($"Played {Short(time)}")) Line($"Played {Short(time)}", 302, 12, T.Best);
        if (wide >= 80) Line(DayOf(save), 318, 12, T.ColdInk);
        Tap(shape, () => OpenBladeAt(place));
    }

    private void OpenSaveBlade(ChipArt a, DetectedSave save, float from, float to, float opened, float rise)
    {
        var top = 242 + a.Page.Spare;
        a.Inside(Dial.Arc(from, to, Roof(a), Foot(a) + 1), () =>
        {
            SaveColours(a, save, from, to);
            var middle = (MathF.Max(from, -12) + MathF.Min(to, a.Page.Width + 40)) / 2;
            if (LeadOf(save) is { } lead) { if (Front(lead) is { } body) a.Body(body, new SKPoint(middle + Dial.E(150) + 6, top + 1), body.Step(to - from - 10, top + a.Page.Spare - 54, 9)); }
            else CardPictures.Cover(CardGame.Of(save), 132, Arrived, out _)?.Middle(a, middle + Dial.E(150) + 6, 150 + a.Page.Spare / 2);
            if (opened < .5f) return;
            var low = ChipArt.Round((1 - rise) * 96);
            if (low >= 95) return;
            a.Canvas.Save();
            a.Canvas.Translate(ChipArt.Round(Dial.E(top + low + 20) - Dial.E(top + 20)), low);
            Panel(a, from, to, top, on: true);
            var (left, right) = (MathF.Max(from, -Dial.E(top + 40) - 6), MathF.Min(to, a.Page.Width - Dial.E(top + 40) + 4));
            var reading = _model.Known(save);
            if (_bladeUnread.Contains(save.DocumentId) && reading is null)
                a.Say("The rest of this file can't be read.", (left + right) / 2 + Dial.E(top + 28), top + 28, DialShapes.BadInk, SKTextAlign.Center);
            else
            {
                if (reading is not null) Lineup(a, left, right, [.. reading.Now.Team.SkipWhile(mon => mon.IsEgg).Skip(1), .. reading.Now.Team.TakeWhile(mon => mon.IsEgg)], top + 24);
                Numbers(a, left, right, BladeFacts(save, reading), top + 33.5f);
            }
            Button(a, left, right, "Open", "game", top + 61, () => { if (save == Blade) OpenSave(save); });
            a.Canvas.Restore();
        });
    }

    private static List<(string, string)> BladeFacts(DetectedSave save, GameReading? reading)
    {
        if (reading is null) return [("Played", save.PlayTime is { } time ? Short(time) : ""), ("Badges", ""), ("Caught", ""), ("Pokémon", ""), ("Money", "")];
        var facts = PastFacts(reading.Now);
        if (reading.Insight.DexTotal > 0) facts.Insert(facts.FindIndex(fact => fact.Item1 == "Pokémon"), ("Caught", reading.Insight.DexCaught.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)));
        return facts;
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    private IReadOnlyList<(string, string)> SaveKeys() => _blades.Count < 2 ? [("A", "Open"), ("X", "Actions"), ("B", "Back")]
        : [("A", "Open"), ("Y", "Compare"), ("X", "Actions"), ("B", "Back")];

    private (string, string, bool) SavesTold() => Blade is not { } save ? ("", "", false)
        : _versions ? (save.FolderHint ?? save.FileName, save.DocumentId == _mine ? "is the one you play" : TagOf(save), false)
        : (save.FileName, ViewModels.SaveDescriptions.EmulatorName(save.Emulator), false);

    private void PressSaves(PadButton button)
    {
        switch (button)
        {
            case PadButton.Left: MoveBlade(-1); break;
            case PadButton.Right: MoveBlade(1); break;
            case PadButton.A when Blade is { } save: OpenSave(save); break;
            case PadButton.X when Blade is { } save: ActionsOf(save); break;
            case PadButton.Y when _blades.Count > 1: CompareBlade(); break;
            case PadButton.B: _bladeLook?.Cancel(); Back(); break;
        }
    }

    private void MoveBlade(int by) => OpenBladeAt(Math.Clamp(_blade + by, 0, _blades.Count - 1));

    private void OpenBladeAt(int place)
    {
        if (place == _blade) return;
        (_bladeFrom, _blade) = (_blade, place);
        Skip("spread");
        Play("blade", 0.26f);
        LookAtBlade();
        Redraw();
    }

    /// <summary>The open blade beside the card's own save; on that one, beside the only other there is.</summary>
    private void CompareBlade()
    {
        if (Blade is not { } save || _blades.FirstOrDefault(blade => blade.DocumentId == _mine) is not { } mine) return;
        var other = save.DocumentId != _mine ? save : _blades.Count == 2 ? _blades.First(blade => blade.DocumentId != _mine) : null;
        if (other is null) Tell("Go to the save to compare it with.");
        else Run(() => CompareAsync(mine, other));
    }

    /// <summary>What can be done with the open blade's save; going back finds the blades again.</summary>
    private void ActionsOf(DetectedSave save)
    {
        _bladeLook?.Cancel();
        if (save.DocumentId != _save.DocumentId) Turn(save);
        OpenActions(card: true);
    }
}
