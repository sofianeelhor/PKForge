using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// Picking up by touch in the Bank, with the save page's own rules. A finger that rests on a Pokémon takes it (or
// every one that is chosen) and the page says at each moment what letting go does; Move, at the right, puts it in
// hand for a tap to set down. Whatever ends the touch without a place under it puts everything back where it was.
public sealed partial class BankPage
{
    private const float TurnMs = 650, MapMs = 350, LookMs = 90;

    /// <summary>A finger with somebody in it.</summary>
    private sealed class Grasp(BankPage page) : ITouchGrip
    {
        public TouchSpot? Over { get; private set; }
        public long Since { get; set; }
        /// <summary>The cursor followed it there: the file tells of who stands there, and who makes room.</summary>
        public bool Looked { get; set; }
        /// <summary>What it waited for is on its way.</summary>
        public bool Asked { get; set; }

        public void Go(TouchSpot? over)
        {
            if (over == Over) return;
            var seen = Looked;
            (Over, Since, Looked) = (over, Environment.TickCount64, false);
            // The file is the held one's again.
            if (seen) page.LookAtHand();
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
            if (!ReferenceEquals(page._grasp, this)) return;
            Go(page._board?.TagAt(at) as TouchSpot?);
            page._grasp = null;
            page.LetFall(this, cut ? null : Over);
        }
    }

    private Grasp? _grasp;
    /// <summary>Where those in hand were taken, and the group the boxes were then kept to; whether they were chosen ones, the one under the finger the last of them.</summary>
    private (int Box, int Slot, string? Scope) _home;
    private bool _manyHeld, _joined;
    // The held one's file: the card shows it wherever nobody else is under the finger.
    private (Guid Id, MonSummary Summary)? _heldFile;

    private Grasp? PickUp(int slot)
    {
        if (_grasp is not null || _hand.Count > 0 || EntryAt(slot) is not { } entry) return null;
        if (RefuseLocked(entry.Box)) return null;
        CloseMenu();
        _joined = Many && _marked.Add((entry.Box, entry.Slot));
        if (!Lift(slot)) return null;
        CloseMap();
        return _grasp = new(this);
    }

    /// <summary>Takes who is at a slot in hand, or every chosen one.</summary>
    private bool Lift(int slot)
    {
        (_home, _manyHeld) = ((_boxIndex, slot, _groupScope), Many);
        _selectedSlot = slot;
        _zone = BankZone.Box;
        if (_panelFor is { } id && _panelSummary is { } known) _heldFile = (id, known);
        _boxViewModel.Status = _quietStatus ?? "";
        Grab(_manyHeld ? Selection() : EntryAt(slot) is { } one ? [one] : []);
        if (_hand.Count == 0) (_manyHeld, _joined) = (false, false);
        return _hand.Count > 0;
    }

    /// <summary>What is only known of those in hand while they are.</summary>
    private void ForgetHand() => (_manyHeld, _joined, _heldFile) = (false, false, null);

    private void LookAtHand()
    {
        RequestPanelSummary();
        RepaintGrid();
    }

    // ── While it is held ───────────────────────────────────────────────────

    /// <summary>What waiting there does, once it has waited long enough. Returns how long it has, over an arrow, from 0 to 1.</summary>
    private float Follow(TouchBoard board)
    {
        if (board.Finger is not { } finger) return 0;
        if (_map && (_grasp is not null || _boxHeld is not null) && board.Page is { } p && _chip.LeanOf(p) is var l && finger.X > l.E(finger.Y) && finger.X < l.Width - 80)
        {
            // Near an end of the map it goes on by itself.
            var way = finger.Y < BankChip.MapTop + 30 ? -1 : finger.Y > p.Height - 40 ? 1 : 0;
            if (way == 0) _edgeSince = 0;
            else if (_edgeSince == 0) _edgeSince = Environment.TickCount64;
            else if (Environment.TickCount64 - _edgeSince > 200) MapSheet.Set(MapSheet.Offset + way * 4);
            if (way != 0) _frame.Request();
        }
        else _edgeSince = 0;
        if (_boxHeld is { } box) box.Over = board.TagAt(finger) is TouchSpot { Over: TouchOver.Box } tile ? tile.Index : -1;
        if (_grasp is not { } hand) return 0;
        // The page may have moved under a finger that rests.
        hand.Go(board.TagAt(finger) as TouchSpot?);
        if (hand.Asked) return 0;
        var held = Environment.TickCount64 - hand.Since;
        if (hand.Over is not { } over) return 0;
        switch (over.Over)
        {
            case TouchOver.Before or TouchOver.After when Neighbour(over.Over == TouchOver.After ? 1 : -1) is not null:
                _frame.Request();
                if (held < TurnMs) return held / TurnMs;
                Ask(() => { TurnTouched(over.Over == TouchOver.After ? 1 : -1); hand.Since = Environment.TickCount64; });
                return 1;
            case TouchOver.Name when !_map:
                _frame.Request();
                if (held >= MapMs) Ask(OpenMap);
                return 0;
            case TouchOver.Slot when !hand.Looked:
                if (held < LookMs) { _frame.Request(); return 0; }
                Ask(() =>
                {
                    if (over.Box != _boxIndex) return;
                    hand.Looked = true;
                    _selectedSlot = over.Index;
                    LookAtHand();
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
                if (ReferenceEquals(_grasp, hand) && hand.Over == over) act();
            });
        }
    }

