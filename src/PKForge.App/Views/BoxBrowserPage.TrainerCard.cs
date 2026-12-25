using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>
    /// The trainer card: who the trainer is, the badges, and what the game counts in points. A
    /// changes what is under the cursor, one backed-up write each. Read only in Hardcore mode.
    /// </summary>
    private async Task ShowTrainerCardScreenAsync(string page = "Card")
    {
        TrainerWindow window;
        try { window = new TrainerWindow(this, page); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // A save the engine cannot read the card of: say so, rather than an empty card.
            AppLog.Error("trainer", "The trainer card could not be read", error);
            _viewModel.Status = Domain.ErrorText.After("The trainer card couldn't be read.", error);
            return;
        }
        await window.Completion;
    }

    private sealed partial class TrainerWindow : DialWindow
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly BoxBrowserPage _pageHost;
        private readonly bool _readOnly;
        private TrainerInfo _trainer = null!;
        private TrainerStats _stats = null!;
        private TrainerCardDetails? _details;
        private List<Currency> _currencies = [];
        private List<(string Name, string Icon, Action Lay)> _pages = [];
        private readonly IReadOnlyList<TrainerRecordEntry> _records;
        private string _status = "";

        public TrainerWindow(BoxBrowserPage page, string start) : base(page._hostGrid, page._sprites)
        {
            _pageHost = page;
            _readOnly = Guard.Blocks(SaveAction.EditTrainer);
            _records = Session.GetTrainerRecords() is { Supported: true } records ? records.Records : [];
            Read();
            _page = Math.Max(0, _pages.FindIndex(p => p.Name == start));
            _cursor = "name";
            if (_readOnly) _status = HardcoreMode.StatusLine;
            Open();
        }

        private ISaveEngineSession Session => _pageHost._sessionsFor() ?? throw new InvalidOperationException("The save is closed.");

        private void Read()
        {
            _trainer = Session.GetTrainer();
            _stats = Session.GetTrainerStats();
            // The card's extras (badges, rival, dates) are read from PKHeX's own save, and Boundless
            // Black 2's badges from Black 2's byte; another ROM hack's card keeps the rest.
            _details = Engine.TrainerCardService.IsSupported(Session) ? Engine.TrainerCardService.Get(Session) : null;
            _currencies = CurrenciesOf(_stats);
            _pages = [("Card", "art_card", LayCard)];
            if (_details is { SupportsBadges: true, Badges.Count: > 0 }) _pages.Add(("Badges", "art_achievements", LayBadges));
            if (_currencies.Count > 0) _pages.Add(("Points", "px_rarity", LayPoints));
            if (_records.Count > 0) _pages.Add(("Records", "art_records", LayRecords));
            _page = Math.Min(_page, _pages.Count - 1);
        }

        protected override IReadOnlyList<(string Name, string Icon)> Pages => [.. _pages.Select(p => (p.Name, p.Icon))];

        protected override void Lay()
        {
            _pages[_page].Lay();
            if (ByTouch) Number();
        }

        private Stop? Stops(Func<Task> edit, string told, string more, string verb = "Change") => new(_readOnly ? null : edit, told, more, Verb: verb);

        private void LayCard()
        {
            var ids = _trainer.Ids;
            Task IdsAsync(TrainerIds to, Func<TrainerIds, string> done) => WriteTrainerAsync(_trainer.With(to), done(to));
            var girl = _trainer.Gender == 1;
            List<(EditCell, Stop)> cells =
            [
                (Cell("name") with { Label = "Name", Value = _trainer.Name }, Stops(() => EditNameAsync(_trainer), "Name", "")!),
                (Cell("sex") with { Label = "Trainer", Value = girl ? "Girl" : "Boy", Icon = girl ? "art_female" : "art_male" },
                    Stops(() => WriteTrainerAsync(_trainer with { Gender = girl ? 0 : 1 }, "Trainer switched."), "Trainer", "", "Switch")!),
                (Cell("tid") with { Label = "ID No.", Value = ids.TidText }, Stops(() => EditNumberAsync("ID No.", ids.ShownTid, ids.MaxShownTid,
                    v => IdsAsync(ids.WithShownTid(v), to => $"ID No. set to {to.TidText}.")), "ID No.", $"0 to {ids.MaxShownTid}.")!),
                (Cell("sid") with { Label = "Secret ID", Value = ids.SidText }, Stops(() => EditNumberAsync("Secret ID", ids.ShownSid, ids.MaxShownSid,
                    v => IdsAsync(ids.WithShownSid(v), to => $"Secret ID set to {to.SidText}.")), "Secret ID", "it decides which Pokémon are shiny.")!),
                (Cell("money") with { Label = "Money", Value = _trainer.Money.ToString("N0", Inv) }, Stops(() => EditNumberAsync("Money", (int)Math.Min(_trainer.Money, int.MaxValue), 9_999_999,
                    v => WriteTrainerAsync(_trainer with { Money = (uint)v }, $"Money set to {v.ToString("N0", Inv)}.")), "Money", "up to 9,999,999.")!),
            ];
            if (_stats.SupportsPlayTime)
                cells.Add((Cell("time") with { Label = "Play time", Value = $"{_stats.PlayTimeHours}:{_stats.PlayTimeMinutes:00}" }, Stops(() => EditPlayTimeAsync(_stats), "Play time", "hours and minutes, like 12:30.")!));
            if (_details is { SupportsRivalName: true } rival)
                cells.Add((Cell("rival") with { Label = "Rival", Value = rival.RivalName ?? "" }, Stops(() => EditRivalAsync(rival), "Rival", "")!));
            if (_details is { HasGender: false }) cells.RemoveAt(1);
            var y = Pairs(44, 46, cells);
            if (_details is { } d)
            {
                List<(string, string)> dates = [.. new[] { ("Started", d.StartDate), ("Hall of Fame", d.HallOfFameDate), ("Last saved", d.LastSaved) }
                    .Where(x => x.Item2.Supported && x.Item2.Value is not null)
                    .Select(x => (x.Item1, x.Item2.Value!.Value <= new DateTime(2000, 1, 2) ? "Not yet" : x.Item2.Value.Value.ToString(x.Item2.HasTime ? "MMM d, yyyy HH:mm" : "MMM d, yyyy", Inv)))];
                for (var i = 0; i < dates.Count && y + 24 <= Foot; i++, y += 27)
                    Add(Cell($"date{i}", EditKind.Line) with { Value = dates[i].Item1, End = dates[i].Item2, Dark = true, Left = Left, Right = Right, Top = y, Bottom = y + 24 });
            }
        }

        private void LayBadges()
        {
            var badges = _details!.Badges;
            var regions = badges.Select(b => b.Region).Distinct().Count() > 1;
            var rows = (badges.Count + 3) / 4;
            Many("b", badges.Count, 4, 44, Foot, MathF.Max(66, MathF.Min(92, (Foot - 44) / rows - 4)), i =>
            {
                var badge = badges[i];
                return (Cell("", EditKind.Tile) with { Badge = TrainerCardPaint.BadgeKey(badge.Region, badge.Name), On = badge.Obtained, Dark = !badge.Obtained, Value = badge.Name },
                    Stops(() => BadgesAsync([.. badges.Select((b, j) => j == i ? !b.Obtained : b.Obtained)]), badge.Name + (badge.Name.EndsWith("Badge", StringComparison.Ordinal) ? "" : " Badge"),
                        regions ? $"{badge.Region}, {(badge.Obtained ? "earned." : "not yet.")}" : badge.Obtained ? "earned." : "not yet.", badge.Obtained ? "Take it" : "Give it"));
            });
            Do("All the badges", "art_legal", () => BadgesAsync([.. badges.Select(_ => true)]), "X", "All", off: _readOnly || badges.All(b => b.Obtained));
            Do("No badge", "px_clear", () => BadgesAsync([.. badges.Select(_ => false)]), off: _readOnly || !badges.Any(b => b.Obtained));
        }

        private void LayPoints() => Many("p", _currencies.Count, 1, 44, Foot, 46, i =>
        {
            var c = _currencies[i];
            return (Cell("", EditKind.Field) with { Label = c.Name, Value = c.Value.ToString("N0", Inv) },
                Stops(() => EditNumberAsync(c.Name, c.Value, c.Max, v => WriteStatsAsync(c.Edit(v), $"{c.Name} set to {v.ToString("N0", Inv)}.")), c.Name, $"up to {c.Max.ToString("N0", Inv)}."));
        });

        // What each one counts changes from game to game, so they are shown and never written.
        private void LayRecords() => Many("r", _records.Count, 2, 44, Foot, 30, i =>
        {
            var record = _records[i];
            return (Cell("", EditKind.Line) with { Value = $"No. {record.Index + 1:000}", End = record.Value.ToString("N0", Inv) },
                new Stop(null, $"No. {record.Index + 1:000}", record.Maximum == int.MaxValue ? "the game counts these itself." : $"of {record.Maximum.ToString("N0", Inv)}, the game counts it itself."));
        });

        protected override EditScene Dress(EditScene scene)
        {
            // Only what the open page doesn't already show.
            List<(string, string)> facts = [];
            if (_pages[_page].Name != "Badges" && _details is { SupportsBadges: true, Badges.Count: > 0 } d) facts.Add(("Badges", $"{d.BadgeCount} of {d.Badges.Count}"));
            if (_page != 0) facts.Add(("Money", _trainer.Money.ToString("N0", Inv)));
            if (_page == 0) facts.AddRange(_currencies.Take(4).Select(c => (c.Name, c.Value.ToString("N0", Inv))));
            return scene with
            {
                Title = _page == 0 ? "Trainer card" : null,
                Aside = _pages[_page].Name == "Badges" ? $"{_details!.BadgeCount} of {_details.Badges.Count}" : _pages[_page].Name == "Records" ? $"{_records.Count} of them" : "", Emblem = _pages[_page].Icon, Name = _trainer.Name,
                Note = _pageHost._viewModel.ConnectedName ?? "", Facts = facts,
                Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More,
            };
        }

        protected override void Aimed()
        {
            _status = "";
            if (ByTouch) Number();
        }

        protected override void TurnPage(int page)
        {
            if (Unkept) { Run(async () => { if (await KeepTypedAsync()) base.TurnPage(page); }); return; }
            _status = "";
            base.TurnPage(page);
        }

        private Task BadgesAsync(bool[] owned) =>
            MutateAsync(s => Engine.TrainerCardService.Apply(s, new TrainerCardEdit(Badges: owned)), $"Badges: {owned.Count(o => o)} of {owned.Length}.");

        private async Task EditRivalAsync(TrainerCardDetails details)
        {
            var typed = await TextPopup.ShowLineAsync(_host, "Rival", "", details.RivalName ?? "", confirm: "Set", maxLength: details.RivalNameMaxLength);
            if (string.IsNullOrWhiteSpace(typed) || typed.Trim() == details.RivalName) return;
            var name = typed.Trim();
            if (name.Length > details.RivalNameMaxLength) name = name[..details.RivalNameMaxLength];
            await MutateAsync(s => Engine.TrainerCardService.Apply(s, new TrainerCardEdit(RivalName: name)), $"Rival named {name}.");
        }

        private async Task EditNameAsync(TrainerInfo trainer)
        {
            var typed = await TextPopup.ShowLineAsync(_host, "Name", "The trainer's name", trainer.Name, confirm: "Set");
            if (string.IsNullOrWhiteSpace(typed) || typed == trainer.Name) return;
            await WriteTrainerAsync(trainer with { Name = typed.Trim() }, $"Name set to {typed.Trim()}.");
        }

        private async Task EditNumberAsync(string label, int current, int max, Func<int, Task> write)
        {
            var typed = await TextPopup.ShowLineAsync(_host, label, "", current.ToString(Inv), confirm: "Set", numeric: true, min: 0, max: max);
            if (typed is null) return;
            if (!long.TryParse(typed.Trim().Replace(",", "", StringComparison.Ordinal), NumberStyles.Integer, Inv, out var number))
            {
                _status = $"{label}: \"{typed.Trim()}\" is not a number.";
                return;
            }
            var value = (int)Math.Clamp(number, 0, max);
            if (value != current) await write(value);
        }

        private async Task EditPlayTimeAsync(TrainerStats stats)
        {
            var current = $"{stats.PlayTimeHours}:{stats.PlayTimeMinutes:00}";
            var typed = await TextPopup.ShowLineAsync(_host, "Play time", $"Hours:minutes, hours up to {stats.PlayTimeHoursMax}", current, confirm: "Set");
            if (typed is null || typed.Trim() == current) return;
            var parts = typed.Trim().Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.Integer, Inv, out var hours) || !int.TryParse(parts[1], NumberStyles.Integer, Inv, out var minutes))
            {
                _status = $"Play time: \"{typed.Trim()}\" is not hours:minutes.";
                return;
            }
            hours = Math.Clamp(hours, 0, stats.PlayTimeHoursMax);
            minutes = Math.Clamp(minutes, 0, 59);
            await WriteStatsAsync(new TrainerStatsEdit(PlayTimeHours: hours, PlayTimeMinutes: minutes), $"Play time set to {hours}:{minutes:00}.");
        }

        private Task WriteTrainerAsync(TrainerInfo updated, string done) => MutateAsync(s => s.SetTrainer(updated), done);

        private Task WriteStatsAsync(TrainerStatsEdit edit, string done) => MutateAsync(s => s.SetTrainerStats(edit), done);

        /// <summary>One backed-up write, then a fresh read of the card. A refused one says why.</summary>
        private async Task MutateAsync(Action<ISaveEngineSession> change, string done)
        {
            var saved = await _pageHost._viewModel.RunMutationAsync(s =>
            {
                change(s);
                return new GenerationOutcome(true, done);
            }, Math.Max(0, _pageHost._viewModel.SelectedSlot), refreshSlot: false, action: SaveAction.EditTrainer);
            Changed |= saved;
            _refused = !saved;
            _status = saved ? done : _pageHost._viewModel.Status;
            if (_pageHost._sessionsFor() is null) { Close(Changed); return; }
            Read();
        }
    }
}
