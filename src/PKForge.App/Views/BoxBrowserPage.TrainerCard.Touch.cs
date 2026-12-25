using PKForge.Domain;
using SkiaSharp;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>The card for two thumbs: its fields side by side, and the number that is touched on its own keys.</summary>
    private sealed partial class TrainerWindow
    {
        /// <summary>A number of the open page: how it reads, how high it goes, and what writes it.</summary>
        private sealed record Written(string Name, long Value, long Most, Func<long, string> Show, Func<long, Task> Write);

        private readonly TouchDigits _digits = new();
        private readonly Dictionary<string, Written> _numbers = new(StringComparer.Ordinal);
        private string _number = "";
        private long _was;
        private bool _refused;
        private TouchList? _points;

        protected override void Closing() => _points?.Free();

        // A badge is given or taken at once.
        protected override bool TouchTakes => ByTouch && _pages[_page].Name == "Badges";

        /// <summary>The page has fields that can be written, so it has the keys.</summary>
        private bool Writes => ByTouch && !_readOnly && _pages[_page].Name is ("Card" or "Points");

        /// <summary>A number was written on the keys and isn't in the save yet.</summary>
        private bool Unkept => Writes && _numbers.TryGetValue(_number, out var on) && _digits.Value != on.Value;

        private static string Grouped(long value) => value.ToString("N0", Inv);

        /// <summary>Which number the keys write: the one under the cursor, else the one they had, else the page's own.</summary>
        private void Number()
        {
            var typed = Unkept;
            _numbers.Clear();
            if (_pages[_page].Name == "Card")
            {
                var ids = _trainer.Ids;
                _numbers["tid"] = new("ID No.", ids.ShownTid, ids.MaxShownTid, v => ids.WithShownTid((int)v).TidText, v => WriteTrainerAsync(_trainer.With(ids.WithShownTid((int)v)), $"ID No. set to {ids.WithShownTid((int)v).TidText}."));
                _numbers["sid"] = new("Secret ID", ids.ShownSid, ids.MaxShownSid, v => ids.WithShownSid((int)v).SidText, v => WriteTrainerAsync(_trainer.With(ids.WithShownSid((int)v)), $"Secret ID set to {ids.WithShownSid((int)v).SidText}."));
                _numbers["money"] = new("Money", _trainer.Money, 9_999_999, Grouped, v => WriteTrainerAsync(_trainer with { Money = (uint)v }, $"Money set to {Grouped(v)}."));
                if (_stats.SupportsPlayTime)
                    _numbers["time"] = new("Play time", _stats.PlayTimeHours * 100L + _stats.PlayTimeMinutes, _stats.PlayTimeHoursMax * 100L + 59, v => $"{v / 100}:{v % 100:00}",
                        v => WriteStatsAsync(new TrainerStatsEdit(PlayTimeHours: (int)(v / 100), PlayTimeMinutes: (int)Math.Min(59, v % 100)), $"Play time set to {v / 100}:{Math.Min(59, v % 100):00}."));
            }
            else if (_pages[_page].Name == "Points")
                for (var i = 0; i < _currencies.Count; i++)
                {
                    var c = _currencies[i];
                    _numbers[$"p{i}"] = new(c.Name, c.Value, c.Max, Grouped, v => WriteStatsAsync(c.Edit((int)v), $"{c.Name} set to {Grouped(v)}."));
                }
            if (_numbers.Count == 0) { _number = ""; return; }
            // What is written stays on the keys until it is kept or undone.
            if (typed && _numbers.ContainsKey(_number)) return;
            var to = _numbers.ContainsKey(_cursor) ? _cursor : _numbers.ContainsKey(_number) ? _number : _numbers.ContainsKey("money") ? "money" : "p0";
            if (to == _number && _was == _numbers[to].Value && _digits.Value == _was) return;
            (_number, _was) = (to, _numbers[to].Value);
            _digits.Start(_was, _numbers[to].Most);
        }

        /// <summary>Writes the number on the keys, if it is another one. False when the save refused it.</summary>
        private async Task<bool> KeepTypedAsync()
        {
            if (Unkept)
            {
                var (on, value) = (_numbers[_number], Math.Clamp(_digits.Value, 0, _numbers[_number].Most));
                _digits.Start(on.Value, on.Most);
                _refused = false;
                await on.Write(value);
                if (_refused) return false;
            }
            return !_closed;
        }

        /// <summary>A touch on something else: the number on the keys is kept first.</summary>
        private Action After(Action act) => () => Safely(() =>
        {
            if (Unkept) Run(async () => { if (await KeepTypedAsync()) act(); });
            else act();
        });

        private Action After(Func<Task> act) => () => Safely(() => Run(async () => { if (await KeepTypedAsync()) await act(); }));

        private void Take(string key) => After(() =>
        {
            (_cursor, _spot, _status) = (key, key, "");
            Number();
            Show();
        })();

        public override async Task<bool> LeaveAsync()
        {
            if (Unkept)
            {
                if (_busy || _closed) return false;
                _busy = true;
                try { if (!await KeepTypedAsync()) return _closed; }
                finally
                {
                    _busy = false;
                    if (!_closed) Build();
                }
            }
            return await base.LeaveAsync();
        }

        protected override void PaintTouch(TouchArt a, EditScene s)
        {
            if (!Writes || !_numbers.TryGetValue(_number, out var on)) { base.PaintTouch(a, s); return; }
            a.Ground();
            if (_pages[_page].Name == "Points") PaintPoints(a);
            else PaintCard(a);
            var typed = Unkept;
            a.Digits(_digits, a.P.Card + 28, on.Name, on.Show(_digits.Value), typed ? "was " + on.Show(on.Value) : "");
            a.Ends("Undo", typed ? () => Safely(() => { _digits.Start(on.Value, on.Most); Show(); }) : null, "Done", typed ? () => Safely(() => Run(async () => await KeepTypedAsync())) : null, wheel: false, left: a.P.Card + 28);
            // What was just done, or why it was refused.
            if (_status.Length > 0) Tell(a, _status);
            TouchLeft(a, s);
            a.Back(GoesBack);
        }

        private static void Tell(TouchArt a, string said)
        {
            var p = a.P;
            var y = MathF.Max(104, p.Height - 54 - 4 * 78) - 20;
            a.A.Text(ChipArt.Fit(said, p.Width - 24 - p.Card - 58 - p.E(y)), p.Width - 24, y, DialTone.Current.Best, align: SKTextAlign.Right, shade: DialTone.Current.Shade);
        }

        private float FieldsLeft => Parts.LeftWheel ? Parts.Left + 1 : Parts.Left;

        private void PaintPoints(TouchArt a)
        {
            var p = a.P;
            var (left, right) = (FieldsLeft, p.Card + 14);
            var pitch = Math.Clamp((p.Height - 12) / _currencies.Count, 58, 86);
            (_points ??= new(_host.Dispatcher)).Paint(a, new TouchRows(left, right, 6, p.Height, _currencies.Count, pitch, i => (_currencies[i], $"p{i}" == _number, Shown($"p{i}")), (b, i, y) =>
            {
                var until = _points!.Scrolls ? right - TouchList.ThumbRoom : right;
                b.Field(b.P.Bent(left, until, y, y + pitch - TouchPage.Gap), _currencies[i].Name, Shown($"p{i}"), () => Take($"p{i}"), $"p{i}" == _number);
            }));
        }

        // The keys' number stands in its field as it is written.
        private string Shown(string key) => _numbers.TryGetValue(key, out var on) ? on.Show(key == _number ? _digits.Value : on.Value) : "";

        private void PaintCard(TouchArt a)
        {
            var p = a.P;
            const float gap = TouchPage.Gap;
            Func<float, float> left = y => FieldsLeft + p.E(y), right = y => p.Card + 14 + p.E(y);
            var rival = _details is { SupportsRivalName: true } r ? r : null;
            var boy = _details is not { HasGender: false };
            // Name and trainer first; what this game lacks leaves its place to the next.
            List<string> keys = ["name", .. boy ? ["sex"] : Array.Empty<string>(), "tid", "sid", "money", .. _numbers.ContainsKey("time") ? ["time"] : Array.Empty<string>(), .. rival is null ? Array.Empty<string>() : ["rival"]];
            var reads = Reads();
            var rows = (keys.Count + 1) / 2;
            var (top, foot) = (6f, p.Height - 6);
            var lines = Math.Min((reads.Count + 1) / 2, p.Height > 420 ? 4 : rows > 3 ? 1 : 2);
            var low = p.Height > 420 ? 42f : 39f;
            var tall = MathF.Min(120, (foot - top - lines * (low + gap)) / rows - gap);
            for (var i = 0; i < keys.Count; i++)
            {
                var (y, column, key) = (top + i / 2 * (tall + gap), i % 2, keys[i]);
                var span = column == 0 && i == keys.Count - 1 ? 2 : 1;
                var shape = ToolPieces.Column(left, right, column, 2, y, y + tall, span);
                switch (key)
                {
                    case "name": a.Field(shape, "Name", _trainer.Name, After(() => EditNameAsync(_trainer)), ByPad && _cursor == key); break;
                    case "rival": a.Field(shape, "Rival", rival!.RivalName ?? "", After(() => EditRivalAsync(rival)), ByPad && _cursor == key); break;
                    case "sex":
                        for (var g = 0; g < 2; g++)
                        {
                            var to = g;
                            var on = (_trainer.Gender == 1 ? 1 : 0) == g;
                            float Half(float v) => left(v) + (right(v) - left(v) + gap) / 2;
                            a.Button(ToolPieces.Column(Half, right, g, 2, y, y + tall), g == 1 ? "Girl" : "Boy", g == 1 ? "art_female" : "art_male",
                                on ? null : After(() => _trainer.Gender == to ? Task.CompletedTask : WriteTrainerAsync(_trainer with { Gender = to }, "Trainer switched.")), on ? TouchLook.Lit : TouchLook.Cold, stacked: true, scale: 2);
                        }
                        break;
                    default: a.Field(shape, _numbers[key].Name, Shown(key), key == _number ? null : () => Take(key), key == _number); break;
                }
            }
            var from = top + rows * (tall + gap);
            for (var i = 0; i < Math.Min(reads.Count, lines * 2); i++)
            {
                var y = from + i / 2 * (low + gap);
                var span = i % 2 == 0 && i == Math.Min(reads.Count, lines * 2) - 1 ? 2 : 1;
                a.Read(ToolPieces.Column(left, right, i % 2, 2, y, y + low, span), reads[i].Name, reads[i].Value);
            }
        }

        /// <summary>What the card tells and never changes here.</summary>
        private List<(string Name, string Value)> Reads()
        {
            var reads = new List<(string, string)>();
            static string? Day(TrainerDateField date) => !date.Supported || date.Value is not { } on ? null : on <= new DateTime(2000, 1, 2) ? "Not yet" : on.ToString("MMM d, yyyy", Inv);
            if (_details is { } d)
            {
                if (Day(d.StartDate) is { } started) reads.Add(("Started", started));
                if (d is { SupportsBadges: true, Badges.Count: > 0 }) reads.Add(("Badges", $"{d.BadgeCount} of {d.Badges.Count}"));
                if (Day(d.HallOfFameDate) is { } fame) reads.Add(("Hall of Fame", fame));
                if (Day(d.LastSaved) is { } saved) reads.Add(("Last saved", saved));
            }
            reads.AddRange(_currencies.Take(4).Select(c => (c.Name, Grouped(c.Value))));
            return reads;
        }
    }
}
