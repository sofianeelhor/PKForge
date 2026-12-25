using PKForge.App.Services;
using PKForge.Chrome;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>
/// What moves on the save page and its windows: the disc turns into place when what it holds changes,
/// its lit place travels from one to the next, and the boxes slide past under the hand.
/// </summary>
internal sealed partial class SaveDial
{
    private const float LitMs = 170, TurnMs = 300, SlideMs = 190, PageMs = 150;

    private readonly ChipLayer _hub = new();
    private readonly List<(SKRect Where, DialHit Hit)> _hubHits = [];

    private static long Now => Environment.TickCount64;

    /// <summary>One picture of a page, with everything already where it goes.</summary>
    public bool Still { get; init; }

    /// <summary>How far a movement is, 0 to 1; asks for another frame until it ends.</summary>
    private float Moved(long since, float lasts)
    {
        if (since == 0 || Still || !MotionSetting.Decorative) return 1;
        var t = (Now - since) / lasts;
        if (t >= 1) return 1;
        redraw();
        return MathF.Max(0, t);
    }

    private static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

    /// <summary>Goes a little past where it stops, like something with weight.</summary>
    private static float Past(float t) { const float k = 1.3f; t -= 1; return 1 + (k + 1) * t * t * t + k * t * t; }

    // ── The disc ───────────────────────────────────────────────────────────

    private string _wheel = "";
    private long _turnedAt, _litAt;
    private float _turn, _litFrom, _litTo = -1, _popFrom, _popTo;

    /// <summary>
    /// The disc with everything on it, and its lit place over it. The places are painted once; turning
    /// them, and moving the lit one, only lays that picture down again.
    /// </summary>
    /// <param name="holds">What the disc is about: when it changes, the disc turns to it.</param>
    /// <param name="lit">The lit place, or -1.</param>
    /// <param name="light">Draws the lit place where it is by now, and how far it is pulled out (0 to 1).</param>
    private void Wheel(SKCanvas c, SKImageInfo info, ChipPage page, Dial at, string holds, int way, int lit, object key, Action<ChipArt> places, Action<ChipArt, float, float> light)
    {
        if (holds != _wheel)
        {
            _wheel = holds;
            _turn = way * 15f;
            _turnedAt = Now;
            (_litAt, _litTo, _popFrom, _popTo) = (0, lit, lit < 0 ? 0 : 1, lit < 0 ? 0 : 1);
            _litFrom = lit;
        }
        else if (lit != _litTo && !(lit < 0 && _popTo == 0))
        {
            var (where, out0) = Lit();
            if (lit < 0) (_litFrom, _popFrom, _popTo) = (_litTo, out0, 0);
            else
            {
                // From the box it comes out where it is; from a place it travels.
                (_litFrom, _popFrom, _popTo) = (_popTo == 0 && out0 < 0.2f ? lit : where, out0, 1);
                _litTo = lit;
            }
            _litAt = Now;
        }
        var turn = _turn * (1 - Past(Moved(_turnedAt, TurnMs)));

        c.Save();
        var u = page.Unit;
        c.ClipRect(new SKRect(0, 0, 150 * u, (at.Foot + page.Spare) * u));
        if (turn != 0) c.RotateDegrees(turn, (Dial.Rim - Dial.Radius) * u, (Dial.CY + page.Spare) * u);
        int P(float art) => (int)MathF.Floor(MathF.Floor(art) * u);
        // Taller than the screen, and wider: what turns into sight is there already.
        Keep(_disc, c, info, page, new SKRectI(P(-70), P(-150), P(150), P(510 + page.Spare * 2)), key, places);
        var (place, pulled) = Lit();
        if (pulled > 0)
        {
            page.Enter(c);
            light(new ChipArt(c, page), place, pulled);
        }
        c.Restore();
    }

    private (float Place, float Pulled) Lit()
    {
        var t = Moved(_litAt, LitMs);
        return (_popTo == 0 ? _litFrom : _litFrom + (_litTo - _litFrom) * Past(t), _popFrom + (_popTo - _popFrom) * Out(t));
    }

