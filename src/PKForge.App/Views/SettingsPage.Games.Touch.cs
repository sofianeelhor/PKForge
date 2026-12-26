using PKForge.App.ViewModels;
using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

// Settings › Games: the ways in, what is linked with its own way out, and what to try when a save is missing.
internal sealed partial class SettingsPage
{
    private void Games(LeanSheet s)
    {
        var (a, t) = (s.A, DialTone.Current);
        var waiting = _home.ToRelink;
        // A third way in, only on a device the data was brought to.
        var w = (s.End(32) - X) / (waiting > 0 ? 3 : 2);
        s.Act(X, X + w - 3, 4, 60, "px_link", "Link an emulator", Do(SettingsDeed.Link), look: TouchLook.Lit, large: true);
        s.Act(X + w, waiting > 0 ? X + 2 * w - 3 : s.Out, 4, 60, "px_file", "Open a save file", Then(SettingsDeed.OpenFile), large: true);
        if (waiting > 0) s.Act(X + 2 * w, s.Out, 4, 60, "px_unlink", $"Folders to link again ({waiting})", Do(SettingsDeed.Relink));

        var roots = _home.Roots;
        a.Text("Linked storage", LeanSheet.Q(X, 74) + 8, s.V(75), TouchArt.Soft, shade: t.Shade);
        if (roots.Count == 0)
        {
            s.Plate(X, s.Out, 85, 224, TouchLook.Read, null, LeanSheet.Bed with { Line = null, Width = 0 });
            var (l, r) = s.Seen(X, s.Out, 154);
            a.Text("Nothing linked yet", (l + r) / 2, s.V(154), TouchArt.Soft, 24, SKTextAlign.Center, t.Shade);
        }

        if (_home.Folder is { } folder)
            s.Act(X, s.Out, 232, 288, "art_folder", "PKForge folder", Do(SettingsDeed.Folder), folder.Line, large: true, aside: folder.Name);
        else
            s.Act(X, s.Out, 232, 288, "art_folder", "PKForge folder", Do(SettingsDeed.Folder), "A synced copy of your Bank, photos and saves.", large: true, aside: "Choose…");

        var hidden = _home.Hidden;
        w = (s.End(321) - X) / 3;
        s.Act(X, X + w * 0.86f - 3, 296, 346, "px_refresh", "Rescan games", Then(SettingsDeed.Rescan), iconScale: 2);
        s.Act(X + w * 0.86f, X + w * 1.74f - 3, 296, 346, "px_show", hidden > 0 ? $"Hidden saves ({hidden})" : "No hidden saves", hidden > 0 ? Do(SettingsDeed.Hidden) : null, iconScale: 2);
        s.Act(X + w * 1.74f, s.Out, 296, 346, "px_report", "Scan report", Do(SettingsDeed.Report), "To send us when a save is missing.", iconScale: 2);
    }

    // ── What is linked ─────────────────────────────────────────────────────

    private readonly ShelfGrip _shelf = new();

