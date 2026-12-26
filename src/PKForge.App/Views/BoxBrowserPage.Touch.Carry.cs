using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// Picking up by touch. A finger that rests on a Pokémon takes it (or every one that is chosen) and the page says
// at each moment what letting go does; Move, on the wheel, puts it in hand for a tap to set down. Whatever ends the
// touch without a place under it puts everything back where it was.
public sealed partial class BoxBrowserPage
{
    private const float TurnMs = 650, MapMs = 350, LookMs = 90;

    /// <summary>A finger with somebody in it.</summary>
    private sealed class Hand(BoxBrowserPage page, bool group, int box, int slot, int shown) : ITouchGrip
    {
        public bool Group => group;
        /// <summary>Where the one under the finger came from (box -1: the party), and the box that was on show.</summary>
        public (int Box, int Slot) Home => (box, slot);
        public int Shown => shown;
        /// <summary>The one of the party under the finger joined the chosen ones as it was taken.</summary>
        public bool Joined { get; init; }

        public TouchSpot? Over { get; private set; }
        public long Since { get; set; }
        /// <summary>The cursor followed it there: the card tells of who stands there, and who makes room.</summary>
        public bool Looked { get; set; }
        /// <summary>What it waited for is on its way.</summary>
        public bool Asked { get; set; }

        public void Go(TouchSpot? over)
        {
            if (over == Over) return;
            (Over, Since, Looked) = (over, Environment.TickCount64, false);
        }

        public bool Down(SKPoint at) { Move(at); return false; }
        public bool Take(SKPoint from, SKPoint to) => true;

        public void Move(SKPoint to)
        {
            Go(page._board?.TagAt(to) as TouchSpot?);
            page._frame.Request();
        }

        public void Let(SKPoint at, SKPoint speed, bool cut)
        {
            if (!ReferenceEquals(page._hand, this)) return;
            Go(page._board?.TagAt(at) as TouchSpot?);
            page._hand = null;
            page.LetFall(this, cut ? null : Over).Observe("box", page.ReportScreenError);
        }
    }

    private Hand? _hand;
    // The file of the one in hand: the card shows it wherever nobody else is under the finger.
    private MonSummary? _heldFile;

    private Func<SKPoint, ITouchGrip?>? HoldOf(bool team, int slot, bool occupied) => occupied ? _ => Marks(team, slot) ? new BoxGrip(this, slot) : PickUp(team, slot) : null;

    /// <summary>While several are chosen, a finger that rests on one of the box that isn't goes on choosing: only a chosen one is taken, with all the others.</summary>
    private bool Marks(bool team, int slot) => !team && _viewModel.SelectMode && !_groupHeld && _hand is null && !_viewModel.IsMarked(_shownBox, slot);

    private Hand? PickUp(bool team, int slot)
    {
        if (_viewModel.Save is null || _hand is not null || _groupHeld || _viewModel.CarrySource is not null || _fan is not null || _editor is not null) return null;
        CloseMenu();
        // An area a pad still held open is taken as it was painted, before the cursor leaves it.
        if (_selectHeld) { _selectHeld = false; _viewModel.CommitRectangle(); }
        var shown = _shownBox;
        var home = (Box: team ? -1 : _shownBox, Slot: slot);
        PointAt(team, slot);
        if ((_viewModel.BoxIndex, _viewModel.SelectedSlot) != home) return null;
        Hand hand;
        if (_viewModel.SelectMode)
        {
            var joined = !_viewModel.IsMarked(home.Box, slot) && _viewModel.ToggleMark(slot);
            if (_viewModel.MarkedCount == 0) return null;
            LiftMarked();
            hand = new(this, true, home.Box, slot, shown) { Joined = joined };
        }
        else
        {
            if (!_viewModel.BeginCarry()) return null;
            hand = new(this, false, home.Box, slot, shown);
        }
        _map = false;
        _heldFile = null;
        _canvas.InvalidateSurface();
        return _hand = hand;
    }

    /// <summary>Every chosen one in hand, by touch: no other press is waited for, and the title says the rest.</summary>
    private void LiftMarked()
    {
        if (_selectHeld) { _selectHeld = false; _viewModel.CommitRectangle(); }
        CarryMarked();
        (_groupAwaitsRelease, _grabbedAt) = (false, 0);
        _viewModel.Status = "";
    }

    // ── While it is held ───────────────────────────────────────────────────

