using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// A window that writes in the open save: each write asks Hardcore mode, makes a restore point and
/// says what it did. A write that is refused reopens the save, so the window, which reads the one
/// from before, closes on it.
/// </summary>
internal abstract class SaveWindow(Grid host, ISpriteService sprites, ISaveEngineSession session, BoxBrowserViewModel viewModel, SaveAction action) : DialWindow(host, sprites)
{
    protected ISaveEngineSession Session => session;
    protected BoxBrowserViewModel ViewModel => viewModel;

    /// <summary>What the last write did, in the key bar until the cursor moves.</summary>
    protected string _status = "";

    /// <summary>For two thumbs: which of the world's pages this is; the others are on its left wheel.</summary>
    protected virtual Sister? World => null;

    /// <summary>The page its wheel was turned to.</summary>
    protected Sister? Next { get; private set; }

    private TouchWheel? _sisters;

    protected override bool TabsOver => World is not null;

    protected override TouchPlan PlanTouch(TouchPage p) => base.PlanTouch(p) is var plan && World is null ? plan : new(true, plan.RightWheel, p.Left + 4, p.Right, p.Card, p.Top, p.Foot);

    protected override void TouchLeft(TouchArt a, EditScene s)
    {
        if (World is not { } here) { base.TouchLeft(a, s); return; }
        (_sisters ??= new("left", false)).Paint(a, [.. SisterWindows.All.Select(x => new TouchSlice(x.Name, x.Icon,
            x.Page == here || !SisterWindows.Has(session, x.Page) ? null : Doing(() => { Next = x.Page; Close(Changed); }),
            x.Page == here ? TouchLook.Lit : SisterWindows.Has(session, x.Page) ? TouchLook.Cold : TouchLook.Off))], "sisters");
    }

    protected static bool Blocked(SaveAction action) => HardcoreMode.Blocks(action, out _);
    protected bool ReadOnly => Blocked(action);

    /// <summary>Why nothing can be changed here, for the panel.</summary>
    protected string Refused => HardcoreMode.Blocks(action, out var why) ? why : "";

    protected EditScene Said(EditScene scene) => _status.Length == 0 ? scene : scene with { Told = _status, More = "" };

    protected override void Aimed()
    {
        _status = "";
        // What can be done is about the one under the cursor.
        if (ActOf(_cursor) is null) Build();
    }

    /// <summary>One backed-up write; the edit returns what to say. False when it was refused and the window closed.</summary>
    protected async Task<bool> WriteAsync(Func<ISaveEngineSession, string> edit, SaveAction? other = null)
    {
        var said = "";
        if (!await WorldEventsMenu.WriteAsync(viewModel, s => said = edit(s), other ?? action))
        {
            Close(Changed);
            return false;
        }
        (Changed, _status) = (true, said);
        return true;
    }

    protected Task<bool> SureAsync(string title, string verb, string? why = null) => PadMenu.ConfirmAsync(_host, title, why ?? "Restore points can undo it.", verb);
}
