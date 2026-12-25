using System.Globalization;
using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// A PKSM-style whole-save hex editor ("Byte manipulation"), game-agnostic by
/// construction: it edits a copy of the live session's Serialize() bytes — the one
/// byte shape every engine (PKHeX-backed, Unbound, Radical Red) produces — and never
/// parses them, so the same screen works on any open save.
///
/// Layout is the classic hex dump: a hex offset gutter on the left,
/// 16 bytes per row, and an ASCII column on the right. The cursor is byte-level
/// (yellow focus), the D-pad walks it, L/R (or a swipe) jump a page, and Y opens a
/// jump-to-offset popup that accepts 0x hex or decimal.
///
/// Safety model: every edit is staged in a local offset→value diff (green bytes,
/// "N bytes changed" in the header, undo-all in Actions). Nothing touches the file
/// until close, when the whole diff commits as ONE write through ISafeSaveWriter —
/// engine validation, a restore point ("Byte manipulation: N bytes"), then the
/// atomic write — followed by MarkWritten + reopen so romhack raw patches go live in
/// every surface. Only byte VALUE changes are possible (no inserts or deletes), so
/// the candidate can never resize the save.
/// </summary>
public sealed partial class HexEditorPage : IPadHandler
{
    private const int Columns = 16;

    private static readonly char[] HexLetters = ['A', 'B', 'C', 'D', 'E', 'F', 'a', 'b', 'c', 'd', 'e', 'f'];

    private readonly TaskCompletionSource<bool> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Grid _host;
    private readonly Grid _overlay;
    private readonly GamepadRouter? _router;
    private readonly BoxBrowserViewModel _viewModel;
    private readonly ISaveEngineSession _session;
    private readonly byte[] _bytes; // the Serialize() truth this editor works on
    private readonly SortedDictionary<int, byte> _edits = []; // offset → staged value
    private readonly SKCanvasView _canvas;
    private readonly Grid _body;
    private readonly View _footer;
    private readonly FingerTracker _finger = new();
    private readonly SecondScreenState? _second;
    private readonly SecondScreenClaim? _claim;
    private HexHits? _hits;
    private int _rows = 12; // refined from the canvas at every paint
    private int _offset; // absolute cursor byte offset

    public static async Task ShowAsync(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession session)
    {
        try
        {
            await new HexEditorPage(host, viewModel, session)._result.Task;
        }
        catch (Exception error)
        {
            viewModel.Status = $"Hex editor closed. {Domain.ErrorText.Plain(error)}";
        }
    }

    private HexEditorPage(Grid host, BoxBrowserViewModel viewModel, ISaveEngineSession session)
    {
        _host = host;
        _viewModel = viewModel;
        _session = session;
        _bytes = session.Serialize().ToArray();
        _router = IPlatformApplication.Current?.Services.GetService<GamepadRouter>();

        _second = IPlatformApplication.Current?.Services.GetService<SecondScreenState>();

        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += PaintGuard.Wrap("HexEditorPage.Paint", Paint);
        _canvas.Touch += TouchGuard.Wrap("HexEditorPage.Touch", Touch);

        // Y has its own plate on the screen (Jump to), so the footer leaves it out.
        var footer = DsChrome.Footer(
            ("A", "Edit", () => OnPadButton(PadButton.A)),
            ("B", "Done", () => _ = CloseAsync()),
            ("X", "Actions", () => _ = ShowActionsAsync()),
            ("LR", "Page", () => OnPadButton(PadButton.R)));
        var body = new Grid { Padding = new Thickness(14, 12, 14, 8), Children = { _canvas } };
        var root = new Grid
        {
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children = { DsChrome.GridBackground(), body, footer },
        };
        Grid.SetRowSpan((View)root.Children[0], 2);
        Grid.SetRow(footer, 1);
        _overlay = root;
        _host.Add(_overlay);
        Grid.SetRowSpan(_overlay, Math.Max(1, _host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, _host.ColumnDefinitions.Count));

        (_body, _footer) = (body, footer);
        _claim = _second?.Routes.OpenOverlay(SecondScreenOwner.Bytes);
        TouchMode.Changed += Restyle;
        if (ByTouch) Restyle();
        RefreshChrome();
        _router?.Push(this);
    }