    private long _edgeSince;

    private int FreeIn(int box) => IBankService.SlotsPerBox - ((uint)box < (uint)_boxes.Count ? _boxes[box].Count : 0);

    private static string BoxWord(int box) => $"box {box + 1:00}";
    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>What letting go here does, in place of a name.</summary>
    private BankSaid TitleOver(BankScene s)
    {
        var count = _hand.Count;
        var resting = Say(_manyHeld ? $"Place {count}" : count > 0 ? $"Place {NameOf(_hand[0])}" : "");
        if (_grasp is not { } hand) return resting;
        if (hand.Over is not { } over) return Say("Put back");
        switch (over.Over)
        {
            case TouchOver.Before: return Say(Neighbour(-1) is null ? "Put back" : "Box before");
            case TouchOver.After: return Say(Neighbour(1) is null ? "Put back" : "Next box");
            case TouchOver.Name: return Say(_map ? "Put back" : "All boxes");
            case TouchOver.Act: return Say(over.Choice switch
            {
                "release" => "Release", "export" => "Export", "game" => "To a game", "park" => "To the Poképark", "copy" => "Copy", _ => "Put back",
            });
            case TouchOver.Box:
                var moving = _hand.Count(e => e.Box != over.Index);
                var free = FreeIn(over.Index);
                return Say(moving == 0 ? "Put back" : IsLocked(over.Index) ? $"{Capital(BoxWord(over.Index))} is locked" : free >= moving ? $"To {BoxWord(over.Index)}"
                    : free == 0 ? $"{Capital(BoxWord(over.Index))} is full" : $"Only {free} free there");
            case TouchOver.Slot when IsLocked(_boxIndex): return Say("This box is locked");
            case TouchOver.Slot when _manyHeld:
                return hand.Looked && s.Trading.Count > 0 ? new("Swap with", s.Trading.Count == 1 ? s.Trading[0].Name : $"{s.Trading.Count}") : Say($"Place {count} here");
            case TouchOver.Slot:
                if (_boxIndex == _hand[0].Box && over.Index == _hand[0].Slot) return Say("Put back");
                return EntryAt(over.Index) is { } there ? new("Swap with", NameOf(there)) : Say($"Row {over.Index / Columns + 1}, slot {over.Index % Columns + 1}");
            default: return Say("Put back");
        }

        static BankSaid Say(string words) => new("", words);
    }

    private void HeldCard(TouchArt a, BankLean l, BankScene s)
    {
        var said = TitleOver(s);
        if (!_manyHeld) { _chip.TouchFile(a, l, s, said, null, new(), SpriteSheet, false); return; }
        var title = said.Small.Length > 0 ? $"{said.Small} {said.Big}" : said.Big;
        if (s.Trading.Count > 0) _chip.TouchTrades(a, l, s.Trading, title, _grasp is null ? SetDown : null);
        else _chip.TouchMany(a, l, s.Hand, s.Hand.Count, title, null, false);
    }

    // The same places as one Pokémon's own column has them, for whoever is in hand.
    private IReadOnlyList<TouchSlice> Holding()
    {
        var over = _grasp?.Over is { Over: TouchOver.Act } at ? at.Choice : "";
        TouchSlice Of(string word, string icon, string choice, TouchLook look = TouchLook.Cold) => new(word, icon, () => ActOnHeld(choice), look)
        {
            Tag = look == TouchLook.Off ? null : new TouchSpot(TouchOver.Act, Choice: choice), Hot = over == choice,
        };
        return
        [
            Of("Release", "art_release", "release", TouchLook.Red),
            Of("Export", "art_export", "export"),
            Of("Game", "px_game", "game"),
            Of("Park", "art_park", "park"),
            Of("Copy", "px_copy", "copy", Allowed(SaveAction.Duplicate) ? TouchLook.Cold : TouchLook.Off),
            Of("Put back", "art_undo", "back"),
        ];
    }

