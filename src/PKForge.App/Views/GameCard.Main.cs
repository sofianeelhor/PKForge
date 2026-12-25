using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the card opens on: who plays, how far, and what can be set.</summary>
internal sealed partial class GameCard
{
    private const int OpenRow = 0, PointsRow = 1, SavesRow = 2, GameRow = 3, NameRow = 4, LookRow = 5, HomeRow = 6, LockRow = 7;

    private int _row;

    private IReadOnlyList<(string, string)> MainKeys()
    {
        var verb = _row switch { OpenRow => "Open", HomeRow or LockRow => "Change", _ => "Choose" };
        return Doors() is null ? [("A", verb), ("Y", "Snapshot"), ("X", "Actions"), ("B", "Back")]
            : [("A", verb), ("Y", "Snapshot"), ("X", "Actions"), ("LR", "Game"), ("B", "Back")];
    }

    private (string, string, bool) MainTold() =>
        _unread && _model.Picker.IsBusy is false && _model.Find(_save.DocumentId) is null ? (_save.FileName, "PKForge can't find this file.", true)
        // A long name takes the place of what follows it.
        : ChipArt.Measure(_save.FileName) > 170 ? (_save.FileName, "", false)
        : (_save.FileName, _save.IsCopy ? "Backup copy" : ViewModels.SaveDescriptions.EmulatorName(_save.Emulator), false);

    // ── Painting ───────────────────────────────────────────────────────────

    private void PaintMain(ChipArt a, Func<int, float>? away)
    {
        var k = Rim;
        var width = a.Page.Width;
        if (away is not null || Playing("pile"))
        {
            // On the move every plate is its own.
            float By(int i) => away?.Invoke(i) ?? 0;
            Slid(a, By(2), () => PaintFacts(a, k));
            for (var i = 0; i < 8; i++) if (i != _row) { var row = i; Slid(a, By(Math.Min(i, 6)), () => PaintRow(a, k, row, false)); }
            Slid(a, By(Math.Min(_row, 6)), () => PaintRow(a, k, _row, true));
            Slid(a, By(2), () => PaintHead(a, k, TitleOf(_save), true));
            return;
        }
        Keep(a, "main", (_news, k), art =>
        {
            PaintFacts(art, k);
            for (var i = 0; i < 8; i++) PaintRow(art, k, i, false);
        }, new SKRect(k - 110, -a.Page.Spare, width + 1, Foot(a)));
        PaintRow(a, k, _row, true);
        Keep(a, "head", (_news, k), art => PaintHead(art, k, TitleOf(_save), true), new SKRect(k - 90, -a.Page.Spare, width + 1, 46 + Up(a)));
        Tap(new SKRect(0, -a.Page.Spare, k - 30, Foot(a)), () => Choose(PointsRow));
    }

    /// <summary>Who plays it and how far: a dark plate on the rim.</summary>
    private void PaintFacts(ChipArt a, float k)
    {
        var up = Up(a);
        var (top, bottom) = (43 + up, 102 + up);
        a.Plate(Hung(a, k, top, bottom), DialPlate.Rest);
        var right = a.Page.Width - 12;
        var x = k + Dial.E(54 + up) + 12;
        var time = _reading is { Now.PlayMinutes: { } minutes } ? $"{minutes / 60}:{minutes % 60:00}" : _reading is null && _save.PlayTime is { } told ? Short(told) : "";
        if (time.Length > 0) a.Say(time, right, 55 + up, T.Value, SKTextAlign.Right, 20);
        var until = right - (time.Length > 0 ? ChipArt.Measure(time, 20) + 14 : 0);
        var badges = _reading?.Badges.Where(badge => BadgeArt.Has(BadgeArt.KeyOf(badge.Region, badge.Name))).ToList() ?? [];
        var who = _reading?.Insight.Trainer is { Length: > 0 } read ? read : _save.TrainerName is { Length: > 0 } scanned ? scanned : _save.FileName;
        // Sixteen badges are drawn smaller; a long name gives way before they do.
        var small = badges.Count > 8;
        var pace = small ? 12 : 18f;
        var need = badges.Count == 0 ? 0 : badges.Count * pace + 14;
        var size = DialShapes.SizeFor(who, until - x - need, 20);
        who = ChipArt.Fit(who, until - x - need, size);
        a.Say(who, x, 55 + up, T.Value, size: size);
        var at = x + ChipArt.Measure(who, size) + 20;
        for (var i = 0; i < badges.Count; i++) Badge(a, badges[i], at + i * pace, 54.5f + up, small ? 2 : 3);

        if (_unread && _reading is null)
        {
            a.Say("The rest of this file can't be read.", k + Dial.E(82 + up) + 14, 82 + up, DialShapes.BadInk);
            return;
        }
        Spaced(a, FactsOf(), k + Dial.E(80 + up) + 4, a.Page.Width - 6, 75 + up);
    }