    private int Across => ByTouch ? TouchColumns : Columns;
    private int PageSize => Math.Max(1, _rows) * Columns;
    private int PageCount => Math.Max(1, (_bytes.Length + PageSize - 1) / PageSize);
    private byte ByteAt(int offset) => _edits.TryGetValue(offset, out var staged) ? staged : _bytes[offset];

    private HexScene Scene => new(_bytes, _edits, _offset, _offset / PageSize * PageSize);

    private void Paint(object? sender, SKPaintSurfaceEventArgs args)
    {
        if (ByTouch) { Board.Paint(args.Surface.Canvas, args.Info, PaintTouch); return; }
        args.Surface.Canvas.Clear(SKColors.Transparent);
        // Rows are known only once painted: a page change re-bases on them.
        var hits = HexPaint.Paint(args.Surface.Canvas, args.Info, Scene);
        var resized = hits.Rows != _rows;
        _hits = hits;
        _rows = hits.Rows;
        if (resized) { RefreshChrome(); return; }
    }

    private void Touch(object? sender, SKTouchEventArgs args)
    {
        if (ByTouch) { Board.Touch(args); return; }
        switch (_finger.Handle(_canvas, args))
        {
            case FingerResult.SwipeLeft or FingerResult.SwipeUp: PageMove(1); return;
            case FingerResult.SwipeRight or FingerResult.SwipeDown: PageMove(-1); return;
            case FingerResult.Tap: break;
            default: return;
        }
        if (_hits is not { } hits) return;
        var at = _finger.Start;
        if (hits.Jump.Contains(at)) { _ = JumpAsync(); return; }
        foreach (var (offset, cell) in hits.Cells)
        {
            if (!cell.Contains(at)) continue;
            _offset = offset;
            RefreshChrome();
            _ = EditByteAsync();
            return;
        }
    }

    public bool OnPadButton(PadButton button)
    {
        if (ByTouch)
        {
            if (_asking || _committing) return true;
            Board.Drop();
            _half = -1;
        }
        switch (button)
        {
            case PadButton.Up: Move(-Across); return true;
            case PadButton.Down: Move(Across); return true;
            case PadButton.Left: Move(-1); return true;
            case PadButton.Right: Move(1); return true;
            case PadButton.L: PageMove(-1); return true;
            case PadButton.R: PageMove(1); return true;
            case PadButton.A: Begin(EditByteAsync); return true;
            case PadButton.B: Begin(CloseAsync); return true;
            case PadButton.X:
            case PadButton.Start: Begin(ShowActionsAsync); return true;
            case PadButton.Select: Begin(JumpAsync); return true;
            default: return true;
        }
    }

    private void Move(int delta)
    {
        var to = Math.Clamp(_offset + delta, 0, _bytes.Length - 1);
        if (to == _offset) _router?.Still();
        _offset = to;
        See();
        RefreshChrome();
    }

    private void PageMove(int delta)
    {
        if (ByTouch) { TurnPage(delta); return; }
        var page = _offset / PageSize;
        var target = Math.Clamp(page + delta, 0, PageCount - 1);
        _offset = Math.Min(target * PageSize + _offset % PageSize, _bytes.Length - 1);
        RefreshChrome();
    }

    // ── Editing ─────────────────────────────────────────────────────────────

