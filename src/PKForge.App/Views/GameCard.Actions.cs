using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What X opens: what can be done with the save's file, what changed in it, and whether a ROM hack may be written.</summary>
internal sealed partial class GameCard
{
    private sealed record CardAction(string Word, string Value, string Icon, Action Do, string? Key = null, (string Who, string More)? Told = null);

    private IReadOnlyList<CardAction> _actions = [];
    private int _action, _answer = 1;
    // Another save's actions, opened over its blade: its card is the first of them.
    private bool _ofBlade;

    /// <summary>What the save has become since its last restore point; Since is null when there is none to compare with.</summary>
    private sealed record Journal(bool Read, BackupInfo? Since, IReadOnlyList<JournalFact> Facts);

    private Journal? _journal;
    private string? _headline;

    private void OpenActions(bool card = false)
    {
        (_action, _ofBlade) = (0, card);
        Go(GameCardFace.Actions);
        Gather();
        ReadJournal();
    }

    private static readonly string[] Numerals = ["No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten"];
    private static string Numeral(int count) => count < Numerals.Length ? Numerals[count] : count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The rows that make sense for this save.</summary>
    private void Gather()
    {
        var row = _model.Library.RowOf(_save.DocumentId);
        var others = row is null ? 0 : _model.Library.SameGame(row).Count;
        var chosen = _action < _actions.Count ? _actions[_action].Word : null;
        var list = new List<CardAction>();
        if (_ofBlade) list.Add(new("Its card", "", "game", () => Go(GameCardFace.Main)));
        list.Add(new("Take a snapshot", "", "kept", () => Run(SnapshotAsync), "Y", ("A snapshot", "is a restore point that you name")));
        if (!_unread) list.Add(new("What changed", _headline ?? "", "records", OpenChanged, Told: ("Since", "the last restore point")));
        if (others > 0 && !_unread) list.Add(new("Compare", $"{Numeral(others)} other {(others == 1 ? "save" : "saves")}", "range", () => Run(CompareAsync)));
        list.Add(new("Copy it to a folder", "", "folder", () => Run(() => row is null ? Task.CompletedTask : _model.Library.ExportAsync(row))));
        if (_reading is null && _save.Generation <= 5 && !_unread || _reading?.Shapes is { Count: > 0 })
            list.Add(new("For another emulator", _reading?.Shapes is { } shapes ? shapes.Count == 1 ? EmulatorOf(shapes[0]) : shapes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", "send",
                () => Run(ConvertAsync), Told: ("A new file", "is written beside this one")));
        if (row is { Versions.Count: > 0 }) list.Add(new("Older copies of the file", row.Versions.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "copy", () => OpenVersions([.. row.Versions.Select(version => version.Entry.Save)])));
        if (SendFlow.OneScreen) list.Add(new("Details", "", "info", () => Go(GameCardFace.Details)));
        // Hiding it from Home or keeping it there is not undone by this.
        if (!(_model.IdentityOf(_save) with { Hidden = false, KeepShown = false }).IsEmpty)
            list.Add(new("Reset to detected", "", "undo", () => Run(ResetAsync), Told: ("What you said of it", "is forgotten")));
        _actions = list;
        // The cursor stays on its row when others come in before it.
        _action = Math.Clamp(list.FindIndex(action => action.Word == chosen) is >= 0 and var at ? at : _action, 0, list.Count - 1);
        News();
    }

    private static string EmulatorOf(SaveContainer container) => container switch
    {
        SaveContainer.RetroArch => "RetroArch",
        SaveContainer.DeSmuME => "DraStic, DeSmuME",
        _ => "mGBA, melonDS",
    };

    private async void ReadJournal()
    {
        if (_journal is not null || _model.Library.RowOf(_save.DocumentId) is not { } row) return;
        var cancellation = _looking.Token;
        var read = await _model.Library.JournalAsync(row);
        if (cancellation.IsCancellationRequested || Closed) return;
        _journal = read is not { } journal ? new Journal(false, null, []) : new Journal(true, journal.Since, journal.Facts);
        _headline = _journal switch { { Read: false } => "", { Since: null } => "No restore point yet", var known => SaveJournal.Headline(known.Facts) ?? "Nothing" };
        if (Face == GameCardFace.Actions) Gather(); else News();
    }

    // ── Painting the actions ───────────────────────────────────────────────

