using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What happens elsewhere: an event crosses the screen once, then waits on the edge it happened past.</summary>
public sealed partial class PokeparkPage
{
    private sealed class ParkNote(ParkHighlight what, string title, string under, bool big, long at)
    {
        public ParkHighlight What => what;
        public string Title => title;
        public string Under => under;
        public bool Big => big;
        public long At { get; set; } = at;
        /// <summary>When it came into view; 0 while it has not.</summary>
        public long Seen { get; set; }
    }

    private readonly List<ParkNote> _notes = [];
    private const long NoteStays = 14_000, BandStays = 1500;
    /// <summary>Something is happening out of sight, and X goes there.</summary>
    private bool NoteLive => _notes.Count > 0 && _notes[0].Seen == 0 && _pen.Now - _notes[0].At < NoteStays && _scene.Life[_notes[0].What.ActorId] is not null;

    private void Tell(ParkHighlight what, bool big)
    {
        if (_notes.Any(n => n.What.ActorId == what.ActorId && n.What.Text == what.Text)) return;
        var whole = what.Text.Trim();
        var cut = whole.IndexOfAny(['!', '.', '?']);
        var (first, rest) = cut > 0 && cut < whole.Length - 1 ? (whole[..(cut + 1)], whole[(cut + 1)..].Trim()) : (whole, "");
        // The band names the event; without a name, what happened is the title and who is under it.
        var (title, under) = big ? (what.Event ?? first, what.Event is null ? "" : first) : (_scene.Life[what.ActorId]?.Resident.Name ?? "", first);
        if (rest.Length > 0 && what.Text.Contains("Talk to it", StringComparison.Ordinal)) under = "It needs you.";
        _notes.Add(new ParkNote(what, title.TrimEnd('.'), under.TrimEnd('.'), big, Clock));
        if (_notes.Count > 3) _notes.RemoveAt(1);
        if (big) try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch (FeatureNotSupportedException) { }
    }

    private void GoSee()
    {
        if (_notes.Count == 0) return;
        var id = _notes[0].What.ActorId;
        if (_scene.Life[id] is null) { _notes.RemoveAt(0); return; }
        Go(ParkMode.Explore);
        Point(id);
    }

    // What is said over the one it happens to, this frame: the others' words keep clear of it.
    private SKRect _moment;

    private void DrawNotes()
    {
        _moment = SKRect.Empty;
        if (_mode is not (ParkMode.Explore or ParkMode.Watch) || _words is not null) return;
        while (_notes.Count > 0 && (_scene.Life[_notes[0].What.ActorId] is not { } there || !Outside(there))) _notes.RemoveAt(0);
        if (_notes.Count == 0) return;
        var n = _notes[0];
        var a = _scene.Life[n.What.ActorId]!;
        var now = _pen.Now;
        var t = now - n.At;
        var at = U(a.X, a.Y - a.Altitude - 12);
        var inside = at.X > 30 && at.X < _pen.W - 30 && at.Y > 40 && at.Y < _pen.H - 40;
        var face = Portrait(a.Resident.Id, ParkLife.PortraitFor(a.Mood)) ?? Portrait(a.Resident.Id, "Normal");
        if (n.Big && t < BandStays && n.Seen == 0) { Band(n, face, t, at.X > _pen.MidX ? 1 : -1); return; }
        if (inside && n.Seen == 0)
        {
            n.Seen = now;
            _ring = (n.What.ActorId, Clock);
            // It has the player's eye: the camera keeps it in view, unless they are pointing at someone else.
            if (_mode == ParkMode.Explore && !HandShown && _touches.Count == 0 && Clock - _lastInput > 1200) Aim(n.What.ActorId, true, false);
        }
        var gone = n.Seen > 0 ? n.Seen + 2400 + n.Under.Length * 40 : n.At + NoteStays;
        var left = Math.Clamp(1 - (now - gone) / 200f, 0, 1);
        if (left <= 0) { _notes.RemoveAt(0); if (_notes.Count > 0) _notes[0].At = now; _pen.Set("note", 0); return; }
        if (n.Seen > 0)
        {
            var box = BoxU(a);
            var text = ParkPen.Cut(n.Under, 460);
            var w = ParkPen.Wide(text) + 20;
            var x = Math.Clamp(box.MidX - w / 2, 6, _pen.W - 14 - w);
            _pen.A = Math.Clamp(Math.Min((now - n.Seen) / 140f, left), 0, 1);
            _pen.Blade(x, box.Top - 40, w, 17, new ParkBlade());
            _moment = SKRect.Create(x, box.Top - 40, w + 6, 17);
            _pen.Text(x + 11, box.Top - 31, text, _pen.T.Text);
            _pen.A = 1;
            return;
        }
        Marker(n, face, at, t, left);
    }