    /// <summary>PKSM's hex keypad: two PadMenu passes, high nibble then low nibble.</summary>
    private async Task EditByteAsync()
    {
        var value = ByteAt(_offset);
        var context = $"Current {value:X2} · u8 {value} · s8 {(sbyte)value}";
        var high = await PadMenu.ShowAsync(_host, $"Edit byte 0x{_offset:X}: first digit", context, Keypad());
        if (high is null) return;
        var low = await PadMenu.ShowAsync(_host, $"Edit byte 0x{_offset:X}: second digit", $"{high}_", Keypad());
        if (low is null) return;
        _past.Push((_offset, _edits.TryGetValue(_offset, out var staged) ? staged : null));
        Stage(_offset, (byte)((HexValue(high[0]) << 4) | HexValue(low[0])));
    }

    private static PadOption[] Keypad() =>
        Enumerable.Range(0, 16).Select(i => new PadOption(((uint)i).ToString("X"))).ToArray();

    private static int HexValue(char c) => c <= '9' ? c - '0' : char.ToUpperInvariant(c) - 'A' + 10;

    private void Stage(int offset, byte value)
    {
        // Staging back the original byte un-stages it, so the diff only ever counts
        // real differences and "No changes." stays honest.
        if (value == _bytes[offset]) _edits.Remove(offset);
        else _edits[offset] = value;
        _stamp++;
        RefreshChrome();
    }

    private async Task ShowActionsAsync()
    {
        var undoLabel = $"Undo all changes ({_edits.Count})";
        var options = new List<PadOption> { new("Jump to offset", IconPath: "search", Detail: "Hex (0x) or decimal.") };
        if (_edits.Count > 0)
            options.Add(new PadOption(undoLabel, IconPath: "undo"));
        options.Add(new PadOption("Close", IconPath: "close"));

        var choice = await PadMenu.ShowAsync(_host, "Byte editor", $"{Words.Count(_edits.Count, "byte")} changed.", options.ToArray());
        if (choice == "Jump to offset")
        {
            await JumpAsync();
            return;
        }
        if (choice == undoLabel)
        {
            _edits.Clear();
            _past.Clear();
            _stamp++;
        }
        RefreshChrome();
    }

    /// <summary>Jump to an offset, typed in hex (0x…, or with hex letters) or decimal.</summary>
    private async Task JumpAsync()
    {
        var text = await TextPopup.ShowLineAsync(_host, "Jump to offset", $"0 to 0x{_bytes.Length - 1:X}, in hex (0x…) or decimal",
            $"0x{_offset:X}", "Jump", maxLength: 12);
        if (TryParseOffset(text, _bytes.Length, out var target))
        {
            _offset = target;
            _half = -1;
            See();
            RefreshChrome();
        }
    }

