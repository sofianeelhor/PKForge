namespace PKForge.App.Views;

/// <summary>For a window that paints its own page for the fingers: its acts, and the drum on one of its numbers.</summary>
internal abstract partial class DialWindow
{
    private string _reelOf = "";

    /// <summary>Who the page is about is somewhere else for now: a card of its own leaves its place empty.</summary>
    protected bool Bare => _bare;

    /// <summary>Where a card of its own stands it, for what comes out of the page.</summary>
    protected void StoodAt((float X, float Foot, float Step)? at) => _stood = at;

    /// <summary>The pad's cursor stands on it: shown while a pad is used beside the fingers.</summary>
    protected bool Padded(string key) => _byPad && _cursor == key;

    /// <summary>A command from a touch: a number still turning is kept first.</summary>
    protected Action Doing(Func<Task> run) => () => Safely(() => { Keep(); Run(run); });

    protected Action Doing(Action run) => Doing(() => { run(); return Task.CompletedTask; });

    /// <summary>What a touch only changes on the page itself, nothing of the save.</summary>
    protected Action Seeing(Action look) => () => Safely(() => { Keep(); look(); if (!_closed && !_busy) Build(); });

    /// <summary>A number still turning is kept: something else is touched.</summary>
    protected void KeepNumber() => Keep();

    /// <summary>Where each deed is, for a page that places them itself.</summary>
    protected Action DealtAt(int index) => Dealt(index);

    /// <summary>
    /// The drum under the right thumb, on a number that need not turn yet: it begins to when the finger moves it, and
    /// what it stops on is written at once.
    /// </summary>
    /// <returns>The value under the thumb now, before it is written.</returns>
    protected int? PaintReel(TouchArt a, string key, Func<int, string>? write = null, Action? tap = null)
    {
        if (_stops.GetValueOrDefault(key)?.Turn is not { Now: { } now, Set: not null } turn) return null;
        var drum = _drum ??= new() { Kept = Settled };
        // A value the finger gave one number is never another's.
        if (_reelOf != key) (_, _reelOf) = (drum.Owed(), key);
        drum.Paint(a, now(), turn.Least, turn.Most, write, tap);
        if (drum.Turning && _putBack is null) MainThread.BeginInvokeOnMainThread(() => Begin(key));
        return drum.Now;
    }

    /// <summary>Turns a number to a value, as the drum would.</summary>
    protected void Reel(string key, int value)
    {
        Begin(key);
        if (_putBack is not null && _reelOf == key) _drum?.Go(value);
    }

    /// <summary>Writes a value typed for a number of the page.</summary>
    protected void Typed(string key, int value)
    {
        Keep();
        Begin(key);
        TurnTo(value);
        End();
    }

    /// <summary>The number of the chosen thing stands on the drum before it is touched: the page is there to turn it.</summary>
    protected virtual bool Offers => false;

    // On the drum, whether it turns yet or not.
    private bool Counting => _putBack is not null || Offers && !_writing && !_byPad && _stops.GetValueOrDefault(_cursor)?.Turn is not null;

    // It begins to turn when the finger moves it, or writes it.
    private void PaintCount(TouchArt a)
    {
        if (_writing || Number is not { } number) return;
        var drum = _drum ??= new() { Kept = to => { if (_putBack is null && _reelOf == _cursor) Begin(_cursor); TurnTo(to); } };
        // A value the finger gave one thing is never another's.
        if (_reelOf != _cursor) (_, _reelOf) = (_putBack is null ? drum.Owed() : null, _cursor);
        drum.Paint(a, number.Now, number.Least, number.Most, tap: () => Safely(() => { Begin(_cursor); if (_putBack is not null) Write(); }));
        if (!drum.Turning || _putBack is not null) return;
        var key = _cursor;
        MainThread.BeginInvokeOnMainThread(() => { if (_cursor == key) Begin(key); });
    }

    private void Begin(string key)
    {
        if (_busy || _closed || _putBack is not null || _stops.GetValueOrDefault(key)?.Turn is null) return;
        _byPad = false;
        if (_cursor != key) Aim(key);
        if (_cursor == key) Activate();
    }

    private void Settled(int value)
    {
        if (_closed) return;
        Begin(_reelOf);
        if (_putBack is null || _cursor != _reelOf) return;
        TurnTo(value);
        End();
    }

    private void End()
    {
        if (_putBack is null || _closed) return;
        _putBack = null;
        Show();
        Turned();
    }
}
