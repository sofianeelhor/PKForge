using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>The batch editor for two thumbs: every operation in sight with its switch, and beside them who changes, before anything is written.</summary>
    private sealed partial class BatchWindow
    {
        private TouchList? _who;
        private WheelRail? _whoRail;
        private IReadOnlyList<EntityDetail>? _whoOf;

        private static readonly (int Spread, string Word)[] SpreadWords = [(1, "Atk Spe"), (2, "SpA Spe"), (3, "HP Def"), (4, "HP SpD"), (5, "Zero")];

        private const float OpsTop = 47;

        protected override void Closing() => _who?.Free();

        // From the middle to the screen's side: there is no right wheel here.
        private static float Sheet(TouchPage p) => p.Card + 32;

        protected override void PaintTouch(TouchArt a, EditScene s)
        {
            a.Ground();
            PaintWho(a);
            PaintOps(a);
            var x = a.Title("Batch", 108, 80) + 6;
            a.Tabs(x, MathF.Min(x + _scopes.Count * 100, Sheet(a.P) - 34), [.. _scopes.Select(o => o.Label)], _scope, to => Safely(() =>
            {
                if (to == _scope) return;
                SetScope(to);
                Build();
            }));
            TouchLeft(a, s);
            a.Back(GoesBack);
        }

        // The operation as the player saw it: on when it was off, and the other way.
        private Action Flip(int op) => () => Safely(() =>
        {
            (_cursor, _spot) = ($"o{op}", $"o{op}");
            Toggle(op, 1);
            Build();
        });

        private Action Spread(int spread) => () => Safely(() =>
        {
            (_cursor, _spot) = ($"o{Evs}", $"o{Evs}");
            _spread = _spread == spread ? 0 : spread;
            Work();
            Build();
        });

        private void PaintOps(TouchArt a)
        {
            var p = a.P;
            var pitch = MathF.Min(108, MathF.Floor((p.Height - 1 - OpsTop) / 5));
            var tall = pitch - TouchPage.Gap;
            Func<float, float> left = y => Parts.Left + 1 + p.E(y), right = y => p.Card + 18 + p.E(y);
            void Op(TouchArt b, int row, int column, int op, string icon, string name, string value, bool none = false)
            {
                var y = OpsTop + row * pitch;
                var shape = ToolPieces.Column(left, right, column, 2, y, y + tall);
                if (none)
                {
                    var t = DialTone.Current;
                    b.A.Plate(shape, new(t.Dark, t.Dark, t.Line, 1));
                    var at = TouchArt.Across(shape, y + tall / 2).Left;
                    SaveDial.Icon(b.A, icon, at + 26, y + tall / 2, t.Faint, 5 / 3f);
                    b.A.Text(name, at + 52, y + tall / 2 - 10, t.Faint);
                    b.A.Text(value, at + 48, y + tall / 2 + 10, t.Faint);
                    return;
                }
                b.Field(shape, name, value, op == Expert ? () => Safely(() => { (_cursor, _spot) = ($"o{Expert}", $"o{Expert}"); Run(ExpertAsync); }) : Flip(op), IsOn(op), icon, op == Expert ? 0 : 44);
                if (op != Expert) b.Chip(TouchArt.Across(shape, y + 15).Right - 6, y + 15, IsOn(op));
            }
            a.Layer("ops", (string.Join(',', _on), _spread, _expert, p.Height), b =>
            {
                Op(b, 0, 0, Level, "px_level", "Level", "100");
                Op(b, 0, 1, Ivs, "ivs", _caps.IvMax == 15 ? "DVs" : "IVs", $"{_caps.IvMax} each");
                Op(b, 2, 0, Heal, "px_heal", "Heal", "PP Max");
                Op(b, 2, 1, Friend, "art_friendship", "Friendship", "255");
                Op(b, 3, 0, Names, "px_rename", "Nicknames", "Take off");
                Op(b, 3, 1, Items, "art_helditems", "Held items", "Take off");
                Op(b, 4, 0, Expert, "px_code", "Your own lines", _expert.Count == 0 ? "None" : _expert.Count == 1 ? "1 line" : $"{_expert.Count} lines");
                Op(b, 4, 1, Train, "px_train", "Hyper Training", _hyperTraining ? "If legal" : "Not in this game", !_hyperTraining);
                PaintSpreads(b, left, right, OpsTop + pitch, tall);
            });
        }

        private void PaintSpreads(TouchArt a, Func<float, float> left, Func<float, float> right, float y, float tall)
        {
            var t = DialTone.Current;
            var m = y + tall / 2;
            var at = left(m) + 27;
            SaveDial.Icon(a.A, "art_stats", at, m - 19, t.ColdInk, 1);
            a.A.Text("EVs", at, m - 3, t.ColdInk, align: SKTextAlign.Center, shade: t.Shade);
            a.Chip(at + 20, m + 16, _spread > 0);
            // Their switch takes the spread off.
            if (_spread > 0) a.Hit(TouchPage.Band(v => left(v), v => left(v) + 51, y, y + tall), Spread(_spread));
            for (var i = 0; i < SpreadWords.Length; i++)
            {
                var (spread, word) = SpreadWords[i];
                var shape = ToolPieces.Column(v => left(v) + 54, right, i, SpreadWords.Length, y, y + tall);
                var look = _spread == spread ? TouchLook.Lit : TouchLook.Cold;
                a.A.Plate(shape, TouchArt.PlateOf(look), shadow: _spread == spread);
                var words = word.Split(' ');
                for (var j = 0; j < words.Length; j++)
                {
                    var at0 = m + 1 + (j - (words.Length - 1) / 2f) * 17;
                    a.A.Text(words[j], ToolPieces.MiddleAt(shape, at0), at0, TouchArt.InkOf(look), align: SKTextAlign.Center, shade: t.Shade);
                }
                a.Hit(shape, Spread(spread));
            }
        }

        private void PaintWho(TouchArt a)
        {
            var (p, t) = (a.P, DialTone.Current);
            var left = Sheet(p);
            var plan = Plan();
            var stay = _mons.Count - _changing;
            var wide = 142f;
            a.Layer("who", (_mons.Count, _changing, plan.Count > 0, _status, left), b =>
            {
                b.Panel(48, false, left);
                var x = left + p.E(24) + 14;
                var room = p.Width - wide - 8 - x;
                var title = plan.Count == 0 ? $"{_mons.Count} Pokémon" : $"{_changing} change";
                var small = plan.Count == 0 || stay == 0 ? "" : stay == 1 ? "1 stays" : $"{stay} stay";
                b.Title(title, x, room, small);
            }, new(left - 80, 0, p.Width + 1, p.Height + 1));
            a.Button(ToolPieces.Strip(p.Width - wide - 2, p.Width - 14), "Keep as preset", "art_preset", DeedNamed("Keep as a preset"), plan.Count == 0 ? TouchLook.Off : TouchLook.Cold);
            var foot = p.Height - 56;
            // Why nothing can be done, or what was just done.
            if (_status.Length > 0)
            {
                var lines = TouchArt.Words(_status, p.Width - left - 40, 3).ToList();
                foot -= lines.Count * 15 + 4;
                for (var i = 0; i < lines.Count; i++) a.A.Text(lines[i], left + 20 + p.E(foot + 9 + i * 15), foot + 11 + i * 15, t.Best, shade: t.Shade);
            }
            if (_order.Count == 0) a.A.Text("Nobody here.", left + 24, 80, t.Value);
            else
            {
                var shown = At("o") is { } f && IsOn(f) ? f : Enumerable.Range(0, Expert + 1).FirstOrDefault(IsOn, -1);
                var said = shown >= 0 ? LinesOf(shown) : [];
                var scrolls = _order.Count * 43 > foot - 51;
                var right = p.Width - 5;
                var rows = new TouchRows(left + 2, right + 100, 51, foot, _order.Count, 43, i => (_order, i, shown, _spread, _expert), (b, i, y) => PaintChange(b, ChangeOf(_order[i], said), i, y, left, right - (scrolls ? TouchList.ThumbRoom : 0)));
                _who ??= new(_host.Dispatcher);
                if (!ReferenceEquals(_whoOf, _order)) _who.Set(0);
                _whoOf = _order;
                _who.Paint(a, rows);
                (_whoRail ??= new(_who)).Paint(a, rows, _ => right);
            }
            a.Ends("Undo", plan.Count == 0 ? null : () => Safely(() =>
            {
                Array.Clear(_on);
                (_spread, _expert) = (0, []);
                Work();
                Build();
            }), "Apply", _changing == 0 ? null : DeedNamed($"Change {_changing}"), wheel: false, left: left);
        }

        private void PaintChange(TouchArt a, EditChange change, int i, float y, float left, float right)
        {
            var (p, t) = (a.P, DialTone.Current);
            var m = y + 21;
            if (i % 2 == 0) a.A.Plate(TouchPage.Band(v => left + 2 + p.E(v), _ => right, y, y + 43, 0), DialPlate.Flat(t.Dark));
            var x = left + p.E(m);
            if (change.Look is { } look) _dial.Small(a, look, x + 34, m);
            var changes = change.After != change.Before;
            var end = right - 8;
            if (changes)
            {
                // The level's own word is said once.
                var after = change.After.StartsWith("Lv. ", StringComparison.Ordinal) ? change.After[4..] : change.After;
                var (word, size) = TouchArt.Sized(after, 84);
                a.A.Text(word, end, m + 1, t.Rim, size, SKTextAlign.Right, t.Shade);
                end -= MathF.Max(40, ChipArt.Measure(word, size)) + 12;
                ToolPieces.Becomes(a, end - 6, m, t.Edge);
                end -= 14;
            }
            a.A.Text(ChipArt.Fit(change.Before, 76), end, m + 1, changes ? TouchArt.Soft : t.Faint, align: SKTextAlign.Right);
            end -= MathF.Min(76, ChipArt.Measure(change.Before)) + 8;
            a.A.Text(ChipArt.Fit(change.Name, end - x - 64), x + 64, m + 1, changes ? t.Rim : t.Value, shade: t.Shade);
        }
    }
}