    // ── Letting go ─────────────────────────────────────────────────────────

    /// <summary>Everything in hand goes back, and the page to where it was taken.</summary>
    /// <param name="cut">The touch was cut short: one that only joined the others as it was taken leaves them again.</param>
    private void PutBack(string? why = null, bool cut = false)
    {
        if (_hand.Count == 0) return;
        _hand.Clear();
        if (cut && _joined) _marked.Remove((_home.Box, _home.Slot));
        if (_manyHeld) _selecting = true;
        ForgetHand();
        CloseMap();
        _glide.Set(0);
        (_groupScope, _boxIndex, _selectedSlot) = (_home.Scope, Math.Clamp(_home.Box, 0, _bank.BoxCount - 1), _home.Slot);
        ChangeBox(0);
        if (why is { Length: > 0 }) _boxViewModel.Status = why;
    }

    private void LetFall(Grasp hand, TouchSpot? over)
    {
        // Something else took it out of the hand meanwhile.
        if (_hand.Count == 0) { RepaintGrid(); return; }
        if (over is not { } at) { PutBack(cut: true); return; }
        switch (at.Over)
        {
            case TouchOver.Slot when at.Box == _boxIndex && (uint)at.Index < IBankService.SlotsPerBox:
                _selectedSlot = at.Index;
                // Let go before the page could say who would make room: it says so now, and the group stays in hand.
                if (_manyHeld && !hand.Looked && Drop().Trades.Count > 0) { LookAtHand(); return; }
                PlaceAt(at.Index);
                return;
            case TouchOver.Box: PlaceIn(at.Index); return;
            case TouchOver.Act: ActOnHeld(at.Choice); return;
            default: PutBack(); return;
        }
    }

    /// <summary>In the open box, from a slot on; whoever can't be set down goes back, with the reason.</summary>
    private void PlaceAt(int slot)
    {
        if (!_manyHeld && (_boxIndex, slot) == (_hand[0].Box, _hand[0].Slot)) { PutBack(); return; }
        _selectedSlot = slot;
        SetDown();
    }

    private void SetDown()
    {
        if (_hand.Count == 0) return;
        PutDown();
        if (_hand.Count > 0) { PutBack(_boxViewModel.Status); return; }
        SetFree();
    }

    private void SetFree()
    {
        ForgetHand();
        _selecting = false;
        CloseMap();
        RepaintGrid();
    }

    /// <summary>Into the first free slots of a box of the map.</summary>
    private void PlaceIn(int box)
    {
        var ids = _hand.Where(e => e.Box != box).Select(e => e.Id).ToList();
        if (ids.Count == 0) { PutBack(); return; }
        if (IsLocked(box)) { PutBack(BankBoxLocks.Refusal(box)); return; }
        try
        {
            var places = BankPlacement.FromCursor(ids, box, 0, _bank.GetAll());
            if (places.Count < ids.Count) { PutBack(ids.Count == 1 ? $"{Capital(BoxWord(box))} is full." : $"{Capital(BoxWord(box))} has no room for {ids.Count}."); return; }
            _bank.Place(places);
            _selectedSlot = places[0].Slot;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            PutBack(ErrorText.Plain(error));
            return;
        }
        _hand.Clear();
        _marked.Clear();
        _anchor = null;
        SetFree();
        ChangeTo(box);
    }

    /// <summary>In hand since Move: a tap sets it down. A group that would make others leave says so first; a second tap, or Swap, does it.</summary>
    private void PlaceTapped(int slot)
    {
        var again = _selectedSlot == slot;
        _selectedSlot = slot;
        if (!_manyHeld || again || Drop().Trades.Count == 0) PlaceAt(slot);
        else LookAtHand();
    }

    /// <summary>They are back in their places first: what is asked is asked and done from there.</summary>
    private void ActOnHeld(string choice)
    {
        var many = _manyHeld;
        PutBack();
        if (choice == "back") return;
        if (many) ActOnMarked(choice switch { "release" => "Release from bank…", "export" => "Export", "game" => "Send to a game…", "park" => "Send to Poképark", _ => "Duplicate" });
        else if (choice is "export" or "copy") Do(() => OpenOneAsync(choice));
        else Act(choice switch { "release" => "Release from bank", "game" => "Send to game…", _ => "Send to Poképark" });
    }
}
