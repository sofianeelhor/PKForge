using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// The legality report for two thumbs: what can be mended under the left one, what each mend changes in the middle, from red
/// to green, and one plate that does it. Nothing is written before that plate, and only what is on the page then.
/// </summary>
internal sealed class LegalityWindow : DialWindow
{
    private readonly ISaveEngineSession _session;
    private readonly int _box, _slot;
    // One mend asked for by a page of the editor: it is shown alone, and the window closes once it is done.
    private readonly bool _alone;
    private readonly Dictionary<LegalityFix, LegalityFixPreview> _previews = [];
    private LegalityFixReport? _report;
    private LegalityFix? _fix;
    private bool _all;
    private EntityDetail? _who;

    private TouchWheel? _wheel;
    private TouchList? _rows;
    private object? _painted;

    /// <summary>The whole report; true when something was mended.</summary>
    public static async Task<bool> ShowAsync(Grid host, ISaveEngineSession session, int box, int slot)
    {
        var window = new LegalityWindow(host, session, box, slot, null);
        window.Run(window.ReadAsync);
        return await window.Completion;
    }

    /// <summary>One mend, already worked out; true when it was done.</summary>
    public static Task<bool> OfferAsync(Grid host, ISaveEngineSession session, LegalityFixPreview preview) =>
        new LegalityWindow(host, session, preview.Box, preview.Slot, preview).Completion;

    private LegalityWindow(Grid host, ISaveEngineSession session, int box, int slot, LegalityFixPreview? alone) : base(host, IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>())
    {
        (_session, _box, _slot, _alone) = (session, box, slot, alone is not null);
        if (alone is not null) (_fix, _previews[alone.Fix]) = (alone.Fix, alone);
        Identify();
        Open();
    }