    /// <summary>It crosses the screen once, toward the side it happens on.</summary>
    private void Band(ParkNote n, SKImage? face, long t, int side)
    {
        var (e, f) = (ParkPen.Ease(t / 330f), ParkPen.Ease((t - 1120) / 330f));
        var wide = _pen.W + 120;
        var x = side > 0 ? -wide + e * (wide - 40) : _pen.W + 40 - e * (wide - 40);
        x += side * f * (_pen.W + 80);
        var y = MathF.Round(_pen.MidY - 32);
        _pen.Plate(x, y + 4, wide, 52, _pen.T.Deep, 0.55f);
        _pen.Plate(x, y, wide, 52, Paper);
        _pen.Plate(x, y + 46, wide, 3, _pen.T.Mid);
        var title = ParkPen.Cut(n.Title, 420, 2);
        var under = ParkPen.Cut(n.Under, 430);
        var words = Math.Max(ParkPen.Wide(title, 2), ParkPen.Wide(under));
        var x0 = _pen.MidX - (words + 110) / 2 + (x + 40) * 0.5f;
        _pen.Plate(x0 - 4, y - 20, 90, 90, _pen.T.Deep, 0.5f, ParkPen.Half);
        _pen.Plate(x0 - 6, y - 24, 90, 90, Paper, 1, ParkPen.Half);
        if (face is not null)
        {
            _pen.Rect(x0 + 5, y - 19, 80, 80, PaperInk);
            _pen.Picture(face, SKRect.Create(face.Width, face.Height), x0 + 45, y + 21, 2);
        }
        _pen.Text(x0 + 106, y + 17, title, PaperInk, 2);
        _pen.Text(x0 + 102, y + 37, under, PaperSoft);
    }

    /// <summary>It waits on the edge of the screen, pointing where it happens.</summary>
    private void Marker(ParkNote n, SKImage? face, SKPoint at, long t, float left)
    {
        var angle = MathF.Atan2(at.Y - _pen.MidY, at.X - _pen.MidX);
        var side = MathF.Abs(MathF.Cos(angle)) * _pen.MidY > MathF.Abs(MathF.Sin(angle)) * _pen.MidX ? MathF.Cos(angle) > 0 ? 'r' : 'l' : MathF.Sin(angle) > 0 ? 'd' : 'u';
        var k = Math.Clamp(_pen.Go("note", t < (n.Big ? 5600 : 4200) ? 1 : 0, 240, 26), 0, 1.05f);
        var come = ParkPen.Out(Math.Min(1, (t - (n.Big ? BandStays - 100 : 0)) / 180f)) * left;
        if (come <= 0) return;
        if (_thumbs) { ThumbMarker(n, face, side, side is 'l' or 'r' ? at.Y : at.X, come); return; }
        const float h = 40;
        var title = ParkPen.Cut(n.Title, 220);
        var under = ParkPen.Cut(n.Under, 380);
        var w = 46 + k * (Math.Max(ParkPen.Wide(title), ParkPen.Wide(under)) + 46);
        var (x, y) = side switch
        {
            'r' => (_pen.W + 4 - w, Math.Clamp(at.Y - 20, 50, _pen.H - 90)),
            'l' => (-4, Math.Clamp(at.Y - 20, 50, _pen.H - 90)),
            _ => (Math.Clamp(at.X - w / 2, 90, Math.Max(90, _pen.W - 100 - w)), side == 'u' ? 16f : _pen.H - 94),
        };
        x += side == 'r' ? (1 - come) * w : side == 'l' ? (come - 1) * w : 0;
        y += side == 'u' ? (come - 1) * 60 : side == 'd' ? (1 - come) * 100 : 0;
        var point = 9 + _pen.Wave(180) * 2;
        _pen.Card(x, y, w, h, _pen.T.Body, 0.96f, ParkPen.Half);
        _pen.Rect(x + 6, y, w, 1, _pen.T.Line);
        var px = side == 'r' ? x + w - 24 : x + 28;
        switch (side)
        {
            case 'u': _pen.Poly(ParkTone.Air, 1, new(px - 8, y - 1), new(px + 8, y - 1), new(px + 1, y - point)); break;
            case 'd': _pen.Poly(ParkTone.Air, 1, new(px - 8, y + h + 1), new(px + 8, y + h + 1), new(px - 1, y + h + point)); break;
            case 'r': _pen.Poly(ParkTone.Air, 1, new(_pen.W - 12, y + 12), new(_pen.W - 12, y + 28), new(_pen.W - 12 + point, y + 20)); px -= 12; break;
            default: _pen.Poly(ParkTone.Air, 1, new(12, y + 12), new(12, y + 28), new(12 - point, y + 20)); px += 10; break;
        }
        if (face is not null) _pen.Picture(face, SKRect.Create(face.Width, face.Height), px, y + 20);
        if (k > 0.8f)
        {
            var tx = side == 'r' ? x + 12 : px + 28;
            _pen.Text(tx + 2, y + 13, title, _pen.T.Text);
            _pen.Text(tx, y + 27, under, _pen.T.Soft);
            _pen.Key(KeyX, side == 'r' ? px - 34 : x + w - 8, y + 20);
        }
        _pen.Hit(x, y, w, h, () => { _lastInput = Clock; GoSee(); });
    }
}