    /// <summary>"41:32:10" as "41:32": the seconds come and go with the reading otherwise.</summary>
    private static string Short(string time) => time.Split(':') is [var hours, var minutes, _] ? $"{hours}:{minutes}" : time;

    private List<(string Label, string Value)> FactsOf()
    {
        string N(long value) => value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        if (_reading is not { } r) return [("Pokémon", ""), ("Shiny", ""), ("Eggs", ""), ("Caught", ""), ("Seen", ""), ("Money", "")];
        var facts = new List<(string, string)> { ("Pokémon", N(r.Now.Pokemon)) };
        // The first games have neither eggs nor shiny Pokémon of their own.
        if (_save.Generation > 1 || r.Insight.Shiny > 0) facts.Add(("Shiny", N(r.Insight.Shiny)));
        if (_save.Generation > 1 || r.Insight.Eggs > 0) facts.Add(("Eggs", N(r.Insight.Eggs)));
        if (r.Insight.DexTotal > 0) { facts.Add(("Caught", N(r.Insight.DexCaught))); facts.Add(("Seen", N(r.Insight.DexSeen))); }
        if (r.Insight.Money > 0) facts.Add(("Money", N(r.Insight.Money)));
        return facts;
    }

    /// <summary>Labels over values, evenly spread between two edges.</summary>
    private static void Spaced(ChipArt a, IReadOnlyList<(string Label, string Value)> facts, float from, float to, float y, bool ends = false)
    {
        float[] wide = [.. facts.Select(f => MathF.Max(ChipArt.Measure(f.Label), ChipArt.Measure(f.Value, 16)))];
        var gap = (to - from - wide.Sum()) / MathF.Max(1, ends ? facts.Count - 1 : facts.Count);
        var x = ends ? from : from + gap / 2;
        for (var i = 0; i < facts.Count; i++)
        {
            a.Say(facts[i].Label, x + wide[i] / 2, y, Label, SKTextAlign.Center);
            if (facts[i].Value.Length > 0) a.Say(facts[i].Value, x + wide[i] / 2, y + 15, T.Value, SKTextAlign.Center, 16);
            x += wide[i] + gap;
        }
    }

