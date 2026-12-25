
namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>The bag for two thumbs: a line an item, how many on the drum, and what is for the whole pouch over them.</summary>
    private sealed partial class BagWindow
    {
        // There is one of a key item, and nothing to count.
        private bool Keys => !_adding && Pouch.Name == "KeyItems";

        // What the item is has the card to itself: its number stands on the drum.
        protected override int NoteRows => 6;

        protected override bool Offers => !_adding && !Keys;

        protected override bool PlacedAside(string deed) => !_adding && (deed is "Add an item" or "Presets" || Keys && deed == "Throw away");

        // Add is a plate of the top line, not the page's one act.
        protected override int MainDeed => _adding ? base.MainDeed : -1;

        protected override void TouchTop(TouchArt a, EditScene s)
        {
            if (_adding) { base.TouchTop(a, s); return; }
            var x = 108f;
            void Put(string word, string icon, Action? act, bool on = false)
            {
                var end = MathF.Round(x + ChipArt.Measure(word) + 60);
                a.Button(ToolPieces.Strip(x, end - 3), word, icon, act, on ? TouchLook.Lit : act is null ? TouchLook.Off : TouchLook.Cold);
                x = end;
            }
            Put("Add", "px_create", DeedNamed("Add an item"));
            Put(_sought.Length > 0 ? ChipArt.Fit(_sought, 90) : "Search", "art_search", Doing(SeekAsync), _sought.Length > 0);
            Put("Presets", "art_preset", DeedNamed("Presets"));
        }

        private async Task SeekAsync()
        {
            // The same plate takes the search off again.
            if (_sought.Length > 0) _sought = "";
            else if (await TextPopup.ShowLineAsync(_host, "Search", "Part of the item's name", "", confirm: "Search") is { } typed) _sought = typed.Trim();
            else return;
            (_row, _cursor, _spot) = (0, "i0", "i0");
        }

        protected override void TouchCard(TouchArt a, EditScene s)
        {
            base.TouchCard(a, s);
            // What throws it away stands alone, far from everything the thumb goes to.
            if (!Keys || Chosen is null) return;
            a.Button(TouchPage.Band(_ => a.P.Width - 132, _ => a.P.Width - 8, 6, 48), "Throw away", "px_clear", DeedNamed("Throw away"), TouchLook.Red);
        }
    }
}