    /// <summary>What waiting there does, once it has waited long enough. Returns how long it has, over an arrow, from 0 to 1.</summary>
    private float Follow(TouchBoard board)
    {
        if (_viewModel.CarrySource is { } from && _heldFile is null && _shownAt == from) _heldFile = _shown;
        else if (_viewModel.CarrySource is null) _heldFile = null;
        if (_hand is not { } hand || board.Finger is not { } finger) return 0;
        // The page may have moved under a finger that rests.
        hand.Go(board.TagAt(finger) as TouchSpot?);
        if (hand.Asked) return 0;
        var held = Environment.TickCount64 - hand.Since;
        if (_map && board.Page is { } p && finger.X > p.Card + p.E(finger.Y) && finger.X < p.Before(finger.Y) && _mapSheet is { } map)
        {
            // Near an end of the map it goes on by itself.
            var way = finger.Y < MapTop + 34 ? -1 : finger.Y > p.Height - 40 ? 1 : 0;
            if (way != 0 && held > 200)
            {
                map.Set(map.Offset + way * 4);
                _frame.Request();
            }
        }
        if (hand.Over is not { } over) return 0;
        switch (over.Over)
        {
            case TouchOver.Before or TouchOver.After when BoxTotal > 1:
                _frame.Request();
                if (held < TurnMs) return held / TurnMs;
                Ask(() => { TurnTouched(over.Over == TouchOver.After ? 1 : -1); hand.Since = Environment.TickCount64; });
                return 1;
            case TouchOver.Name when !_map:
                _frame.Request();
                if (held >= MapMs) Ask(OpenMap);
                return 0;
            case TouchOver.Slot or TouchOver.Team when !hand.Looked:
                if (held < LookMs) { _frame.Request(); return 0; }
                Ask(() =>
                {
                    hand.Looked = true;
                    if (over.Over == TouchOver.Slot && over.Box != _shownBox) return;
                    PointAt(over.Over == TouchOver.Team, over.Index);
                    _canvas.InvalidateSurface();
                });
                return 0;
            default: return 0;
        }

        // Never from inside a picture being painted.
        void Ask(Action act)
        {
            hand.Asked = true;
            Dispatcher.Dispatch(() =>
            {
                hand.Asked = false;
                if (ReferenceEquals(_hand, hand) && hand.Over == over) act();
            });
        }
    }

    private int PartyCount => Team().Count(m => m is not null);

    /// <summary>The one at a place, or null.</summary>
    private SlotSummary? At(int box, int slot) => _viewModel.AllSlots.FirstOrDefault(x => (x.Box, x.Slot) == (box, slot)) is { Species: not null } there ? there : null;

    private static string NameOf(SlotSummary who)
    {
        if (who.IsEgg) return "the Egg";
        if (who.Nickname is { Length: > 0 } name) return name;
        var names = IPlatformApplication.Current?.Services.GetService<IGameDataService>()?.SpeciesNames ?? [];
        return who.Species is int species && species < names.Count ? names[species] : $"#{who.Species}";
    }

    private int FreeIn(int box) => SlotsOf(box).Count(x => x.Species is null);

    /// <summary>The party's only member can't go to an empty slot.</summary>
    private bool LastOfParty((int Box, int Slot) home, int box, int slot) =>
        home.Box == -1 && box >= 0 && PartyCount == 1 && (At(box, slot) is not { } there || there.Also == new SlotRef(-1, home.Slot));

    /// <summary>What letting go here does, in place of a name; null where it says nothing of its own.</summary>
    private string? TitleOver(SaveScene s)
    {
        var count = _viewModel.MarkedCount;
        var resting = _groupHeld ? $"Place {count}" : _viewModel.CarriedSummary is { } carried ? $"Place {NameOf(carried)}" : null;
        if (_hand is not { } hand) return resting;
        if (hand.Over is not { } over) return "Put back";
        var home = _groupHeld ? default : _viewModel.CarrySource ?? default;
        switch (over.Over)
        {
            case TouchOver.Before: return "Box before";
            case TouchOver.After: return "Next box";
            case TouchOver.Name: return _map ? "Put back" : "All boxes";
            case TouchOver.Act: return over.Choice switch
            {
                "release" => "Release", "bank" => "To the Bank", "game" => "To another game", "copy" => "Copy",
                "park" => "To the Poképark", "call" => "Call it back", _ => "Put back",
            };
            case TouchOver.Box when _groupHeld:
                var free = FreeIn(over.Index);
                return free >= count ? $"To box {over.Index + 1}" : free == 0 ? $"Box {over.Index + 1} is full" : $"Only {free} free there";
            case TouchOver.Box: return over.Index == home.Box ? "Put back" : FreeIn(over.Index) == 0 ? $"Box {over.Index + 1} is full" : $"To box {over.Index + 1}";
            case TouchOver.Team when _groupHeld: return "Only one at a time";
            case TouchOver.Slot when _groupHeld:
                return hand.Looked && s.Trades.Count > 0 ? s.Trades.Count == 1 ? $"Swap with {s.Trades[0].Name}" : $"Swap with {s.Trades.Count}" : $"Place {count} here";
        }
        var to = (Box: over.Over == TouchOver.Team ? -1 : _shownBox, Slot: over.Index);
        if (to == home) return "Put back";
        if (LastOfParty(home, to.Box, to.Slot)) return "Your party needs one";
        var there = At(to.Box, to.Slot);
        if (there is not null) return $"Swap with {NameOf(there)}";
        return to.Box == -1 ? home.Box >= 0 ? "Into your party" : "Last in your party" : $"Row {to.Slot / Dial.ColumnsOf(s.Slots.Count) + 1}, slot {to.Slot % Dial.ColumnsOf(s.Slots.Count) + 1}";
    }