    private void PaintActions(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        var top = 105 + Up(a);
        var h = MathF.Min(44, (Foot(a) - 2 - top) / Math.Max(1, _actions.Count));
        void One(ChipArt art, int i, bool on)
        {
            var action = _actions[i];
            var (y0, y1) = (top + i * h, top + (i + 1) * h - 3);
            Row(art, k, y0, y1, action.Word, action.Value, action.Icon, on, on ? 20 : 16);
            if (action.Key is { } key) art.Key(key, art.Page.Width - 20, (y0 + y1) / 2, on ? T.Ink : T.Key);
            Tap(Hung(art, k, y0 - 1.5f, y1 + 1.5f), () => { _action = i; Redraw(); action.Do(); });
        }
        if (away is not null)
        {
            Slid(a, away(0), () => PaintFacts(a, k));
            for (var i = 0; i < _actions.Count; i++) if (i != _action) { var row = i; Slid(a, away(i), () => One(a, row, false)); }
            if (_action < _actions.Count) Slid(a, away(_action), () => One(a, _action, true));
            Slid(a, away(0), () => PaintHead(a, k, TitleOf(_save), true));
            return;
        }
        Keep(a, "actions", (_news, k, _action), art =>
        {
            PaintFacts(art, k);
            for (var i = 0; i < _actions.Count; i++) if (i != _action) One(art, i, false);
            if (_action < _actions.Count) One(art, _action, true);
        }, new SKRect(k - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));
        Keep(a, "head", (_news, k), art => PaintHead(art, k, TitleOf(_save), true), new SKRect(k - 90, -a.Page.Spare, a.Page.Width + 1, 46 + Up(a)));
    }