    /// <summary>A gym badge, or its place while it is still to win.</summary>
    private static void Badge(ChipArt a, TrainerBadge badge, float x, float y, int step)
    {
        if (BadgeArt.Image(BadgeArt.KeyOf(badge.Region, badge.Name)) is not { } image) return;
        using var missing = badge.Obtained ? null : new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(Mix(T.Line, T.Panel, .2f), SKBlendMode.SrcIn) };
        a.Picture(image, new SKRectI(0, 0, 16, 16), x, y, step, standing: false, missing);
    }

    private (float Top, float Bottom) Span(ChipArt a, int row)
    {
        var top = 105 + Up(a);
        if (row == OpenRow) return (top, top + 35);
        var h = (Foot(a) - 2 - top - 35 - 3) / 6;
        var y = top + 38 + (Math.Min(row, HomeRow) - 1) * h;
        return (y, y + h - 3);
    }

    private void PaintRow(ChipArt a, float k, int row, bool on)
    {
        var (top, bottom) = Span(a, row);
        var (y, right) = ((top + bottom) / 2, a.Page.Width - 14);
        // The chosen one comes out over the blades.
        var come = on ? DialShapes.Settle(At("pick")) : 0;
        if (row >= HomeRow) { PaintHalf(a, k, row, on, top, bottom, 12 * come); return; }
        var (word, value, icon) = row switch
        {
            OpenRow => ("Open", SavedAt(), "game"),
            PointsRow => ("Restore points", _shelf is null ? "" : _shelf.Points.Count == 0 ? "None yet" : _shelf.Points.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), "history"),
            SavesRow => ("Saves of this game", _ofGame.Count > 1 ? "" : Files.Count > 1 ? Numeral(Files.Count) : "Only this one", "export"),
            GameRow => ("Which game", GameValue(), "search"),
            NameRow => ("Name", _save.Identity?.IsRenamed == true ? "Set by you" : "The game's own", "rename"),
            _ => ("Look", "", "palette"),
        };
        Row(a, k, top, bottom, word, value, icon, on, row == OpenRow ? 24 : 16, (row == OpenRow ? 16 : 12) * come);
        if (row == SavesRow && _ofGame.Count > 1) Leads(a, a.Page.Width - 8, y, on);
        if (row == LookRow)
        {
            Worn(a, _save, 20, right - 12, y, 1.5f);
            CardPictures.Logo(Game, 40, 24, Arrived, out _)?.Middle(a, right - 50, y);
        }
        var chosen = row;
        Tap(Hung(a, k, top - 1.5f, bottom + 1.5f), () => Choose(chosen));
    }

    /// <summary>Who leads each of the game's saves, this one's first.</summary>
    private void Leads(ChipArt a, float right, float y, bool on)
    {
        var leads = _ofGame.Where(group => group.Lead.Save.Lead is not null).Select(group => group.Lead.Save.Lead!.Value).ToList();
        var shown = Math.Min(leads.Count, _ofGame.Count > 4 ? 3 : 4);
        if (_ofGame.Count > shown)
        {
            var more = shown == 0 ? _ofGame.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"+{_ofGame.Count - shown}";
            a.Say(more, right - 6, y, on ? T.Ink : T.Best, SKTextAlign.Right, 16);
            right -= ChipArt.Measure(more, 16) + 12;
        }
        for (var i = shown - 1; i >= 0; i--)
        {
            if (Small(leads[i]) is not { } body) { right -= 32; continue; }
            var step = body.Step(34, 28, 3);
            var w = body.Drawn.Width * step / 3;
            a.Body(body, new SKPoint(right - w / 2, y), step, standing: false);
            right -= w + 5;
        }
    }

    /// <summary>Two short settings share one row; a leaning cut parts them.</summary>
    private void PaintHalf(ChipArt a, float k, int row, bool on, float top, float bottom, float come)
    {
        var (y, slant) = ((top + bottom) / 2, (bottom - top) * .28f);
        var width = a.Page.Width;
        var cut = ChipArt.Round((k + Dial.E(y) + width) / 2 - 9);
        var home = row == HomeRow;
        var left = home ? k - come + Dial.E(y) : cut + 3 - come + slant / 2;
        DialPoint[] shape = home
            ? [new(k - come + Dial.E(bottom), bottom, 4), new(k - come + Dial.E(y), y), new(k - come + Dial.E(top), top, 4), new(cut, top, 4), new(cut + slant, bottom, 4)]
            : [new(cut + 3 - come + slant, bottom, 4), new(cut + 3 - come, top, 4), new(width + 20, top), new(width + 20, bottom)];
        a.Plate(shape, on ? DialPlate.Gloss : DialPlate.Cold, shadow: on);
        Icon(a, home ? "show" : "padlock", left + 23, y, on ? T.Ink : Idle);
        a.Say(home ? "On Home" : "Read-only", left + 40, y, on ? T.Ink : T.ColdInk, size: 16, shade: on ? Under : null);
        var access = Access;
        Switch(a, (home ? cut + slant / 2 : width - 4) - 52, y, home ? _save.Identity?.IsHidden != true : access.Kind != SaveAccessKind.Open, !home && access.ForGood);
        Tap(shape, () => Choose(row));
    }

    private SaveAccess Access => _model.AccessOf(_save, _reading);

    private string SavedAt() => ViewModels.GameCardModel.WrittenAt(_save, _shelf?.Points ?? []) is { } at ? $"Saved {RestorePoints.When(at, DateTimeOffset.Now)}" : "";

    private string GameValue()
    {
        if (_model.GuessOf(_save) is not { } guess) return "Read from the save";
        if (Choices().Count <= 1) return "Recognized";
        if (_save.Identity?.GameChoiceId is not null) return "Set by you";
        return SaveIdentityRules.NeedsEditionChoice(guess, null) ? SaveIdentityRules.EditionQuestion(guess) : "Read from the save";
    }

    // ── Keys ───────────────────────────────────────────────────────────────

    private void PressMain(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: Pick(_row >= HomeRow ? LookRow : _row == 0 ? HomeRow : _row - 1); break;
            case PadButton.Down: Pick(_row >= HomeRow ? 0 : _row + 1); break;
            case PadButton.Left when _row == LockRow: Pick(HomeRow); break;
            case PadButton.Right when _row == HomeRow: Pick(LockRow); break;
            case PadButton.A: Choose(_row); break;
            case PadButton.X: OpenActions(); break;
            case PadButton.Y: Run(SnapshotAsync); break;
            case PadButton.L: Door(-1); break;
            case PadButton.R: Door(1); break;
            case PadButton.B: Back(); break;
        }
    }

    private void Pick(int row)
    {
        if (row == _row) return;
        _row = row;
        Play("pick", 0.14f);
        Redraw();
    }

    private void Choose(int row)
    {
        Pick(row);
        switch (row)
        {
            case OpenRow: OpenSave(_save); break;
            case PointsRow when _shelf is null: break;
            case PointsRow when _shelf.Points.Count == 0: Tell("PKForge keeps one before every change it makes to a save."); break;
            case PointsRow: OpenPoints(); break;
            case SavesRow when _ofGame.Count > 1: OpenSaves(); break;
            case SavesRow when Files.Count > 1: OpenVersions([.. Files.Where(file => file.DocumentId != _save.DocumentId)]); break;
            case SavesRow: Tell("This game has no other save."); break;
            case GameRow when Choices() is { Count: <= 1 }: Tell($"PKForge recognized {Plain(_save.Identity?.GameLabel ?? _save.GameLabel)}."); break;
            case GameRow: OpenWhich(); break;
            case NameRow: OpenName(); break;
            case LookRow: OpenLook(); break;
            case HomeRow: Run(OnHomeAsync); break;
            default: Lock(); break;
        }
    }

    /// <summary>Leaves with a save to open. Home waits for a scan under way itself; anything else would open nothing.</summary>
    private void OpenSave(DetectedSave save)
    {
        if (_model.Picker is { IsBusy: true, IsScanning: false } && !_model.Picker.ReleaseIfStuck())
        {
            Tell($"PKForge is busy with {_model.Picker.BusyWith}.");
            return;
        }
        Leave(new GameCardEnd(save, _path[0].Id));
    }

    private async Task OnHomeAsync()
    {
        await _model.SetOnShelfAsync(_save, _save.Identity?.IsHidden == true);
        Follow();
    }

    /// <summary>Read only on or off, by what keeps the save from changes now.</summary>
    private void Lock()
    {
        switch (Access)
        {
            case { Kind: SaveAccessKind.NoEngine }: Tell("PKForge has no editor for this ROM hack."); return;
            case { Kind: SaveAccessKind.Corrupting, Reason: var why }: Tell(why ?? "A change would break this save.", NoticeTone.Problem); return;
            case { Kind: SaveAccessKind.SuspectedHack }: _answer = 1; Go(GameCardFace.Ask); return;
            case { Kind: SaveAccessKind.Locked }:
                _model.Tell(_save, said => said with { Locked = false });
                Follow();
                // The player's own lock was over the other one.
                if (Access.Kind == SaveAccessKind.SuspectedHack) { _answer = 1; Go(GameCardFace.Ask); }
                else Tell($"{TitleOf(_save)} can be changed again.");
                return;
            default:
                // A suspected hack is only open because the player said yes to it: that yes is taken back.
                if (_reading?.Risk is { Kind: LayoutRiskKind.SuspectedHack }) _model.Withdraw(_save);
                else _model.Tell(_save, said => said with { Locked = true });
                Follow();
                Tell($"{TitleOf(_save)} can't be changed now.");
                return;
        }
    }

    private async Task SnapshotAsync()
    {
        var name = await TextPopup.ShowLineAsync(Host, $"Snapshot of {TitleOf(_save)}", "A name, like: before the League", "", maxLength: 32);
        if (name is null || _model.Library.RowOf(_save.DocumentId) is not { } row) return;
        await _model.Library.SnapshotAsync(row, name);
        _shelf = await _model.PointsOfAsync(_save);
        Follow();
    }
}