    private void HubOver(SKCanvas c, SKImageInfo info, ChipPage page, int face)
    {
        var u = page.Unit;
        _hub.Draw(c, info, page, new SKRectI(0, (int)((Dial.CY - 70 + page.Spare) * u), (int)(30 * u), (int)((Dial.CY + 70 + page.Spare) * u)), face, a =>
        {
            _hubHits.Clear();
            Hub(a, face, _hubHits);
        });
    }

    // ── The boxes ──────────────────────────────────────────────────────────

    private ChipLayer _before = new() { Opaque = true };
    private SaveScene? _last;
    private SaveScene? _gone;
    private long _slidAt;
    private int _slide;
    private float _slideFor = SlideMs, _slideFrom;

    // The box under a finger that slides sideways: how far it is from its place, and the one that shows beside it.
    private const float BoxWide = 287;
    private SaveScene? _beside;
    private float _pull;
    private int _besideWay;
    private long _sprungAt;

    /// <summary>The finger has the box: it stands this many screen pixels from its place, <paramref name="beside"/> next to it.</summary>
    /// <param name="way">The side of the box next to it: 1 for the one after, -1 for the one before.</param>
    public void Pull(float by, int way, SaveScene beside)
    {
        if (_at is not { } at) return;
        (_gone, _sprungAt) = (null, 0);
        (_beside, _besideWay, _pull) = (beside, way, Math.Clamp(by / at.Page.Unit, -BoxWide, BoxWide));
    }

    /// <summary>The box beside the pulled one, read again.</summary>
    public void Beside(SaveScene beside)
    {
        if (_beside is not null) _beside = beside;
    }

    /// <summary>How much of the box is pulled away, 0 to 1.</summary>
    public float Pulled => _beside is null || _sprungAt != 0 ? 0 : MathF.Abs(_pull) / BoxWide;

    /// <summary>The finger let go: the box goes back to its place.</summary>
    public void Spring()
    {
        if (_beside is null || _sprungAt != 0) return;
        _sprungAt = Now;
        redraw();
    }

    /// <summary>Another box is open: the one before it is kept while it slides away.</summary>
    private void Turned(SaveScene s)
    {
        var last = _last;
        _last = s;
        if (last is null || last.Box == s.Box) return;
        // A finger brought the box this far: the slide goes on from there.
        var pulled = _beside?.Box == s.Box ? Pulled : 0;
        _beside = null;
        if (last.Fan is not null || last.Slots.Count == 0 || last.Slots.Count != s.Slots.Count || last.Game != s.Game || !MotionSetting.Decorative) return;
        _slide = Math.Sign(s.Box - last.Box);
        // Round the end: from the last box on to the first.
        if (s.Boxes > 2 && Math.Abs(s.Box - last.Box) == s.Boxes - 1) _slide = -_slide;
        if (pulled > 0) _slide = _besideWay;
        _gone = last with { Landing = [], Trades = [], Cursor = -1, OnTeam = false };
        // One box after another, held down: each must be in place before the next one comes.
        _slideFor = pulled == 0 && Now - _slidAt < 300 ? 105 : SlideMs;
        (_slideFrom, _slidAt) = (pulled, Now);
        (_page, _before, _dark, _darkBefore) = (_before, _page, _darkBefore, _dark);
    }

