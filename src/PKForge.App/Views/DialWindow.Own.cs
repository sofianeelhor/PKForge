namespace PKForge.App.Views;

/// <summary>For a window that paints its whole page for two thumbs itself: what the parts made by themselves do.</summary>
internal abstract partial class DialWindow
{
    /// <summary>The way back in the corner: out of a number that turns, else out of the page.</summary>
    protected Action GoesBack => Leaves;

    /// <summary>A pad was used last: where its cursor is has to be seen.</summary>
    protected bool ByPad => _byPad;

    /// <summary>
    /// The page is shared out before the rows of a list have their stops: a wheel is kept for what the chosen one does
    /// beside the one deed of the page, or neither would have a place.
    /// </summary>
    protected TouchPlan Sided(TouchPlan plan)
    {
        if (plan.RightWheel || _writing || _putBack is not null || _deeds.Count == 0 || MainDeed >= 0 || _lines is not { Count: > 0 } lines) return plan;
        var row = IndexOf(_cursor, lines.Word) is { } i && i < lines.Count ? i : 0;
        return Made(lines, row).Stop is { Activate: not null } stop && Said(stop.Verb) < 0 ? plan with { RightWheel = true } : plan;
    }
}