    private void PressActions(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: _action = (_action + _actions.Count - 1) % _actions.Count; Redraw(); break;
            case PadButton.Down: _action = (_action + 1) % _actions.Count; Redraw(); break;
            case PadButton.A when _action < _actions.Count: _actions[_action].Do(); break;
            case PadButton.Y: Run(SnapshotAsync); break;
            case PadButton.L: Door(-1); break;
            case PadButton.R: Door(1); break;
            case PadButton.B: Back(); break;
        }
    }

    // ── What they do ───────────────────────────────────────────────────────

    /// <summary>Beside the other saves of the game: L and R there go from one to the next.</summary>
    private Task CompareAsync() => CompareAsync(_save, null);

    /// <summary>Two saves as two wheels. Every comparison the card makes goes through here.</summary>
    /// <param name="second">Whom it opens beside; null: the first of the others.</param>
    private async Task CompareAsync(DetectedSave first, DetectedSave? second)
    {
        if (_model.Library.RowOf(first.DocumentId) is not { } mine) return;
        var others = _model.Library.SameGame(mine).ToList();
        if (second is not null && _model.Library.RowOf(second.DocumentId) is { } wanted)
        {
            others.RemoveAll(row => row.Entry.Save.DocumentId == second.DocumentId);
            others.Insert(0, wanted);
        }
        if (others.Count == 0) return;
        var answer = await SaveCompareScreen.Show(Host, Sprites, _model.Library, mine, others, PointsOverAsync).Completion;
        if (answer is not { } done) return;
        if (done.Wrote) await _model.Picker.RescanAsync();
        if (done.Open is { } open)
        {
            OpenSave(_model.Find(open.Entry.Save.DocumentId) ?? open.Entry.Save);
            return;
        }
        // A snapshot may have been taken there, or a save hidden.
        _shelf = await _model.PointsOfAsync(_save);
        Follow();
    }

    /// <summary>A save's restore points over another page; the save to open, when it was left with one.</summary>
    private async Task<DetectedSave?> PointsOverAsync(DetectedSave save)
    {
        if ((await _model.PointsOfAsync(save)).Points.Count == 0)
        {
            await PadMenu.ShowAsync(Host, "No restore points yet", "PKForge keeps one before every change it makes to a save.", "OK");
            return null;
        }
        return (await ShowAsync(Host, Sprites, _model, save.DocumentId, () => [save], points: true)).Open;
    }

    /// <summary>Offers the other emulators' files; a conversion is written as a new file, never over the original.</summary>
    private async Task ConvertAsync()
    {
        if (_model.Library.RowOf(_save.DocumentId) is not { } row) return;
        var overlay = LoadingOverlay.Show(Host, "Reading the save…", "Nothing is written.");
        IReadOnlyList<(SaveContainer Target, SaveConversion Result)> conversions;
        try { conversions = await _model.Library.ConversionsAsync(row); }
        finally { overlay.Close(); }
        if (conversions.Count == 0) return;
        static string Named(SaveContainer target) => target switch
        {
            SaveContainer.RetroArch => "RetroArch (.srm)",
            SaveContainer.DeSmuME => "DraStic / DeSmuME (.dsv)",
            _ => "mGBA, melonDS and others (.sav)",
        };
        var options = conversions.Select(option => new PadOption(Named(option.Target), IconPath: "export",
            Detail: option.Result.Succeeded ? $"As {option.Result.FileName}" : option.Result.Refusal)).ToArray();
        var picked = await PadMenu.ShowAsync(Host, "For another emulator", null, options);
        if (picked is null) return;
        var chosen = conversions[Array.FindIndex(options, option => option.Label == picked)].Result;
        if (chosen.Succeeded) await _model.Library.WriteConversionAsync(row, chosen);
        else await PadMenu.ShowAsync(Host, "Not for this save", chosen.Refusal, "OK");
    }

    private async Task ResetAsync()
    {
        var said = _model.IdentityOf(_save);
        string[] goes =
        [
            .. new[]
            {
                (said.DisplayName is not null, "name"), (said.ColorKey is not null, "color"), (said.ArtKey is not null, "pictures"),
                (said.GameChoiceId is not null, SaveIdentityRules.TrainerOfChoice(said.GameChoiceId) is null ? "game" : "choice of trainer"), (said.AcceptedHackRisk, "permission to change it"), (said.Locked, "read-only setting"),
            }.Where(part => part.Item1).Select(part => part.Item2),
        ];
        var list = goes.Length switch { 0 => "", 1 => goes[0], _ => $"{string.Join(", ", goes[..^1])} and {goes[^1]}" };
        if (!await PadMenu.ConfirmAsync(Host, "Reset to detected?", $"Its {list} {(goes.Length == 1 && goes[0] != "pictures" ? "goes" : "go")}. The save file stays as it is.", "Reset")) return;
        _model.Forget(_save);
        Follow();
        Turn(_save);
        Back();
    }

    // ── What changed ───────────────────────────────────────────────────────

    /// <summary>How many facts are in sight.</summary>
    private const int FactsShown = 8;

    private int _fact;

    private void OpenChanged()
    {
        _fact = 0;
        Go(GameCardFace.Changed);
    }

    private void PaintChanged(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        if (away is not null) { Slid(a, away(2), () => Draw(a)); return; }
        Keep(a, "changed", (_news, k, _fact), Draw, new SKRect(k - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));

        void Draw(ChipArt art)
        {
            var up = Up(art);
            var (top, width) = (46 + up, art.Page.Width);
            var facts = _journal?.Facts ?? [];
            // A few facts take larger plates.
            var h = MathF.Min(48, (Foot(art) - 2 - top) / Math.Clamp(facts.Count, 1, FactsShown));
            for (var i = 0; i < FactsShown && _fact + i < facts.Count; i++)
            {
                var fact = facts[_fact + i];
                var (y0, y1) = (top + i * h, top + (i + 1) * h - 3);
                var y = (y0 + y1) / 2;
                art.Plate(Hung(art, k, y0, y1), DialPlate.Cold);
                var x = k + Dial.E(y) + 23;
                if (fact.Species > 0) { if (Small(new SpriteLook(fact.Species, 0, false)) is { } body) art.Body(body, new SKPoint(x, y1), body.Step(h > 40 ? 42 : 34, h + 4, h > 40 ? 4 : 3)); }
                else Icon(art, IconOf(fact.Kind), x, y, Idle);
                art.Say(ChipArt.Fit(fact.Text, width - x - 40, 16), x + 23, y, T.ColdInk, size: 16);
            }
            if (facts.Count > FactsShown)
            {
                // Where the list is, at its edge.
                var (track, share) = (Foot(art) - 4 - top, FactsShown / (float)facts.Count);
                art.Rect(width - 4, top, width - 1, top + track, T.Dark);
                art.Rect(width - 4, top + track * _fact / facts.Count, width - 1, top + track * _fact / facts.Count + track * share, T.Best);
            }
            var word = _journal switch
            {
                null => "Reading the save…",
                { Read: false } => "The save or its restore point couldn't be read.",
                { Since: null } => "No restore point of this save yet.",
                { Facts.Count: 0 } => "Nothing changed.",
                _ => "",
            };
            if (word.Length > 0)
            {
                art.Plate(Hung(art, k, top, top + 62), DialPlate.Rest);
                art.Say(ChipArt.Fit(word, width - k - 60, 16), k + Dial.E(top + 31) + 18, top + 31, _journal is { Read: false } ? DialShapes.BadInk : T.Value, size: 16);
            }
            Title(art, k, "What changed", _journal?.Since is { } since ? $"since {SinceWhen(since)}" : "");
        }
    }

    private static string SinceWhen(BackupInfo since) => SaveLibrary.SnapshotName(since.ChangeDescription) is { } name ? $"\"{name}\"" : RestorePoints.When(since.CreatedUtc, DateTimeOffset.Now);

    /// <summary>A side's title across the rim, and what it is about at its end.</summary>
    private static void Title(ChipArt a, float k, string text, string about)
    {
        var up = Up(a);
        float L(float y) => k - 10 + Dial.E(y + up);
        a.Plate([new(L(5), 5 + up, 4), new(a.Page.Width + 20, 5 + up), new(a.Page.Width + 20, 40 + up), new(L(40) + 4, 40 + up, 4)], DialPlate.Gloss, shadow: true);
        var x = L(23) + 24;
        a.Say(text, x, 22.5f + up, T.Ink, size: 28, shade: Under);
        var room = a.Page.Width - 24 - x - ChipArt.Measure(text, 28);
        var size = DialShapes.SizeFor(about, room, 16);
        if (about.Length > 0) a.Say(ChipArt.Fit(about, room, size), a.Page.Width - 12, 22.5f + up, Mix(T.Ink, T.GlossTop, .1f), SKTextAlign.Right, size, Under);
    }

    private static string IconOf(JournalFactKind kind) => kind switch
    {
        JournalFactKind.Badge => "records",
        JournalFactKind.Pokedex => "search",
        JournalFactKind.Money => "bag",
        JournalFactKind.PlayTime => "history",
        _ => "game",
    };

    private void PressChanged(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: Scroll(-1); break;
            case PadButton.Down: Scroll(1); break;
            case PadButton.L: Scroll(-FactsShown); break;
            case PadButton.R: Scroll(FactsShown); break;
            case PadButton.B: Back(); break;
        }
    }

    private void Scroll(int by)
    {
        var to = Math.Clamp(_fact + by, 0, Math.Max(0, (_journal?.Facts.Count ?? 0) - FactsShown));
        if (to == _fact) return;
        _fact = to;
        Redraw();
    }

    // ── May it be written ──────────────────────────────────────────────────

    private void PaintAsk(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        if (away is not null) { Slid(a, away(4), () => Draw(a)); return; }
        Keep(a, "ask", (_news, k, _answer), Draw, new SKRect(k - 110, -a.Page.Spare, a.Page.Width + 1, Foot(a)));

        void Draw(ChipArt art)
        {
            var up = Up(art);
            var width = art.Page.Width;
            float L(float y) => k - 10 + Dial.E(y + up);
            var x = L(23) + 18;
            art.Plate(Hung(art, k, 46 + up, 226 + up), new DialPlate(T.Panel, T.Panel, T.Line, 1));
            float P(float y) => k + Dial.E(y + up) + 16;
            art.Say("Allow changes?", P(72), 72 + up, T.Value, size: 32);
            string[] lines = ["PKForge doesn't know this ROM hack.", "Names may be wrong, and saving", "could break the game."];
            for (var i = 0; i < lines.Length; i++) art.Say(lines[i], P(108 + i * 20), 108 + i * 20 + up, T.ColdInk, size: 16);
            Icon(art, "history", P(194) + 12, 194 + up, T.Best);
            art.Say("A restore point is kept before each change.", P(194) + 30, 194.5f + up, T.Best);
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < 2; i++)
                {
                    if (i == _answer != (pass == 1)) continue;
                    var (index, top) = (i, 234 + up + i * 48);
                    Row(art, k, top, top + 44, i == 0 ? "Allow them" : "Stay read-only", null, i == 0 ? "editor" : "padlock", i == _answer, 24);
                    Tap(Hung(art, k, top - 2, top + 46), () => { _answer = index; Answer(); });
                }
            art.Plate([new(L(5), 5 + up, 4), new(width + 20, 5 + up), new(width + 20, 40 + up), new(L(40) + 4, 40 + up, 4)], DialPlate.Gloss, shadow: true);
            Icon(art, "patch", x + 14, 22.5f + up, T.Ink);
            var name = TitleOf(_save);
            var size = DialShapes.SizeFor(name, width - x - 50, 28);
            art.Say(ChipArt.Fit(name, width - x - 50, size), x + 36, 22.5f + up, T.Ink, size: size, shade: Under);
        }
    }

    private void PressAsk(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up or PadButton.Down: _answer = 1 - _answer; Redraw(); break;
            case PadButton.A: Answer(); break;
            case PadButton.B: Back(); break;
        }
    }

    private void Answer()
    {
        if (_answer == 0)
        {
            _model.Allow(_save);
            Follow();
            Tell($"{TitleOf(_save)} can be changed.");
        }
        Back();
    }
}
