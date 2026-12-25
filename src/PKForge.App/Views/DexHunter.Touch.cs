namespace PKForge.App.Views;

internal sealed partial class DexHunter
{
    public (int Species, int Form) Of => (_species, _form);

    /// <summary>The open save's own game offers several forms of it.</summary>
    public bool HasForms => _forms.Count > 1;
    public string FormName => _forms.FirstOrDefault(f => f.Form == _form)?.Name ?? "";

    /// <summary>The way that is chosen can be caught in the open save.</summary>
    public bool Catches => Way is not null && Game!.Catchable;

    /// <summary>A game, or one of its ways, is the one looked at: nothing else happens.</summary>
    public void Look(int game, int way)
    {
        if (game != _game) (_game, _way, _atWays) = (Math.Clamp(game, 0, Math.Max(0, _games.Count - 1)), 0, false);
        if (way >= 0 && way < (Game?.Ways.Count ?? 0)) (_way, _atWays) = (way, true);
        redraw();
    }
}