    /// <summary>What is linked, side by side: more than the row holds slide under the finger.</summary>
    private void Linked(TouchArt a)
    {
        var roots = _home.Roots;
        if (roots.Count == 0) return;
        const float y0 = 85, y1 = 224, cut = 180;
        var s = new LeanSheet(a);
        var count = roots.Count + (roots.Count > 1 ? 1 : 0);
        var room = s.End((y0 + y1) / 2) - X;
        var shown = Math.Clamp(count, 2, MathF.Max(5, MathF.Floor(room / 104)));
        // The next one shows a part of itself: there is more.
        var wide = count > shown ? room / (shown - 0.4f) : room / shown;
        _shelf.Most = MathF.Max(0, count * wide - room - 6);
        var off = _shelf.Off = Math.Clamp(_shelf.Off, 0, _shelf.Most);
        var bar = _shelf.Most > 0;
        if (bar) a.Grip([.. s.Para(X, s.Out, y0, y1)], _shelf);
        if (bar) a.Cut(s.V(y0 - 2), s.V(y1 + 2));
        _shelf.Moved = Board.Redraw;
        a.Layer("linked", (_version, off), b =>
        {
            var r = new LeanSheet(b);
            using var room = DialArt.Path(r.Para(X, r.Out, y0 - 2, y1 + 2));
            b.A.Canvas.Save();
            b.A.Canvas.ClipPath(room);
            for (var i = 0; i < count; i++)
            {
                var x0 = X + i * wide - off;
                if (x0 > r.Width || x0 + wide < X) continue;
                Unit(r, i < roots.Count ? roots[i] : null, MathF.Max(X, x0), !bar && i == count - 1 ? r.Out : x0 + wide - 3, x0, x0 + wide - 3, y0, cut, y1);
            }
            b.A.Canvas.Restore();
        }, new(LeanSheet.Q(X, y1) - 4, s.V(y0) - 4, s.Width, s.V(y1) + 4));
        if (bar)
        {
            var x = X + (room - room * room / (count * wide)) * (off / _shelf.Most);
            a.A.Plate(s.Para(x, x + room * room / (count * wide), 226, 229), DialPlate.Flat(DialTone.Current.Value));
        }
    }

    /// <summary>One of them: its emulator and its folder, its way out at its foot. None: all of them.</summary>
    private void Unit(LeanSheet s, WatchedRoot? root, float seen0, float seen1, float x0, float x1, float y0, float cut, float y1)
    {
        var (a, t) = (s.A, DialTone.Current);
        s.Plate(seen0, seen1, y0, cut - 2, TouchLook.Read, null, LeanSheet.Bed with { Line = null, Width = 0 });
        var room = x1 - x0 - 14;
        float Middle(float y) { var l = LeanSheet.Q(x0, y); return seen1 > x1 ? (l + MathF.Min(LeanSheet.Q(x1, y), s.Width - 2)) / 2 : (l + LeanSheet.Q(x1, y)) / 2; }
        s.Emblem(root is null ? "px_sdcard" : AddGamesPage.IconOf(root.Kind), Middle(y0 + 32), y0 + 32, t.ColdInk, root is null ? 32 : 44);
        var name = root is null ? "All folders" : root.Kind == EmulatorKind.LinkedFile ? "Linked file" : SaveDescriptions.EmulatorName(root.Kind);
        var folder = root?.DisplayName ?? "";
        a.Text(ChipArt.Fit(name, room), Middle(y0 + 68), s.V(y0 + (folder.Length > 0 ? 66 : 72)), t.Rim, align: SKTextAlign.Center, shade: t.Shade);
        if (folder.Length > 0) a.Text(ChipArt.Fit(folder, room), Middle(y0 + 82), s.V(y0 + 82), TouchArt.Soft, align: SKTextAlign.Center, shade: t.Shade);
        s.Plate(seen0, seen1, cut, y1, TouchLook.Cold, root is null ? Do(SettingsDeed.UnlinkAll) : Do(SettingsDeed.Unlink, root));
        a.Text(root is null ? "Unlink all" : root.Kind == EmulatorKind.LinkedFile ? "Forget" : "Unlink", Middle((cut + y1) / 2), s.V((cut + y1) / 2) + 1, t.ColdInk, align: SKTextAlign.Center, shade: t.Shade);
    }

    /// <summary>A row wider than the page, moved sideways: it stays where the finger leaves it.</summary>
    private sealed class ShelfGrip : ITouchGrip
    {
        private float _was, _from;
        public float Off { get; set; }
        public float Most { get; set; }
        public Action? Moved { get; set; }

        public bool Down(SKPoint at) { (_was, _from) = (Off, at.X); return false; }
        public bool Take(SKPoint from, SKPoint to) => MathF.Abs(to.X - from.X) > MathF.Abs(to.Y - from.Y);
        public void Move(SKPoint to)
        {
            Off = Math.Clamp(_was + _from - to.X, 0, Most);
            Moved?.Invoke();
        }
        public void Let(SKPoint at, SKPoint speed, bool cut) { }
    }
}
