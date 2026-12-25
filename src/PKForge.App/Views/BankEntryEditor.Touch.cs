using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

public static partial class BankEntryEditor
{
    // The editor for two thumbs: its pages at the left, what is done to the Pokémon at the right, Undo and Save under them.
    private sealed partial class SummaryWindow
    {
        private readonly List<(byte[] Data, string? Format, bool Dirty)> _past = [];
        private readonly List<IDisposable> _spent = [];
        private TouchBoard? _board;
        private SlantList? _ribbons;
        private int _made;
        private bool _byPad, _wentBack;
        private (int Page, string Cursor) _revealed = (-1, "");

        private TouchBoard Board => _board ??= new TouchBoard(_canvas, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface))
        {
            Busy = () => _busy || _closed,
            Swiped = way => TurnPage(_page + way),
        };

        private void OnStyleChanged()
        {
            _finger.Drop();
            _ribbonPull = 0;
            _board?.Drop();
            _ribbons?.Stop();
            _hits = null;
            _canvas.InvalidateSurface();
        }

        private void FreeTouch()
        {
            TouchMode.Changed -= OnStyleChanged;
            _board?.Free();
            _ribbons?.Free();
            foreach (var session in _spent) session.Dispose();
            _spent.Clear();
        }

        // ── Undo ─────────────────────────────────────────────────────────────

        /// <summary>The Pokémon as it is, as Save would write it. Null when the format can't say.</summary>
        private (byte[] Data, string? Format, bool Dirty)? Taken()
        {
            try { var now = _session.ExportSlot(0, 0); return (now.Data, now.Format, _dirty); }
            catch (Exception error) { AppLog.Warn("editor", $"No step back: {error.Message}"); return null; }
        }

        /// <summary>What a command changed is one step back.</summary>
        private void Remember(ref (byte[] Data, string? Format, bool Dirty)? before)
        {
            if (before is not { } was) return;
            before = null;
            // A step back is not one more change.
            if (_wentBack) { _wentBack = false; return; }
            if (Taken() is { } now && !now.Data.AsSpan().SequenceEqual(was.Data)) _past.Add(was);
        }

        /// <summary>The last change goes; the Pokémon is opened again as it was before it.</summary>
        private Task UndoAsync()
        {
            if (_past.Count == 0) return Task.CompletedTask;
            var was = _past[^1];
            var back = _engine.OpenEntitySession(was.Data, _entry.Info.Nickname, was.Format) ?? throw new InvalidOperationException("It can't be read again.");
            // Not the same to the last byte: what is here stays.
            if (!back.ExportSlot(0, 0).Data.AsSpan().SequenceEqual(was.Data)) { back.Dispose(); throw new InvalidOperationException("This format can't go back."); }
            _past.RemoveAt(_past.Count - 1);
            // A check may still be reading the one it leaves.
            _spent.Add(back);
            (_session, _dirty, _wentBack) = (back, was.Dirty, true);
            return Task.CompletedTask;
        }

        private void Undo()
        {
            if (_busy || _past.Count == 0) return;
            Run(UndoAsync);
        }

        // ── The page ─────────────────────────────────────────────────────────

        /// <summary>A finger's command, as the page stands when it runs.</summary>
        private void Do(string key)
        {
            if (_busy || _closed || _stops.All(stop => stop.Key != key)) return;
            Aim(key);
            Activate(key);
        }

        private void PaintTouch(SKCanvas c, SKImageInfo info)
        {
            if (_scene is not { } scene) return;
            var stops = new Dictionary<string, SKRect>();
            Board.Paint(c, info, a =>
            {
                _ribbons ??= new SlantList(_canvas.Dispatcher);
                var reveal = _byPad && _revealed != (_page, _cursor) || _revealed.Page != _page;
                if (_revealed.Page != _page) _ribbons.Set(0);
                _revealed = (_page, _cursor);
                EditorLab.PaintTouch(a, scene, new LabTouch(_made, _byPad ? _cursor : "", _detail.Gender, Do, page => { if (page != _page) TurnPage(page); }, RequestClose,
                    _session.SupportsLegalityAnalysis ? () => Run(async () => { if (await LegalityReportEditor.ShowAsync(_host, _session, 0, 0)) _dirty = true; }) : null,
                    PlayCry, _past.Count > 0 ? Undo : null, _dirty ? () => Run(SaveAsync) : null, gender => Run(() =>
                    {
                        if (gender == _detail.Gender) return Task.CompletedTask;
                        _session.ApplyEdit(0, 0, new EntityEdit(Gender: gender));
                        _dirty = true;
                        return Task.CompletedTask;
                    }), _sprites, _ribbons, reveal, stops));
            });
            var unit = Board.Page!.Unit;
            _hits = new LabHits(stops.ToDictionary(s => s.Key, s => new SKRect(s.Value.Left * unit, s.Value.Top * unit, s.Value.Right * unit, s.Value.Bottom * unit)), [], default, default, default, [], default, 1);
        }
    }
}