    private void Identify()
    {
        try { _who = _session.ReadEntity(_box, _slot); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { _who = null; }
    }

    protected override IReadOnlyList<(string Name, string Icon)> Pages => [(_alone && Preview is { } p ? p.Title : "Legality report", "art_legality")];

    private LegalityFixPreview? Preview => _fix is { } fix ? _previews.GetValueOrDefault(fix) : null;

    /// <summary>What the left wheel has: every safe mend at once, then one for each thing that is wrong.</summary>
    private List<(string Word, LegalityFix Fix)> Mends
    {
        get
        {
            if (_alone || _report is not { Valid: false, Fixes: { Count: > 0 } fixes } report) return [];
            List<(string, LegalityFix)> mends = [("Fix all safe", LegalityFix.AllSafe)];
            mends.AddRange(fixes.Select(f => (report.Groups.First(g => !g.Valid && g.Fix == f).Title, f)));
            return mends;
        }
    }

    private async Task ReadAsync()
    {
        _report = await Task.Run(() => LegalityAssistUi.Assist.GetReport(_session, _box, _slot));
        _previews.Clear();
        var mends = Mends;
        if (_fix is not { } fix || mends.All(m => m.Fix != fix)) _fix = mends.Count > 0 ? mends[0].Fix : null;
        // The report itself when there is nothing to choose.
        _all = _fix is null;
        await WorkOutAsync();
    }

    private async Task WorkOutAsync()
    {
        if (_fix is not { } fix || _previews.ContainsKey(fix)) return;
        _previews[fix] = await Task.Run(() => LegalityAssistUi.Assist.Preview(_session, _box, _slot, fix));
    }

    private Task ChooseAsync(LegalityFix fix)
    {
        (_fix, _all) = (fix, false);
        return WorkOutAsync();
    }

    private async Task ApplyAsync()
    {
        if (Preview is not { Available: true } preview || _all) return;
        var outcome = LegalityAssistUi.Assist.Apply(_session, preview);
        if (!outcome.Success)
        {
            await EditorMenu.ShowAsync(_host, preview.Title, outcome.Message, "OK");
            if (!_alone) await ReadAsync();
            return;
        }
        Changed = true;
        if (_alone) { Close(true); return; }
        Identify();
        await ReadAsync();
    }

    protected override void Lay()
    {
        var mends = Mends;
        if (_all && _report is { } report)
            Many("g", report.Groups.Count, 1, 44, Foot, 40, i => (Cell("", EditKind.Line) with { Value = report.Groups[i].Title }, new Stop(null, report.Groups[i].Title)));
        else if (mends.Count > 0)
            Many("m", mends.Count, 1, 44, Foot, 40, i => (Cell("", EditKind.Line) with { Value = mends[i].Word, On = mends[i].Fix == _fix }, new Stop(() => ChooseAsync(mends[i].Fix), mends[i].Word, Verb: "Choose")));
        else _empty = _alone || _report is not null ? "" : "Checking…";
        if (!_all && Preview is { Available: true } preview) Do(preview.Safe ? "Apply" : "Apply anyway", "px_fix", ApplyAsync, "+", preview.Safe ? "Apply" : "Anyway");
        if (mends.Count > 0) Do("All checks", "art_legality", TurnChecksAsync, "Y");
    }

    protected override int MainDeed => _deeds.FindIndex(d => d.Shown.Pad == "+");

    protected override IReadOnlyList<TouchSlice> Slices() => [];

    protected override EditScene Dress(EditScene scene) => scene with
    {
        Look = _who?.Look, Types = _who?.Types ?? [],
        Name = _who is { } who ? who.Nickname is { Length: > 0 } nick ? nick : who.SpeciesName : "",
        Legal = _alone ? Preview?.ValidBefore : _report is { Supported: true } r ? r.Valid : null, Pending = !_alone && _report is null,
        Facts = [.. _who is { Level: > 0 } at ? [("Level", $"{at.Level}")] : Array.Empty<(string, string)>(), .. _report is { Encounter.Length: > 0 } e ? [("Matched", e.Encounter)] : Array.Empty<(string, string)>()],
        Told = _all || Preview is not { } p ? "" : p.Outcome, More = "", Refused = !_all && Preview is { Safe: false },
    };

    protected override bool Explains => Mends.Count > 0;

    // The verdict is what the checks say.
    protected override void OnHit(DialHit hit)
    {
        if (hit.Kind == "legal" && Mends.Count > 0) Run(TurnChecksAsync);
    }

    private Task TurnChecksAsync()
    {
        _all = !_all;
        return _all ? Task.CompletedTask : WorkOutAsync();
    }

    protected override void Closing() => _rows?.Free();

    // ── For two thumbs ─────────────────────────────────────────────────────

    protected override TouchPlan PlanTouch(TouchPage p)
    {
        var wheel = Mends.Count > 0;
        return new(wheel, false, wheel ? p.Left + 2 : 44, p.Right + 62, p.Card + 60, p.Top, p.Foot);
    }

    protected override void TouchLeft(TouchArt a, EditScene s)
    {
        var mends = Mends;
        if (mends.Count == 0) return;
        (_wheel ??= new("mends", false)).Paint(a, [.. mends.Select((m, i) => new TouchSlice(m.Word, m.Fix == LegalityFix.AllSafe ? "art_legality" : "art_illegal",
            () => Safely(() => { if (_all || _fix != m.Fix) Run(() => ChooseAsync(m.Fix)); }), !_all && m.Fix == _fix ? TouchLook.Lit : TouchLook.Cold) { Hot = ByPad && At("m") == i })], "mends");
    }

    protected override void TouchTop(TouchArt a, EditScene s)
    {
        var x = Parts.LeftWheel ? 112f : 66f;
        var right = Parts.Card + a.P.E(4) - 5;
        if (Mends.Count > 0)
        {
            a.Button(ToolPieces.Strip(right - 126, right), "All checks", null, () => Safely(() => Run(TurnChecksAsync)), _all ? TouchLook.Lit : TouchLook.Cold, 24, scale: 1);
            right -= 134;
        }
        a.Title(s.Pages[0].Name, x, right - x);
    }

    protected override void TouchMiddle(TouchArt a, EditScene s)
    {
        if (_all && _report is { } report) { PaintChecks(a, report); return; }
        if (Preview is not { } preview)
        {
            if (_report is null && !_alone) a.A.Text("Checking…", Parts.Left + 24, a.P.Cy, DialTone.Current.Value, shade: DialTone.Current.Shade);
            return;
        }
        if (!preview.Available || preview.Changes.Count == 0)
        {
            var y = a.P.Cy;
            foreach (var line in TouchArt.Words(preview.Available ? "Nothing to change." : preview.Outcome, Parts.Right - Parts.Left - 60, 5)) { a.A.Text(line, Parts.Left + 24, y, DialTone.Current.Value, shade: DialTone.Current.Shade); y += 16; }
            return;
        }
        PaintChanges(a, preview);
    }

    /// <summary>The checks that a change answers, by the field it is about.</summary>
    private static LegalityFix FixOf(string field) => field switch
    {
        "Ball" => LegalityFix.Ball,
        "IVs" => LegalityFix.IVs,
        "EVs" => LegalityFix.EffortValues,
        _ when field.StartsWith("Move", StringComparison.Ordinal) || field == "Tech records" => LegalityFix.CurrentMoves,
        _ when field.StartsWith("Relearn", StringComparison.Ordinal) => LegalityFix.RelearnMoves,
        _ when field.StartsWith("Egg", StringComparison.Ordinal) => LegalityFix.EggLocation,
        _ when field.Contains("memory", StringComparison.OrdinalIgnoreCase) || field.Contains("andl", StringComparison.Ordinal) => LegalityFix.Memories,
        _ => LegalityFix.MetInfo,
    };

    /// <summary>Why a field is changed: what the report says of it, once, on the first of the fields it is about.</summary>
    private string Why(IReadOnlyList<FieldChange> changes, int i)
    {
        var fix = FixOf(changes[i].Field);
        var wrong = _report?.Groups.FirstOrDefault(g => !g.Valid && g.Fix == fix)?.Lines.Where(l => l.Severity == CheckSeverity.Invalid).Select(l => l.Text).ToList() ?? [];
        // A move's own line, without the move's name: it stands over it.
        if (wrong.Find(l => l.StartsWith(changes[i].Field + " ", StringComparison.Ordinal)) is { } own) return own[(own.LastIndexOf(": ", StringComparison.Ordinal) is > 0 and var colon ? colon + 2 : 0)..];
        for (var j = 0; j < i; j++) if (FixOf(changes[j].Field) == fix) return "";
        return wrong.Find(l => !l.StartsWith("Move ", StringComparison.Ordinal) && !l.StartsWith("Relearn ", StringComparison.Ordinal)) ?? "";
    }

    private void PaintChanges(TouchArt a, LegalityFixPreview preview)
    {
        var (top, bottom) = (Parts.Top, a.P.Height);
        var count = preview.Changes.Count;
        // Few of them share the height; many turn under the finger.
        var wide = (Parts.Right - TouchList.ThumbRoom - Parts.Left) * 0.51f - 26;
        var least = Enumerable.Range(0, count).Any(i => TouchArt.Words(Why(preview.Changes, i), wide, 3).Count > 1) ? 92 : 78;
        var pitch = MathF.Max(least, MathF.Min(107, (bottom - 3 - top) / count));
        var rows = new TouchRows(Parts.Left, Parts.Right, top, bottom, count, pitch, i => (preview, i), (b, i, y) => PaintChange(b, preview.Changes, i, y, y + pitch - TouchPage.Gap, count * pitch > bottom - top + 1)) { Tail = 0 };
        Turned(preview);
        (_rows ??= new(_host.Dispatcher)).Paint(a, rows);
    }

    private void Turned(object shown)
    {
        _rows ??= new(_host.Dispatcher);
        if (!ReferenceEquals(_painted, shown)) _rows.Set(0);
        _painted = shown;
    }

    private void PaintChange(TouchArt a, IReadOnlyList<FieldChange> changes, int i, float y, float bottom, bool scrolls)
    {
        var (p, t, change) = (a.P, DialTone.Current, changes[i]);
        var right = Parts.Right - (scrolls ? TouchList.ThumbRoom : 0);
        var cut = Parts.Left + (right - Parts.Left) * 0.51f;
        a.A.Plate(TouchPage.Band(v => Parts.Left + p.E(v), v => cut + p.E(v), y, bottom, 0), ToolPieces.Hurt);
        a.A.Plate(TouchPage.Band(v => cut + p.E(v), v => right + p.E(v), y, bottom, 0), ToolPieces.Heal);
        a.A.Plate(TouchPage.Band(v => cut - 1 + p.E(v), v => cut + 1 + p.E(v), y, bottom, 0), DialPlate.Flat(t.Rim));
        var why = Why(changes, i);
        var head = y + (bottom - y < 90 ? 11 : 15);
        a.A.Text(change.Field, Parts.Left + 14 + p.E(head), head, t.Rim, shade: t.Shade);
        var m = y + MathF.Min(47, (bottom - y) * 0.47f);
        var (before, after) = (change.Before.Split('/'), change.After.Split('/'));
        if (change.Field is "IVs" or "EVs" && before.Length == 6 && after.Length == 6)
        {
            m = head + (bottom - y < 90 ? 27 : 33);
            Six(a, before, after, Parts.Left + 14, (cut - Parts.Left - 24) / 3, m, TouchArt.DangerInk);
            Six(a, after, before, cut + 18, (right - cut - 20) / 3, m, TouchArt.FineInk);
        }
        else
        {
            Value(change.Before == "(none)" ? "Empty" : change.Before, Parts.Left + 14, cut - 12);
            Value(change.After == "(none)" ? "Empty" : change.After, cut + 18, right - 6);
        }
        ToolPieces.Turns(a, cut + p.E(m), m);
        var line = m + (bottom - y < 90 ? 24 : 27);
        foreach (var words in TouchArt.Words(why, cut - Parts.Left - 26, bottom - line < 20 ? 1 : 2)) { a.A.Text(words, Parts.Left + 14 + p.E(line), line, TouchArt.DangerInk); line += 14; }

        void Value(string value, float from, float to)
        {
            var (word, size) = TouchArt.Sized(value, to - from);
            a.A.Text(word, from + p.E(m), m, t.Rim, size, shade: t.Shade);
        }
    }

    // Six numbers in two rows of three; those that change stand out.
    private static void Six(TouchArt a, string[] numbers, string[] others, float from, float wide, float m, SKColor ink)
    {
        for (var i = 0; i < 6; i++)
        {
            var y = m + (i / 3 - 0.5f) * 19;
            var x = from + a.P.E(y) + i % 3 * wide;
            a.A.Text(CheckWindow.StatWords[i], x, y, ink);
            a.A.Text(numbers[i], x + wide - 7, y, numbers[i] == others[i] ? ink : DialTone.Current.Rim, align: SKTextAlign.Right, shade: DialTone.Current.Shade);
        }
    }

    /// <summary>Every check, whole: what is wrong first, as the report has them.</summary>
    private void PaintChecks(TouchArt a, LegalityFixReport report)
    {
        var (top, bottom) = (Parts.Top, a.P.Height);
        var wide = Parts.Right - Parts.Left - TouchList.ThumbRoom - 48;
        var words = report.Groups.Select(g => g.Lines.SelectMany(l => TouchArt.Words(Plain(l.Text), wide, 4)).ToList()).ToList();
        var edges = new List<float> { 0 };
        foreach (var lines in words) edges.Add(edges[^1] + MathF.Max(LeastCheck, 24 + lines.Count * 15) + TouchPage.Gap);
        var scrolls = edges[^1] > bottom - top;
        var rows = new TouchRows(Parts.Left, Parts.Right, top, bottom, report.Groups.Count, 1, i => (report, i), (b, i, y) =>
        {
            var (p, t, group) = (b.P, DialTone.Current, report.Groups[i]);
            var end = y + edges[i + 1] - edges[i] - TouchPage.Gap;
            var ink = group.Severity switch { CheckSeverity.Invalid => TouchArt.DangerInk, CheckSeverity.Fishy => t.Value, _ => TouchArt.FineInk };
            var right = Parts.Right - (scrolls ? TouchList.ThumbRoom : 0);
            b.A.Plate(TouchPage.Band(v => Parts.Left + p.E(v), v => right + p.E(v), y, end, 0), group.Severity == CheckSeverity.Invalid ? ToolPieces.Hurt : DialPlate.Flat(t.Dark));
            SaveDial.Icon(b.A, group.Severity switch { CheckSeverity.Invalid => "art_illegal", CheckSeverity.Fishy => "px_show", _ => "art_legal" }, Parts.Left + 20 + p.E(y + 14), y + 14, ink, 1);
            b.A.Text(group.Title, Parts.Left + 36 + p.E(y + 14), y + 14, t.Rim, shade: t.Shade);
            var m = y + 31;
            foreach (var line in words[i]) { b.A.Text(line, Parts.Left + 36 + p.E(m), m, group.Severity == CheckSeverity.Invalid ? TouchArt.DangerInk : t.Value); m += 15; }
        }) { Edges = edges };
        Turned(report);
        _rows!.Paint(a, rows);
    }

    // A move nobody chose has no name to give.
    private static string Plain(string line) => line.Replace(" ((none)): Empty Move.", ": empty", StringComparison.Ordinal);

    private const float LeastCheck = 42;
}