    internal static bool TryParseOffset(string? text, int length, out int offset)
    {
        offset = 0;
        var source = (text ?? "").Trim();
        if (source.Length == 0 || length == 0) return false;

        int? parsed;
        if (source.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            parsed = int.TryParse(source[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var prefixed) ? prefixed : null;
        else if (source.IndexOfAny(HexLetters) >= 0)
            parsed = int.TryParse(source, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bare) ? bare : null;
        else
            parsed = int.TryParse(source, out var decimalValue) ? decimalValue : null;
        if (parsed is not { } value) return false;

        offset = Math.Clamp(value, 0, length - 1);
        return true;
    }

    // ── Close & commit ──────────────────────────────────────────────────────

    private async Task CloseAsync()
    {
        if (_edits.Count > 0)
        {
            var choice = await PadMenu.ShowAsync(_host, "Save byte changes?",
                $"{Words.Count(_edits.Count, "byte")} changed. The format is not checked. Restore points can undo it.",
                "Save changes", "Discard changes", "Keep editing");
            if (choice == "Save changes") { await CommitAsync(); return; }
            if (choice == "Keep editing" || choice is null) return;
        }
        TearDown();
        _result.TrySetResult(false);
    }

    /// <summary>One commit for the whole diff: safe writer (validate → backup → atomic
    /// write), then MarkWritten + reopen so every surface re-parses the patched bytes.</summary>
    private async Task CommitAsync()
    {
        if (_committing) return;
        _committing = true;
        try { await WriteBytesAsync(); }
        finally { _committing = false; }
    }

    private bool _committing;

    private async Task WriteBytesAsync()
    {
        // This commit bypasses RunMutationAsync (the diff goes straight to the writer),
        // so it carries the Hardcore guard itself; the menu entry is hidden as well.
        if (HardcoreMode.Blocks(SaveAction.WriteRawBytes, out var hardcoreStatus))
        {
            _viewModel.Status = hardcoreStatus;
            return;
        }
        var services = IPlatformApplication.Current?.Services;
        var sessions = services?.GetService<ISaveSessionService>();
        var writer = services?.GetService<ISafeSaveWriter>();
        // The writer compares with the bytes last written: a write still on its way would be undone.
        await _viewModel.SettledAsync();
        var current = sessions?.Current;
        if (sessions is null || writer is null || current is null)
        {
            _viewModel.Status = "No save is open. Your changes are still here.";
            return;
        }

        var baseline = _session.Serialize();
        if (!ReferenceEquals(sessions.CurrentSession, _session) || !baseline.Span.SequenceEqual(_bytes))
        {
            _viewModel.Status = "Not written: the save changed since these bytes were read. Close and open them again.";
            return;
        }
        var candidate = _bytes.ToArray();
        foreach (var (offset, value) in _edits)
            candidate[offset] = value;

        if (candidate.Length != baseline.Length)
        {
            _viewModel.Status = "Not written: the save's size changed.";
            return;
        }
        if (candidate.AsSpan().SequenceEqual(baseline.Span))
        {
            _viewModel.Status = "No changes.";
            _edits.Clear();
            TearDown();
            _result.TrySetResult(true);
            return;
        }

        var confirmed = await PadMenu.ConfirmAsync(_host, "Write byte changes?",
            $"{Words.Count(_edits.Count, "byte")}. Restore points can undo it.",
            "Write");
        if (!confirmed) return;

        var loader = LoadingOverlay.Show(_host, "Writing bytes…");
        try
        {
            var described = $"Byte manipulation: {_edits.Count} bytes";
            var receipt = await Task.Run(async () =>
            {
                var written = await writer.WriteAsync(current.Document.DocumentId, current.Snapshot, candidate, described);
                if (!written.Changed) return written;
                sessions.MarkWritten(current.Document.DocumentId, candidate);
                await sessions.OpenAsync(current.Document);
                return written;
            });
            if (receipt.Changed) _viewModel.RefreshFromCurrentSession();
            _viewModel.Status = receipt.Changed
                ? "Saved."
                : "No changes.";
            _edits.Clear();
            TearDown();
            _result.TrySetResult(true);
        }
        catch (SaveChangedOutsideException)
        {
            // These bytes are those of a file that is no more: changed here, they would undo what was played.
            AppLog.Warn("bytes", "Not written: the file changed since it was opened");
            await _viewModel.LoadChangedAsync(_session);
            _edits.Clear();
            TearDown();
            _result.TrySetResult(false);
        }
        catch (Exception error)
        {
            // The write aborted (validation, storage, format refusal): keep the editor
            // open with the staged changes instead of closing as if it worked.
            _viewModel.Status = $"Not written. {Domain.ErrorText.Plain(error)}";
        }
        finally
        {
            loader.Close();
        }
    }

    private void TearDown()
    {
        TouchMode.Changed -= Restyle;
        _board?.Free();
        _router?.Remove(this);
        _host.Remove(_overlay);
        _claim?.Release();
        if (_second is not null) _second.BytesLower = null;
    }

    private void RefreshChrome()
    {
        _canvas.InvalidateSurface();
        if (_second is null) return;
        var scene = Scene;
        _second.BytesLower = (c, r) => HexPaint.PaintLower(c, r, scene);
    }
}
