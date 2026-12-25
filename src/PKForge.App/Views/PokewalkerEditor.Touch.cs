using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

// The Pokéwalker for the fingers: the device's side at the left, every course with what it holds at the right.
public sealed partial class PokewalkerEditor
{
    private const float CoursesAt = 236;

    private TouchBoard? _board;
    private PadFrame? _frame;
    private LeanGrid? _grid;

    private TouchBoard Board
    {
        get
        {
            if (_board is not null) return _board;
            _board = new(_canvas, Invalidate) { Busy = () => _busy || _closed.Task.IsCompleted };
            _frame = new(_board);
            return _board;
        }
    }

    private void FreeTouch()
    {
        _grid?.Free();
        _board?.Free();
    }

    private void PressTouch(PadButton button)
    {
        Board.Drop();
        if (_busy) { _router?.Still(); return; }
        if (button == PadButton.B) _closed.TrySetResult();
        else if (_frame?.Press(button) != true) _router?.Still();
    }

    private void Act(int item)
    {
        _cursor = item;
        _status = "";
        _ = ActAsync();
    }

    private void PaintTouch(TouchArt a)
    {
        var s = new LeanSheet(a);
        var t = DialTone.Current;
        var held = HardcoreMode.Blocks(Action, out var blocked);
        a.Ground();
        s.Ground(CoursesAt - 14, LeanSheet.Deep);
        a.Title("Pokéwalker", 62, 300);

        // The Pokémon it carries, on nothing but the page.
        if (_paired is { } mon)
        {
            var name = DisplayName(mon);
            var (word, size) = TouchArt.Sized(name, 176);
            a.A.Text(word, 112, s.V(158), t.Rim, size, SKTextAlign.Center, t.Shade);
            a.A.Text(ChipArt.Fit(name == mon.SpeciesName ? $"Lv. {mon.Level}" : $"{mon.SpeciesName}, Lv. {mon.Level}", 176), 112, s.V(158) + 20, TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
            if (Art(mon) is { } art)
            {
                var u = a.P.Unit;
                var fit = MathF.Min(150 * u / art.Width, (s.V(142) - 54) * u / art.Height);
                if (fit >= 1) fit = MathF.Floor(fit);
                var (w, h) = (art.Width * fit / u, art.Height * fit / u);
                a.A.Canvas.DrawImage(art, SKRect.Create(MathF.Round((112 - w / 2) * u) / u, MathF.Round((s.V(142) - h) * u) / u, w, h), fit >= 1 ? ChipArt.Nearest : ChipArt.Soft);
            }
        }
        else a.A.Text("No Pokémon paired", 112, s.V(120), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);

        Count(PokewalkerPaint.StepsItem, 196, "Steps", _state.Steps);
        Count(PokewalkerPaint.WattsItem, 248, "Watts", _state.Watts);
        var open = _state.Courses.Count(c => c.Unlocked);
        var more = _state.Courses.Any(c => !c.Unlocked && c.AvailableForLanguage);
        var rest = held || !more;
        s.Plate(-60, CoursesAt - 22, 300, 346, rest ? TouchLook.Off : TouchLook.Cold, rest ? null : () => Act(PokewalkerPaint.UnlockAllItem));
        a.A.Text("Open every course", 16, s.V(323), TouchArt.InkOf(rest ? TouchLook.Off : TouchLook.Cold), shade: t.Shade);

        var x = LeanSheet.Q(CoursesAt, 24);
        var told = held ? blocked : _status;
        a.A.Text("Courses", x, s.V(24), t.Rim, 24, shade: t.Shade);
        var at = x + ChipArt.Measure("Courses", 24) + 12;
        // What just happened, or why nothing can, takes the count's place.
        var lines = TouchArt.Words(told.Length > 0 ? told : $"{open} of {_state.Courses.Count} open", s.Width - 14 - at, 2);
        for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], at, s.V(24) + 1 + (i - (lines.Count - 1) / 2f) * 14, t.ColdInk, shade: t.Shade);

        // Each row's words start under each other whatever the slant.
        var (top, foot) = (s.V(46), a.P.Height + 2);
        _grid ??= new LeanGrid(_canvas.Dispatcher);
        var spread = a.P.Height / 360;
        float Left(float y) => LeanSheet.Q(CoursesAt - 4, y / spread);
        var wide = s.Width - Left(top) - LeanGrid.Thumb - 6;
        _grid.Paint(a, new(Left, wide, top, foot, _state.Courses.Count, 1, 54), i => (_state.Courses[i].Unlocked, held), Course,
            i => held || Stuck(_state.Courses[i]) ? null : () => Act(PokewalkerPaint.FirstCourseItem + i));
        a.Back(() => _closed.TrySetResult());
        _frame?.Paint(a);

        void Count(int item, float y, string name, uint value)
        {
            s.Plate(-60, CoursesAt - 22, y, y + 46, held ? TouchLook.Read : TouchLook.Cold, held ? null : () => Act(item));
            var m = s.V(y + 23);
            a.A.Text(name, 16, m, TouchArt.Soft, shade: t.Shade);
            a.A.Text(Number(value), LeanSheet.Q(CoursesAt - 40, y + 23), m, held ? t.Value : t.ColdInk, 24, SKTextAlign.Right, t.Shade);
        }
    }

    private static bool Stuck(PokewalkerCourse course) => !course.AvailableForLanguage && !course.Unlocked;

    private void Course(TouchArt a, int index, float x0, float x1, float y0, float y1)
    {
        var t = DialTone.Current;
        var course = _state.Courses[index];
        var held = HardcoreMode.Blocks(Action, out _);
        var rest = held || Stuck(course);
        var lean = (y1 - y0) / 3 * 360 / a.P.Height;
        var foot = y1 - TouchPage.Gap;
        a.A.Plate([new(x0, y0, 1), new(x1, y0, 1), new(x1 - lean, foot, 1), new(x0 - lean, foot, 1)], TouchArt.PlateOf(rest ? TouchLook.Read : TouchLook.Cold));
        var m = (y0 + foot) / 2;
        var x = x0 + 8;
        var end = x1 - lean / 2 - (Stuck(course) ? 12 : 60);
        a.A.Text(ChipArt.Fit(course.Name, 116), x, course.IsSpecial ? m - 7 : m, rest ? t.Value : t.ColdInk, shade: t.Shade);
        if (course.IsSpecial) a.A.Text("Event course", x, m + 8, TouchArt.Soft, shade: t.Shade);
        var room = end - x - 122;
        List<string> lines = [];
        if (Stuck(course)) lines.Add("Your game's language never received it");
        else if (course.Encounters.Count == 0) lines.Add("No catches listed");
        else
            foreach (var one in course.Encounters.Distinct())
                if (lines.Count > 0 && (lines.Count == 3 || ChipArt.Measure(lines[^1] + ", " + one) <= room)) lines[^1] += ", " + one;
                else lines.Add(one);
        for (var i = 0; i < lines.Count; i++) a.A.Text(ChipArt.Fit(lines[i], room), x + 122, m + (i - (lines.Count - 1) / 2f) * 14, TouchArt.Soft, shade: t.Shade);
        if (!Stuck(course)) a.Chip(x1 - lean / 2 - 8, m, course.Unlocked);
    }
}