    private void HeldCard(TouchArt a, SaveScene s)
    {
        var title = TitleOver(s);
        if (_groupHeld)
        {
            var aimed = _hand is null || _hand is { Looked: true, Over.Over: TouchOver.Slot };
            if (aimed && s.Trades.Count > 0) _dial.TouchTrades(a, s, title ?? "", _hand is null ? () => SetDownAsync().Observe("box", ReportScreenError) : null);
            else _dial.TouchMarks(a, Marks(), s.Bdsp, false, static () => { }, static () => { }, title ?? "");
            return;
        }
        // Who stands under the finger, else the one in it.
        var over = _hand?.Over;
        var met = _hand is { Looked: true } && over is { Over: TouchOver.Slot or TouchOver.Team } && _shown is not null
            && _shownAt == (over.Value.Over == TouchOver.Team ? -1 : _shownBox, over.Value.Index) && At(_shownAt.Box, _shownAt.Slot) is not null;
        if ((met ? _shown : _heldFile ?? _shown) is not { } mon)
        {
            a.Panel(SaveDial.HeadFoot);
            if (title is not null) a.NamePlate(title, a.P.Card + 14, a.P.Before(20, 20) - a.P.Card);
            return;
        }
        FileCard(a, s with { Shown = mon, Pending = met && _shownPending }, title, new());
    }

    // The same places as the wheel of one Pokémon has them, for whoever is in hand.
    private IReadOnlyList<TouchSlice> Holding()
    {
        var over = _hand?.Over is { Over: TouchOver.Act } at ? at.Choice : "";
        TouchSlice Of(string word, string icon, string choice, TouchLook look = TouchLook.Cold) => new(word, icon, () => ActOnHeld(choice), look)
        {
            Tag = look == TouchLook.Off ? null : new TouchSpot(TouchOver.Act, Choice: choice), Hot = over == choice,
        };
        var visits = !_groupHeld && _viewModel.CarrySource is { } home
            && IPlatformApplication.Current?.Services.GetService<PokeparkService>()?.VisitorAt(home.Box, home.Slot) is not null;
        return
        [
            Of("Release", "art_release", "release", TouchLook.Red),
            Of("Bank", "art_bank", "bank"), Of("Game", "px_game", "game"),
            visits ? Of("Call back", "art_park", "call") : Of("Park", "art_park", "park"),
            Of("Copy", "px_copy", "copy", Guard.Allows(SaveAction.Duplicate) ? TouchLook.Cold : TouchLook.Off),
            Of("Put back", "art_undo", "back"),
        ];
    }

    // ── Letting go ─────────────────────────────────────────────────────────

    /// <summary>Everything in hand goes back, and the page to where it was taken.</summary>
    private void PutBack((int Box, int Slot)? to = null, int? shown = null, bool joined = false)
    {
        var group = _groupHeld;
        var home = to ?? _viewModel.CarrySource;
        if (group)
        {
            (_groupHeld, _groupAwaitsRelease, _marking) = (false, false, true);
            _viewModel.Status = "";
        }
        if (_viewModel.CarrySource is not null) _viewModel.CancelCarry();
        if (home is { } place)
        {
            if (place.Box == -1 && shown is { } box && box != _shownBox) { _shownBox = box; RefreshLockedSlots(); }
            if ((_viewModel.BoxIndex, _viewModel.SelectedSlot) != place) _viewModel.JumpTo(place.Box, place.Slot);
            if (joined && _viewModel.IsMarked(place.Box, place.Slot)) _viewModel.UnmarkQuietly([place]);
        }
        _slide.Set(0);
        RepaintStorage();
    }