    /// <summary>The two boxes side by side, on their way; false when nothing moves.</summary>
    private bool Sliding(SKCanvas c, SKImageInfo info, ChipPage page, Dial at, SaveScene s)
    {
        SaveScene other;
        // Where the open box stands, and on which side of it the other one does.
        float away;
        int way;
        if (_gone is { } gone)
        {
            var t = Moved(_slidAt, _slideFor);
            if (t >= 1) { _gone = null; return false; }
            (other, away, way) = (gone, _slide * BoxWide * (1 - _slideFrom) * (1 - Out(t)), -_slide);
        }
        else if (_beside is { } beside)
        {
            var t = _sprungAt == 0 ? 0 : Moved(_sprungAt, SlideMs);
            if (t >= 1) { _beside = null; return false; }
            (other, away, way) = (beside, _pull * (1 - Out(t)), _besideWay);
            if (away == 0) return false;
            // Painted out of sight: it is only laid down below.
            c.Save();
            c.ClipRect(SKRect.Empty);
            BoxPage(_before, c, info, page, at, beside);
            c.Restore();
        }
        else return false;
        var u = page.Unit;
        var outer = c.TotalMatrix;
        c.Save();
        page.Enter(c);
        using var body = DialArt.Path(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop, Dial.BoxBottom, 6, 6, 6, 6));
        // The first row's heads stand over the edge.
        using var over = DialArt.Path(Dial.Arc(at.BoxLeft + 3, at.BoxRight, Dial.BoxTop - 8, Dial.BoxBottom, 0, 0, 6, 6));
        var inPage = c.TotalMatrix;
        // Both sides of the box are bent alike, so a box fits against the next one all the way down.
        foreach (var (box, layer, dark, x) in new[] { (other, _before, _darkBefore, away + way * BoxWide), (s with { Landing = [] }, _page, _dark, away) })
        {
            var shift = MathF.Round(x * u);
            c.Save();
            c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
            // Only the box of each picture: the page around it stays where it is.
            c.SetMatrix(SKMatrix.CreateTranslation(shift, 0).PreConcat(inPage));
            c.ClipPath(body, SKClipOperation.Intersect, !PixelArt.On);
            c.SetMatrix(SKMatrix.CreateTranslation(shift, 0).PreConcat(outer));
            layer.Again(c);
            c.Restore();
            c.Save();
            c.ClipPath(over, SKClipOperation.Intersect, !PixelArt.On);
            c.SetMatrix(SKMatrix.CreateTranslation(shift, 0).PreConcat(inPage));
            Standing(c, new ChipArt(c, page), at, box, 0, new(info, layer, dark, SKMatrix.CreateTranslation(shift, 0).PreConcat(outer), inPage));
            c.Restore();
        }
        var a = new ChipArt(c, page);
        Edge(a, body);
        c.Restore();
        return true;
    }

    internal static void Edge(ChipArt a, SKPath body)
    {
        a.Outline(body, DialTone.Current.Light ? DialTone.Current.Rim : new SKColor(20, 48, 100), 2.2f);
        a.Outline(body, new SKColor(214, 228, 250), 1);
    }

    // ── A window's page ────────────────────────────────────────────────────

    private long _pagedAt;
    private int _paged = -1, _pagedWay;

    /// <summary>What stands on a page comes in the way the disc went. Returns how it is laid down.</summary>
    private (float Down, SKPaint? Ink) Coming(int page, int pages)
    {
        if (page != _paged)
        {
            _pagedWay = _paged < 0 ? 0 : pages > 2 && Math.Abs(page - _paged) == pages - 1 ? Math.Sign(_paged - page) : Math.Sign(page - _paged);
            (_paged, _pagedAt) = (page, Now);
        }
        var t = Moved(_pagedAt, PageMs);
        if (t >= 1) return (0, null);
        t = Out(t);
        // Never an empty page in between: it is half there from the first picture on.
        return (_pagedWay * 16 * (1 - t), new SKPaint { Color = SKColors.White.WithAlpha((byte)(110 + 145 * t)) });
    }

    /// <summary>
    /// A picture that took long to paint (a screen's first one) must not eat the movement that began
    /// with it: the movement begins when that picture is there.
    /// </summary>
    private void Begun(long at)
    {
        var late = Now - at;
        if (late < 24) return;
        void Later(ref long since) { if (since >= at) since += late; }
        Later(ref _turnedAt);
        Later(ref _litAt);
        Later(ref _slidAt);
        Later(ref _sprungAt);
        Later(ref _pagedAt);
        Later(ref _movedAt);
        Later(ref _heldAt);
    }
}
