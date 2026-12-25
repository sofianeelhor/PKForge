using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

/// <summary>What the player chose in the evolution menu: the request to commit, and the plan and way it
/// came from (for the evolution scene once the write has landed).</summary>
public sealed record EvolutionChoice(EvolutionRequest Request, EvolutionPlan Plan, EvolutionOption Option)
{
    /// <summary>The line the scene ends on, in the games' words: "Charmeleon evolved into Charizard!".</summary>
    public string Line => $"{Plan.Called} evolved into {Option.Called}!";
}

/// <summary>
/// The evolution menu. The Pokémon is the hub of a wheel, every way it can go is a slice in the
/// colour of its type, and what a way takes sits on its rim. The chosen slice comes out to the window
/// where the evolved one stands, with what changes. A then brings the wheel closer, once for each move
/// it can learn: the four it knows are the slices. Nothing is written here: the caller commits the
/// answer through its own guarded write.
/// </summary>
internal sealed partial class EvolutionWheel : DialScreen<EvolutionChoice>
{
    private readonly EvolutionPlan _plan;
    private readonly IReadOnlyList<EvolutionWay> _ways;
    private readonly bool _hax;
    private int _cursor;

    /// <summary>
    /// Shows the ways and asks about the moves. Null when the player backed out, or when nothing can evolve.
    /// </summary>
    /// <param name="known">The plan, when the caller has just made it for this very slot.</param>
    public static async Task<EvolutionChoice?> RunAsync(Grid host, ISpriteService sprites, ISaveEngineSession session, int box, int slot, EvolutionPlan? known = null)
    {
        if (IPlatformApplication.Current?.Services.GetService<IEvolutionService>() is not { } service) return null;
        var hax = HaXMode.IsOn;
        EvolutionPlan plan;
        try { plan = known ?? await PlanAsync(host, () => service.Plan(session, box, slot, hax)); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            AppLog.Error("evolution", "The ways could not be read", error);
            await PadMenu.ShowAsync(host, "Evolution", ErrorText.Plain(error), "OK");
            return null;
        }
        if (plan.Options.Count == 0)
        {
            await PadMenu.ShowAsync(host, "Evolution", plan.Unavailable ?? "It can't evolve.", "OK");
            return null;
        }
        var wheel = new EvolutionWheel(host, sprites, plan, hax);
        wheel.Open();
        wheel.Play("open", OpenTime);
        return await wheel.Completion;
    }

    /// <summary>A Pokémon of the Bank opens in a game of its own first: when that takes a moment, it is said.</summary>
    private static async Task<EvolutionPlan> PlanAsync(Grid host, Func<EvolutionPlan> make)
    {
        var making = Task.Run(make);
        if (await Task.WhenAny(making, Task.Delay(300)) == making) return await making;
        var wait = LoadingOverlay.Show(host, "Reading its evolutions…");
        try { return await making; }
        finally { wait.Close(); }
    }

    private EvolutionWheel(Grid host, ISpriteService sprites, EvolutionPlan plan, bool hax) : base(host, sprites)
    {
        (_plan, _ways, _hax) = (plan, EvolutionWays.Of(plan), hax);
    }

    private EvolutionOption Chosen => _ways[_cursor].Best;

    protected override IReadOnlyList<(string Key, string Text)> Keys =>
        _lesson is { Asked: not null } ? LessonKeys
        : [.. Chosen.CanGo ? [("A", "Evolve")] : Array.Empty<(string, string)>(), .. _ways.Count > 1 ? [("LR", "Turn")] : Array.Empty<(string, string)>(), ("B", "Back")];

    protected override (string Who, string More, bool Bad) Told =>
        (_lesson is { Asked: { } offer } ? LessonTold(offer) : EvolutionWords.Told(Chosen), "", false);

    // ── What the buttons do ────────────────────────────────────────────────

    /// <summary>Holding L or R keeps turning; nothing is written by it.</summary>
    public override bool ShouldersRepeat => _lesson is null;

    protected override object CursorState => (_cursor, _place);

    protected override void Press(PadButton button)
    {
        if (_leaving) return;
        if (_lesson is not null) { PressLesson(button); return; }
        if (_all && ByTouch) { PressAll(button); return; }
        switch (button)
        {
            case PadButton.A: Evolve(); break;
            case PadButton.B: Leave(); break;
            case PadButton.L or PadButton.Left or PadButton.Up: Turn(-1); break;
            case PadButton.R or PadButton.Right or PadButton.Down: Turn(1); break;
        }
    }

    private void Turn(int by) => TurnTo((_cursor + by + _ways.Count) % _ways.Count, by);

    /// <summary>Turns to a way, the short way round; a turn under way ends at once and this one follows it.</summary>
    /// <param name="by">The side asked for, when both are as short.</param>
    private void TurnTo(int way, int by = 0)
    {
        if (way == _cursor) return;
        if (!ByTouch) _loose = 0;
        var steps = way - _cursor;
        if (steps > Places / 2) steps -= Places;
        if (steps < -(Places / 2)) steps += Places;
        if (Math.Abs(steps) * 2 == Places && by != 0) steps = Math.Abs(steps) * by;
        (_from, _steps, _cursor) = (_cursor, steps, way);
        _side = 1 - _side;
        Skip("open");
        Play("turn", TurnTime);
        Redraw();
    }

    private void Evolve()
    {
        if (!Chosen.CanGo) return;
        if (Chosen.Moves.Count > 0) { Teach(); return; }
        Answer([]);
    }

    private bool _leaving;

    /// <summary>The wheel closes on the Pokémon, then the answer goes to the page, which writes it.</summary>
    private void Answer(IReadOnlyList<EvolutionMoveChoice> moves)
    {
        var way = Chosen;
        var answer = new EvolutionChoice(new(way.Id, moves, _hax, MeetCondition: way.Readiness == EvolutionReadiness.MeetFirst), _plan, way);
        if (!MotionSetting.Decorative || _lesson is not null) { Leave(answer); return; }
        _leaving = true;
        Skip("open");
        Skip("turn");
        Play("close", CloseTime);
        Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(CloseTime));
            Leave(answer);
        });
    }

    // ── Touch ──────────────────────────────────────────────────────────────

    private float? _held;

    /// <summary>A finger around the wheel turns it, one way for each slice it goes past.</summary>
    protected override bool Drag(SKPoint from, SKPoint to, bool ended)
    {
        if (_lesson is not null || _leaving || _ways.Count < 2 || Hub.Of(from).Radius is < 40 or > Out) return false;
        if (ended) return true;
        var at = Hub.Of(to).Degrees;
        var turned = Wrap(at - (_held ??= Hub.Of(from).Degrees));
        if (MathF.Abs(turned) < SliceAngle * 0.8f) return true;
        _held = at;
        // The slices follow the finger: the one above comes to the front when it goes down.
        Turn(turned > 0 ? -1 : 1);
        return true;
    }

    protected override void DragOver() => _held = null;

    private static float Wrap(float degrees) => degrees - 360 * MathF.Round(degrees / 360);
}