    private async Task LetFall(Hand hand, TouchSpot? over)
    {
        // Something else took it out of the hand meanwhile, or nothing is under it.
        if (hand.Group ? !_groupHeld : _viewModel.CarrySource != hand.Home) { _canvas.InvalidateSurface(); return; }
        void Back(string? why = null)
        {
            _map = false;
            PutBack(hand.Home, hand.Shown, hand.Joined && over is null);
            if (why is not null) _viewModel.Status = why;
        }
        if (over is not { } at) { Back(); return; }
        switch (at.Over)
        {
            case TouchOver.Slot when at.Box == _shownBox && at.Index < BoxSlots().Length:
                if (hand.Group)
                {
                    PointAt(false, at.Index);
                    // Let go before the page could say who would make room: it says so now, and the group stays in hand.
                    if (!hand.Looked && _viewModel.PlanDrop().Trades.Count > 0) { _canvas.InvalidateSurface(); return; }
                    await SetDownAsync();
                    return;
                }
                if (LastOfParty(hand.Home, at.Box, at.Index)) { Back("Your party needs at least one Pokémon."); return; }
                await PlaceAsync(false, at.Index, () => Back());
                return;
            case TouchOver.Team when hand.Group: Back("Move them into your party one at a time."); return;
            case TouchOver.Team: await PlaceAsync(true, at.Index, () => Back()); return;
            case TouchOver.Box: await ToBoxAsync(at.Index, Back); return;
            case TouchOver.Act:
                Back();
                Act(hand.Group, at.Choice);
                return;
            default: Back(); return;
        }
    }

    private async Task PlaceAsync(bool team, int slot, Action back)
    {
        if (_viewModel.CarrySource is not { } home) return;
        var to = (team ? -1 : _shownBox, slot);
        if (to == home) { back(); return; }
        PointAt(team, slot);
        // It goes where the cursor is: nowhere if that isn't the place let go over.
        if ((_viewModel.BoxIndex, _viewModel.SelectedSlot) != to) { back(); return; }
        _map = false;
        await DropAndRepaintAsync();
    }

    /// <summary>Into the first free slots of a box of the map.</summary>
    private async Task ToBoxAsync(int box, Action<string?> back)
    {
        var count = _viewModel.MarkedCount;
        var free = SlotsOf(box).FirstOrDefault(x => x.Species is null);
        if (_groupHeld)
        {
            if (free is null || FreeIn(box) < count) { back($"{SafeBoxName(box)} has no room for {count}."); return; }
            if (_viewModel.MarksEmptyTheParty(moving: true)) { back(PartyNeedsOne); return; }
            if (!_viewModel.OneList) TurnBox(box - _shownBox);
            (_map, _groupHeld) = (false, false);
            await _viewModel.BulkMoveAsync(_viewModel.OneList ? new SlotRef(0, 0) : new SlotRef(box, free.Slot));
            EndMarks();
            RepaintStorage();
            return;
        }
        if (_viewModel.CarrySource is not { } home) return;
        if (box == home.Box) { back(null); return; }
        if (free is null) { back($"{SafeBoxName(box)} is full."); return; }
        if (LastOfParty(home, box, free.Slot)) { back("Your party needs at least one Pokémon."); return; }
        _viewModel.JumpTo(box, free.Slot);
        await PlaceAsync(false, free.Slot, () => back(null));
    }

    /// <summary>The group goes down from the cursor on, with the pad's own rules: who stands there makes room.</summary>
    private async Task SetDownAsync()
    {
        if (!_groupHeld) return;
        if (_viewModel.MarksEmptyTheParty(moving: true) && _viewModel.PlanDrop().Trades.All(t => t.To.Box >= 0)) { PutBack(); _viewModel.Status = PartyNeedsOne; return; }
        _map = false;
        await DropGroupAsync();
    }

    /// <summary>In hand since Move: a tap sets it down. A group that would make others leave says so first; a second tap, or Swap, does it.</summary>
    private void PlaceTapped(bool team, int slot)
    {
        if (!_groupHeld)
        {
            if (_viewModel.CarrySource is { } home && LastOfParty(home, team ? -1 : _shownBox, slot)) { _viewModel.Status = "Your party needs at least one Pokémon."; return; }
            PlaceAsync(team, slot, () => PutBack()).Observe("box", ReportScreenError);
            return;
        }
        if (team) { _viewModel.Status = "Move them into your party one at a time."; return; }
        var again = !OnTeam && _viewModel.SelectedSlot == slot;
        PointAt(false, slot);
        if (again || _viewModel.PlanDrop().Trades.Count == 0) SetDownAsync().Observe("box", ReportScreenError);
    }

    private void ActOnHeld(string choice)
    {
        var group = _groupHeld;
        PutBack();
        Act(group, choice);
    }

    /// <summary>What the wheel does with who was in hand. They are back in their places by then: it is asked and done from there.</summary>
    private void Act(bool group, string choice)
    {
        if (choice == "copy") (group ? OpenMarkedMenuAsync("copy") : OpenOneMenuAsync("copy")).Observe("box", ReportScreenError);
        else if (group && choice switch { "release" => "Release", "bank" => "Move to Bank", "game" => "Move to another game…", "park" => "Send to Poképark", _ => null } is { } many) ActOnMarked(many);
        else if (!group && choice switch { "release" => "Release", "bank" => "Send to Bank", "game" => "Send to another game…", "park" => "Send to Poképark", "call" => "Retrieve from Poképark", _ => null } is { } one) Act(one);
    }
}
