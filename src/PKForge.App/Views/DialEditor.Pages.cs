using System.Globalization;
using PKForge.App.Services;
using PKForge.Chrome;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;

namespace PKForge.App.Views;

// The ten pages: what each one shows, and what each cell and action does.
internal sealed partial class DialEditor
{
    private static readonly string[] StatNames = ["HP", "Attack", "Defense", "Sp. Atk", "Sp. Def", "Speed"];
    private static readonly string[] StatShort = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];

    private const string Quiet = "";

    /// <summary>What a game can't tell is left out of the page, never a crash.</summary>
    private static T? Ask<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException) { return null; }
    }

    private void Legalize(string? pad = null)
    {
        if (_legalizer is not null && Session.SupportsLegalityAnalysis) Do("Make it legal", "px_fix", LegalizeAsync, pad, "Legalize", off: _read?.Legal == true);
    }

    private void Undo(string pad) => Do("Undo", "art_undo", UndoAsync, pad, off: !_dirty);

    private async Task Editor(Func<Grid, ISaveEngineSession, int, int, Task<bool>> editor) => Edited(await editor(_host, Session, _box, _slot));

    // ── Info ───────────────────────────────────────────────────────────────

    private void Info()
    {
        var d = _detail;
        var natured = Session.Generation >= 3;
        var limits = Session.GetTuneLimits(_box, _slot);
        var met = Ask(() => Session.GetMetInfo(_box, _slot));

        Pairs(43, 42,
        [
            (Cell("species") with { Label = "Species", Value = d.SpeciesName, Look = d.Look }, new(EditSpeciesAsync, d.SpeciesName, "Its name, moves and ability stay.")),
            (Cell("name") with { Label = "Nickname", Value = NameOf(d) }, new(EditNicknameAsync, NameOf(d), Quiet, Verb: "Type")),
        ]);
        var level = Ask(() => InfoPickers.Info?.GetLevelInfo(Session, _box, _slot, d.Level));
        Add(new("level", EditKind.Level, Left, Right, 89, 134)
        {
            Label = "Level", Value = d.Level.ToString(CultureInfo.InvariantCulture), Numbers = [d.Level],
            Note = level is null ? "" : string.Create(CultureInfo.InvariantCulture, $"{level.ExpNow:N0} Exp"), End = d.Level >= 100 ? "The highest" : level is null ? "" : string.Create(CultureInfo.InvariantCulture, $"{level.ExpLeft:N0} to go"),
        }, new(limits.LevelWhy is not null && ByTouch ? null : () => TuneAsync(TunePage.Level), $"Level {d.Level}", limits.LevelWhy ?? (level?.BelowMetLevel == true ? $"It was met at level {level.MetLevel}." : Quiet), Turn: limits.LevelWhy is null ? Reeled(_level ?? d.Level, 1, 100, v => _level = v, () => _level = null) : null));

        var y = 138f;
        if (natured)
        {
            var (up, down) = (NatureFacts.Raised(d.Nature), NatureFacts.Lowered(d.Nature));
            Add(new("nature", EditKind.Nature, Left, Right, y, y + 51)
            {
                Label = "Nature", Value = Named(_data.NatureNames, d.Nature),
                Numbers = [.. Enumerable.Range(1, 5).Select(i => up == down ? 0 : up == i ? 1 : down == i ? -1 : 0)],
            }, new(() => ByTouch ? PickNatureAsync() : TuneAsync(TunePage.Nature), Named(_data.NatureNames, d.Nature), limits.NatureWhy ?? (up == down || up is null ? "changes no stat." : $"more {StatNames[up.Value]}, less {StatNames[down!.Value]}."),
                limits.NatureWhy is null ? by => Apply(new EntityEdit(Nature: (d.Nature + by + NatureFacts.Count) % NatureFacts.Count)) : null, Verb: "All"));
            y += 55;
        }

        var fields = new List<(EditCell, Stop)>();
        if (natured)
        {
            var ability = d.AbilityName ?? Named(_data.AbilityNames, d.Ability);
            fields.Add((Cell("ability") with { Label = "Ability", Value = ability }, new(EditAbilityAsync, ability, DexFacts.Ability(d.Ability) ?? "")));
        }
        if (Session.Generation >= 2)
        {
            var item = d.HeldItem == 0 ? "" : Named(ItemNames, d.HeldItem);
            fields.Add((Cell("item") with { Label = "Item", Value = item.Length == 0 ? "Nothing" : item, Item = item.Length == 0 ? null : item },
                new(EditItemAsync, item.Length == 0 ? "It holds nothing" : item, item.Length == 0 ? "" : DexFacts.Item(item) ?? "")));
        }
        if (natured)
        {
            var ball = Named(_data.BallNames, d.Ball);
            fields.Add((Cell("ball") with { Label = "Ball", Value = ball, Item = d.Ball == 0 ? null : ball }, new(EditBallAsync, ball)));
        }
        // Gen 1 and 2 files keep no language of their own.
        if (met is { LanguageName.Length: > 0 } && Session.Generation >= 3) fields.Add((Cell("language") with { Label = "Language", Value = met.LanguageName }, new(() => EditLanguageAsync(met), met.LanguageName)));
        if (Session.Generation >= 2)
        {
            var gender = d.Gender switch { 0 => "Male", 1 => "Female", _ => "Neither" };
            fields.Add((Cell("gender") with
            {
                Label = "Gender", Value = gender, Icon = d.Gender switch { 0 => "art_male", 1 => "art_female", _ => null },
                Ink = d.Gender == 1 ? Pksm.Female : Pksm.SignalBlue,
            }, new(EditGenderAsync, gender)));
            fields.Add((Cell("friendship") with { Label = "Friendship", Value = d.Friendship.ToString(CultureInfo.InvariantCulture), Icon = "art_friendship", Ink = Pksm.Signal(new(255, 128, 150), new(0xC8, 0x30, 0x58)) },
                new(EditFriendshipAsync, $"Friendship {d.Friendship}", "of 255.", Turn: Reeled(d.Friendship, 0, 255, v => Apply(new EntityEdit(Friendship: v))))));
        }
        Pairs(y, 42, fields);

        Undo("X");
        Legalize("Y");
        Do("Lv. 100", "px_level", () => Apply(new EntityEdit(Level: 100)), off: d.Level >= 100 || limits.LevelWhy is not null);
        Do("Make it mine", "art_card", MakeMineAsync);
    }

    private async Task EditNicknameAsync()
    {
        var text = await TypeAsync("name", "Nickname", _detail.Nickname);
        // Emptied, it goes back to its species' name.
        if (text is not null && text.Trim() != _detail.Nickname) Apply(new EntityEdit(Nickname: text.Trim()));
    }

    private async Task EditSpeciesAsync()
    {
        if (await PokedexPicker.ShowAsync(_host, _data, Session) is { } picked && picked.Id != _detail.Species) Apply(new EntityEdit(Species: picked.Id));
    }

    private async Task EditAbilityAsync()
    {
        // The save's own name for the ability it has: a hack may call it otherwise.
        var choices = InfoPickers.AbilityItems(_data, Session, _detail.Species, _detail.Form);
        if (await PickerMenu.ShowAsync(_host, "Ability", choices, _detail.Ability) is not { } pick || pick.Id == _detail.Ability) return;
        Apply(new EntityEdit(Ability: pick.Id));
        var kept = Session.ReadEntity(_box, _slot).Ability;
        if (kept != pick.Id)
            await EditorMenu.ShowAsync(_host, "Ability not changed",
                $"This game can't store {Named(_data.AbilityNames, pick.Id)} on this Pokémon: it keeps {Named(_data.AbilityNames, kept)}.", "OK");
    }

    private async Task EditItemAsync()
    {
        var directory = Path.Combine(FileSystem.AppDataDirectory, "items");
        var placeholder = ItemArt.PlaceholderPath();
        var names = ItemNames;
        string? Icon(int id)
        {
            if ((uint)id >= (uint)names.Count) return placeholder;
            var cached = Path.Combine(directory, ItemArt.Slug(names[id]) + ".png");
            return File.Exists(cached) ? cached : placeholder;
        }
        if (await InfoPickers.ShowHeldItemsAsync(_host, "Held item", _data, Session, _detail.HeldItem, Icon) is { } pick && pick.Id != _detail.HeldItem) Apply(new EntityEdit(HeldItem: pick.Id));
    }

    private async Task EditBallAsync()
    {
        if (await PickerMenu.ShowAsync(_host, "Ball", BankEntryEditor.BallIcons(_data.BallNames), _detail.Ball) is { } pick && pick.Id != _detail.Ball) Apply(new EntityEdit(Ball: pick.Id));
    }

    private async Task EditLanguageAsync(MetInfo met)
    {
        if (await MetOriginEditor.PickChoiceAsync(_host, "Language", Session.GetLanguageChoices(_box, _slot), met.Language) is { } v && v != met.Language) ApplyMet(new MetEdit(Language: v));
    }

    private async Task EditGenderAsync()
    {
        var picked = await EditorMenu.ShowAsync(_host, "Gender", null,
            new PadOption("Male", IconPath: "male"), new PadOption("Female", IconPath: "female"), new PadOption("Genderless", IconPath: "genderless"));
        if (picked switch { "Male" => 0, "Female" => 1, "Genderless" => 2, _ => (int?)null } is { } value && value != _detail.Gender) Apply(new EntityEdit(Gender: value));
    }

    private async Task EditFriendshipAsync()
    {
        if (await StatsPopup.ShowSingleAsync(_host, "Friendship", _detail.Friendship, 255) is { } v && v != _detail.Friendship) Apply(new EntityEdit(Friendship: v));
    }

    private async Task LegalizeAsync()
    {
        if (_legalizer is not { } legalizer) return;
        _wide = true;
        var session = Session;
        var overlay = LoadingOverlay.Show(_host, "Legalizing…", "Finding the closest real, legal version.");
        GenerationOutcome outcome;
        try { outcome = await Task.Run(() => legalizer.LegalizeSlot(session, _box, _slot)); }
        catch { Edited(); throw; }
        finally { overlay.Close(); }
        Edited(outcome.Success);
        // What it had to change is said; "Legalized." alone shows on the page.
        if (!outcome.Success || outcome.Message.Contains(' ')) await EditorMenu.ShowAsync(_host, "Make it legal", outcome.Message, "OK");
    }

    private async Task MakeMineAsync()
    {
        var profiles = IPlatformApplication.Current!.Services.GetRequiredService<TrainerProfileStore>().Profiles;
        var own = Session.GetTrainer();
        TrainerProfile profile = new("current", "This save's Trainer", own.Name, own.TID, own.SID, own.Gender, own.SixDigitIds);
        if (profiles.Count > 0)
        {
            var labels = new List<string> { $"This save's Trainer · {own.Name} · {own.Ids}" };
            labels.AddRange(profiles.Select(p => $"{p.DisplayName} · {p.OriginalTrainer} · {p.Ids}"));
            if (await PadMenu.ShowAsync(_host, "Whose is it?", null, [.. labels]) is not { } choice) return;
            var index = labels.IndexOf(choice);
            if (index > 0) profile = profiles[index - 1];
        }
        _wide = true;
        var outcome = Session.MakeMine(_box, _slot, profile);
        Edited(outcome.Success);
        if (!outcome.Success) await EditorMenu.ShowAsync(_host, "Make it mine", outcome.Message, "OK");
    }

    // ── Stats ──────────────────────────────────────────────────────────────

    private void Stats()
    {
        var d = _detail;
        var limits = Session.GetTuneLimits(_box, _slot);
        var now = TuneValues.Of(Session, _box, _slot, d, limits.Kind);
        var classic = limits.GameBoy;
        var b = Session.GetBaseStatsAt(_box, _slot);
        int[] bases = [b.Hp, b.Atk, b.Def, b.SpA, b.SpD, b.Spe];
        var (iv, ev) = (classic ? "DV" : "IV", limits.Kind switch { TrainingKind.StatExp => "Exp", TrainingKind.Awakening => "AV", TrainingKind.Grit => "Grit", _ => "EV" });
        var natured = Session.Generation >= 3;
        var (up, down) = natured ? (NatureFacts.Raised(d.Nature), NatureFacts.Lowered(d.Nature)) : ((int?)null, (int?)null);
        var hidden = Ask(() => limits.ValuesKnown && InfoPickers.Info?.GetHiddenPowerType(Session, d.IVs) is { } type ? (object)type : null) as int?;
        _power = !limits.ValuesKnown || (hidden is null && classic) ? null : (hidden ?? -1, classic ? -1 : IvRank.Stars(d.IVs));

        Add(new("h1", EditKind.Caption, SaveDial.NumberLeft + 6, SaveDial.NumberLeft + 40, 43, 58) { Label = iv });
        Add(new("h2", EditKind.Caption, SaveDial.NumberMid + (classic ? 20 : 24), SaveDial.NumberMid + 70, 43, 58) { Label = ev });
        Add(new("h3", EditKind.Caption, Right - 70, Right, 43, 58) { Value = $"Lv. {d.Level}" });
        for (var i = 0; i < 6; i++)
        {
            var top = 59 + i * 37f;
            var value = d.Stats is { Count: 6 } stats ? stats[i] : -1;
            Add(new($"stat{i}", EditKind.Stat, Left, Right, top, top + 34)
            {
                Label = StatNames[i], Numbers = [i, limits.ValuesKnown ? now.IVs[i] : -1, limits.IvMax, limits.ValuesKnown ? now.Training[i] : -1, limits.Kind == TrainingKind.Grit ? GritMath.Top : limits.TrainingMax,
                    value, up == down ? 0 : up == i ? 1 : down == i ? -1 : 0],
            });
            Add(new($"iv{i}", EditKind.Number, SaveDial.NumberLeft, SaveDial.NumberLeft + 50, top, top + 34), NumberOf(limits, now, TunePart.IVs, i, iv, bases[i]));
            Add(new($"ev{i}", EditKind.Number, SaveDial.NumberMid, SaveDial.NumberMid + 86, top, top + 34), NumberOf(limits, now, TunePart.Training, i, ev, bases[i]));
        }
        Add(new("totals", EditKind.Totals, Left, Right, 284, Foot - 2)
        {
            Label = $"{iv}s of {limits.Whole(TunePart.IVs, now)}|{(classic ? "Exp in all" : string.Create(CultureInfo.InvariantCulture, $"{(limits.Kind == TrainingKind.Grit ? ev : ev + "s")} of {limits.Whole(TunePart.Training, now):N0}"))}|All six stats",
            Numbers = [limits.ValuesKnown ? now.IVs.Sum() : -1, limits.ValuesKnown ? now.Training.Sum() : -1, d.Stats?.Sum() ?? -1],
        });

        Do("Tune the stats", "art_stats", TuneStatsAsync, "X", "Tune");
        Do($"{limits.IvMax} {iv}s", "ivs", () => Give(limits, now, TunePart.IVs, i => limits.Most(TunePart.IVs, i, now)), "Y",
            off: limits.IvWhy is not null || Enumerable.Range(0, 6).All(i => now.IVs[i] == limits.Most(TunePart.IVs, i, now)));
        if (limits.Kind == TrainingKind.EVs) Do("EV spreads", "px_range", () => TuneAsync(TunePage.Training, readyMade: true), off: limits.TrainingWhy is not null);
        Do(limits.Kind switch { TrainingKind.EVs or TrainingKind.Awakening => $"Clear the {ev}s", _ => $"Clear the {ev}" }, "px_clear", () => Give(limits, now, TunePart.Training, _ => 0),
            off: limits.TrainingWhy is not null || now.Training.All(v => v == 0));
        Undo("");
    }

    // ── Moves ──────────────────────────────────────────────────────────────

    private void Moves()
    {
        var d = _detail;
        int[] ids = [d.Move1, d.Move2, d.Move3, d.Move4];
        var details = Ask(() => Session.GetMoveDetails(_box, _slot));
        var relearn = details is { SupportsRelearn: true };
        var pitch = relearn ? 51.5f : (Foot - 43 + 3.5f) / 4;
        var verdicts = _read?.MoveVerdicts?.Moves;
        for (var i = 0; i < 4; i++)
        {
            var slot = i;
            var facts = ids[i] == 0 ? null : InfoPickers.Info?.GetMove(Session, ids[i]);
            var name = ids[i] == 0 ? "" : (d.MoveNames is { } own && i < own.Count ? own[i] : null) ?? Named(_data.MoveNames, ids[i]);
            var pp = details is not null && i < details.Moves.Count ? details.Moves[i] : null;
            var verdict = verdicts is not null && i < verdicts.Count && ids[i] != 0 && verdicts[i].Move == ids[i] ? verdicts[i] : null;
            var wrong = verdict is { Valid: false, LegalIfHatched: false };
            Add(new($"move{i}", EditKind.Move, Left, Right, 43 + i * pitch, 43 + i * pitch + pitch - 3.5f)
            {
                Value = name, Type = facts?.Type ?? -1, Facts = facts, Numbers = [pp?.PP ?? facts?.PP ?? 0, pp?.PPUps ?? 0], Wrong = wrong,
            }, new(() => EditMoveAsync(slot), name.Length == 0 ? "No move" : name, wrong ? verdict!.Reason : facts?.Effect ?? ""));
        }
        if (relearn)
        {
            Add(new("h1", EditKind.Caption, Left, Right, 250, 266) { Label = "It can relearn" });
            var wide = (Right - Left) / 4;
            for (var i = 0; i < Math.Min(4, details!.RelearnMoves.Count); i++)
            {
                var slot = i;
                var id = details.RelearnMoves[i];
                var name = id == 0 ? "" : Named(_data.MoveNames, id);
                Add(new($"relearn{i}", EditKind.Small, Left + i * wide, Left + (i + 1) * wide - 4, 268, Foot - 2)
                {
                    Value = name, Type = id == 0 ? -1 : InfoPickers.Info?.GetMove(Session, id)?.Type ?? -1,
                }, new(() => EditRelearnAsync(slot), name.Length == 0 ? "Nothing to relearn" : name));
            }
        }

        var spot = _spot.StartsWith("move", StringComparison.Ordinal) ? _spot[4] - '0' : 0;
        if (Session.SupportsLegalityAnalysis) Do("Best moves", "art_legality", () => OfferAsync(LegalityFix.CurrentMoves), "X", "Best");
        if (details is not null)
        {
            Do("Max PP Ups", "art_stats", () =>
            {
                Session.ApplyMoveDetails(_box, _slot, new MoveDetailsEdit(PPUps: [.. details.Moves.Select(m => m.Move == 0 ? 0 : 3)]));
                var full = Session.GetMoveDetails(_box, _slot).Moves.Select(m => m.MaxPP).ToArray();
                Session.ApplyMoveDetails(_box, _slot, new MoveDetailsEdit(PP: full));
                Edited();
            }, "Y", "PP Ups", off: details.Moves.All(m => m.Move == 0 || m.PPUps == 3));
            Do("Heal the PP", "px_heal", () =>
            {
                Session.ApplyMoveDetails(_box, _slot, new MoveDetailsEdit(PP: [.. details.Moves.Select(m => m.MaxPP)]));
                Edited();
            }, off: details.Moves.All(m => m.PP == m.MaxPP));
            Do("Its PP by hand", "px_rename", () =>
            {
                var at = _spot.StartsWith("move", StringComparison.Ordinal) ? _spot[4] - '0' : spot;
                return Editor((host, session, box, slot) => MoveDetailsEditor.EditMoveAsync(host, session, box, slot, at));
            });
        }
        if (relearn && Session.SupportsLegalityAnalysis) Do("Moves to relearn", "art_reset", () => OfferAsync(LegalityFix.RelearnMoves));
        if (MonFieldService.IsSupported(Session) && Ask(() => MonFieldService.GetTechRecords(Session, _box, _slot)) is not null)
            Do("Tech records", "art_records", () => Editor(MonFieldsEditor.TechRecordsAsync));
        if (Ask(() => Session.GetMoveShop(_box, _slot)) is { Supported: true }) Do("Move shop", ByTouch ? "art_bag" : "px_all", () => Editor(MoveShopEditor.ShowAsync));
    }

    private async Task OfferAsync(LegalityFix fix) => Edited(await LegalityAssistUi.OfferAsync(_host, Session, _box, _slot, fix));

    private async Task EditMoveAsync(int which)
    {
        int[] now = [_detail.Move1, _detail.Move2, _detail.Move3, _detail.Move4];
        if (await InfoPickers.ShowMovesAsync(_host, $"Move {which + 1}", _data, Session, _box, _slot, now[which]) is not { } pick || pick.Id == now[which]) return;
        Apply(which switch { 0 => new(Move1: pick.Id), 1 => new(Move2: pick.Id), 2 => new(Move3: pick.Id), _ => new EntityEdit(Move4: pick.Id) });
    }

    private async Task EditRelearnAsync(int which)
    {
        var relearn = Session.GetMoveDetails(_box, _slot).RelearnMoves.ToArray();
        var moves = new List<PickItem> { new(0, "(none)") };
        moves.AddRange(InfoPickers.MoveRows(_data, Session).Where(m => m.Id != 0));
        if (await PickerMenu.ShowAsync(_host, "Move to relearn", moves, relearn[which]) is not { } pick || pick.Id == relearn[which]) return;
        relearn[which] = pick.Id;
        Session.ApplyMoveDetails(_box, _slot, new MoveDetailsEdit(RelearnMoves: relearn));
        Edited();
    }

    // ── Met ────────────────────────────────────────────────────────────────

    private void ApplyMet(MetEdit edit)
    {
        Session.ApplyMetEdit(_box, _slot, edit);
        Edited();
    }

    private static string Day(string date) => DateOnly.TryParse(date, CultureInfo.InvariantCulture, out var day) ? day.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) : date;

    private void Met()
    {
        var m = Session.GetMetInfo(_box, _slot);
        var egg = m.IsEgg || m.WasEgg;
        var placed = Session.Generation >= 2 && Ask(() => Session.GetLocationChoices(_box, _slot, egg: false)) is { Count: > 0 };
        var y = 43f;
        if (egg)
        {
            Add(new("egg", EditKind.Step, Left, Right, y, y + 69)
            {
                Label = "It began as an egg", Icon = "art_egg", Value = m.EggLocationName, Note = !m.SupportsEggDate ? "" : m.EggDate.Length == 0 ? "No date" : Day(m.EggDate),
            }, new(async () =>
            {
                if (await MetOriginEditor.PickChoiceAsync(_host, "Where the egg came from", Session.GetLocationChoices(_box, _slot, egg: true), m.EggLocation) is { } v && v != m.EggLocation) ApplyMet(new MetEdit(EggLocation: v));
            }, m.EggLocationName, "where the egg came from."));
            y += 81;
        }
        if (placed)
        {
            Add(new("met", EditKind.Step, Left, Right, y, y + (egg ? 69 : 80))
            {
                Label = m.IsEgg ? "Then it will hatch" : egg ? "Then it hatched at" : "Met at", Icon = "art_origin", Value = m.MetLocationName,
                Note = !m.SupportsMetDate ? "" : m.MetDate.Length == 0 ? "No date" : Day(m.MetDate), End = $"Lv. {m.MetLevel}",
            }, new(async () =>
            {
                if (await MetOriginEditor.PickChoiceAsync(_host, "Where it was met", Session.GetLocationChoices(_box, _slot, egg: false), m.MetLocation) is { } v && v != m.MetLocation) ApplyMet(new MetEdit(MetLocation: v));
            }, m.MetLocationName, egg ? "where it hatched." : "where it was met."));
            y += egg ? 81 : 92;
        }
        // Gen 1 and 2 know neither event marks nor a second ID.
        var later = Session.Generation >= 3;
        Add(new("game", EditKind.Game, Left, later ? Mid + 24 : Right, y, y + 45) { Label = "In the game", Value = m.VersionName, Picture = m.VersionName }, new(GameAsync, m.VersionName, "the game it comes from."));
        if (later) Add(new("fateful", EditKind.Switch, Mid + 28, Right, y, y + 45) { Label = "Fateful", On = m.Fateful },
            new(() => { ApplyMet(new MetEdit(Fateful: !m.Fateful)); return Task.CompletedTask; }, "Fateful encounter", m.Fateful ? "it came from an event." : "not from an event.", Verb: m.Fateful ? "Turn off" : "Turn on"));
        y += 57;
        var end = MathF.Min(Foot - 2, y + 62);
        Add(new("tid", EditKind.Field, Left, later ? Mid - 4 : Right, y, end) { Label = "Trainer ID", Value = m.Ids.TidText, Dark = true }, new(() => EditIdAsync(secret: false), m.Ids.TidText, "Trainer ID.", Verb: "Type"));
        if (later) Add(new("sid", EditKind.Field, Mid, Right, y, end) { Label = "Secret ID", Value = m.Ids.SidText, Dark = true }, new(() => EditIdAsync(secret: true), m.Ids.SidText, "Secret ID.", Verb: "Type"));

        if (Session.SupportsLegalityAnalysis) Do("Suggest all this", "art_legality", () => OfferAsync(LegalityFix.MetInfo), "Y", "Suggest");
        if (egg && Session.SupportsLegalityAnalysis) Do("Suggest the egg", "art_egg", () => OfferAsync(LegalityFix.EggLocation));
        if (m.SupportsWasEgg && !m.IsEgg) Do(m.WasEgg ? "Not from an egg" : "From an egg", "art_egg", () => ApplyMet(new MetEdit(WasEgg: !m.WasEgg)), "X", m.WasEgg ? "No egg" : "Egg");
        if (m.SupportsMetDate || m.SupportsEggDate)
            Do("Another date", "px_calendar", async () =>
            {
                var laid = _spot == "egg" && m.SupportsEggDate || !m.SupportsMetDate;
                if (await MetOriginEditor.EditDateAsync(_host, laid ? "Egg date" : "Met date", laid ? m.EggDate : m.MetDate) is { } date) ApplyMet(laid ? new MetEdit(EggDate: date) : new MetEdit(MetDate: date));
            });
        if (placed)
            Do("Another level", "px_level", async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, "Met level", m.MetLevel, 100, unit: "Lv.") is { } v && v != m.MetLevel) ApplyMet(new MetEdit(MetLevel: v));
            });
        Legalize();

        async Task GameAsync()
        {
            if (await MetOriginEditor.PickChoiceAsync(_host, "Its first game", Session.GetVersionChoices(), m.Version) is { } v && v != m.Version) ApplyMet(new MetEdit(Version: v));
        }
    }

    private async Task EditIdAsync(bool secret)
    {
        var ids = Session.GetMetInfo(_box, _slot).Ids;
        var (now, most) = secret ? (ids.ShownSid, ids.MaxShownSid) : (ids.ShownTid, ids.MaxShownTid);
        if (await StatsPopup.ShowSingleAsync(_host, secret ? "Secret ID" : "Trainer ID", now, most) is not { } v || v == now) return;
        var next = secret ? ids.WithShownSid(v) : ids.WithShownTid(v);
        ApplyMet(new MetEdit(TID: next.Tid, SID: next.Sid));
    }

    // ── Potential ──────────────────────────────────────────────────────────

    private void ApplyPotential(PotentialEdit edit)
    {
        Session.ApplyPotentialEdit(_box, _slot, edit);
        Edited();
    }

    private void Potential()
    {
        var p = Session.GetPotential(_box, _slot);
        var y = 43f;
        void Title(string text) { Add(new($"h{y}", EditKind.Caption, Left, Right, y, y + 17) { Label = text }); y += 18; }

        if (p.SupportsTera)
        {
            Title(p.TeraLocked ? "Tera Type, fixed by its form" : "Tera Type");
            var types = Session.GetTeraTypeChoices();
            var wide = (Right - Left) / 5;
            for (var i = 0; i < types.Count; i++)
            {
                var type = types[i];
                var (r, c) = (i / 5, i % 5);
                Add(new($"tera{type.Id}", EditKind.Type, Left + c * wide, Left + (c + 1) * wide - 3.7f, y + r * 27, y + r * 27 + 24) { Type = type.Id, Value = type.Name, On = type.Id == p.TeraType },
                    new(async () =>
                    {
                        if (p.TeraLocked) await EditorMenu.ShowAsync(_host, "Tera Type", "This Pokémon's Tera Type is fixed by its form and can't be changed.", "OK");
                        else if (type.Id != p.TeraType) ApplyPotential(new PotentialEdit(TeraType: type.Id));
                    }, type.Name, InfoPickers.TeraDetail(type.Id, _detail.Types?.Contains(type.Id) == true), Verb: "Choose"));
            }
            y += (types.Count + 4) / 5 * 27;
        }
        void Six(string key, Func<int, (string Value, bool On, Stop Stop)> each)
        {
            var wide = (Right - Left) / 6;
            for (var i = 0; i < 6; i++)
            {
                var (value, on, stop) = each(i);
                Add(new($"{key}{i}", EditKind.Trained, Left + i * wide, Left + (i + 1) * wide - 3.7f, y, y + 48) { Label = StatShort[i], Value = value, On = on }, stop);
            }
            y += 52;
        }
        if (p.SupportsHyperTrain)
        {
            Title("Hyper Training");
            Six("hyper", i => (p.HyperTrained[i] ? "Trained" : _detail.IVs[i].ToString(CultureInfo.InvariantCulture), p.HyperTrained[i] || _detail.IVs[i] >= 31, new(() =>
            {
                var next = p.HyperTrained.ToArray();
                next[i] = !next[i];
                ApplyPotential(new PotentialEdit(HyperTrained: next));
                return Task.CompletedTask;
            }, StatNames[i], p.HyperTrained[i] ? "trained: it counts as 31 in battle." : $"its IV is {_detail.IVs[i]}.", Verb: p.HyperTrained[i] ? "Undo" : "Train")));
        }
        void Levels(string key, string title, IReadOnlyList<int> values, Func<int, int> most, Func<int[], PotentialEdit> edit, Func<PotentialInfo, IReadOnlyList<int>> fresh)
        {
            Title(title);
            Six(key, i => (values[i].ToString(CultureInfo.InvariantCulture), most(i) > 0 && values[i] >= most(i), new(async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, StatNames[i], values[i], most(i)) is not { } v || v == values[i]) return;
                var next = values.ToArray();
                next[i] = v;
                ApplyPotential(edit(next));
            }, $"{StatNames[i]} {values[i]}", $"of {most(i)}.", Verb: "Type", Turn: Reeled(values[i], 0, Math.Max(most(i), values[i]), v =>
            {
                var next = fresh(Session.GetPotential(_box, _slot)).ToArray();
                next[i] = v;
                ApplyPotential(edit(next));
            }))));
        }
        if (p.SupportsAwakening) Levels("av", "Awakening Values, from candies", p.Awakening, _ => 200, v => new PotentialEdit(Awakening: v), n => n.Awakening);
        if (p.SupportsGanbaru) Levels("gv", "Effort Levels, from Grit", p.Ganbaru, i => p.GanbaruMaximums[i], v => new PotentialEdit(Ganbaru: v), n => n.Ganbaru);
        if (p.SupportsAbilitySlot && p.AbilitySlots.Count > 0)
        {
            Title("Ability");
            var wide = (Right - Left + 4) / p.AbilitySlots.Count;
            for (var i = 0; i < p.AbilitySlots.Count; i++)
            {
                var slot = p.AbilitySlots[i];
                Add(new($"slot{i}", EditKind.Field, Left + i * wide, Left + (i + 1) * wide - 4, y, MathF.Min(Foot - 2, y + 71)) { Label = slot.Id == 2 ? "Hidden" : $"Slot {slot.Id + 1}", Value = Plain(slot.Name), On = slot.Id == p.AbilitySlot, Dark = slot.Id != p.AbilitySlot },
                    new(() => { if (slot.Id != p.AbilitySlot) ApplyPotential(new PotentialEdit(AbilitySlot: slot.Id)); return Task.CompletedTask; }, Plain(slot.Name), Verb: "Choose"));
            }
        }

        if (p.SupportsHyperTrain)
        {
            // What is perfect already gains nothing from it.
            Do("Train every stat", "px_train", () => ApplyPotential(new PotentialEdit(HyperTrained: [.. Enumerable.Range(0, 6).Select(i => p.HyperTrained[i] || _detail.IVs[i] < 31)])), "Y", "Train all",
                off: Enumerable.Range(0, 6).All(i => p.HyperTrained[i] || _detail.IVs[i] >= 31));
            Do("Undo the training", "art_undo", () => ApplyPotential(new PotentialEdit(HyperTrained: [false, false, false, false, false, false])), "X", "Undo", off: !p.HyperTrained.Any(t => t));
        }
        if (p.SupportsAwakening)
        {
            Do("All to 200", AllIcon, () => ApplyPotential(new PotentialEdit(Awakening: [200, 200, 200, 200, 200, 200])));
            Do("Clear them", "px_clear", () => ApplyPotential(new PotentialEdit(Awakening: new int[6])), off: p.Awakening.All(v => v == 0));
        }
        if (p.SupportsGanbaru)
        {
            Do("All maxed", AllIcon, () => ApplyPotential(new PotentialEdit(Ganbaru: p.GanbaruMaximums.ToArray())), p.SupportsHyperTrain ? null : "Y", "All");
            Do("Clear them", "px_clear", () => ApplyPotential(new PotentialEdit(Ganbaru: new int[6])), p.SupportsHyperTrain ? null : "X", "Clear", off: p.Ganbaru.All(v => v == 0));
        }
        if (_cells.Count == 0) { _empty = "Nothing to train here: Hyper Training, Tera Types and ability changes come with later games."; }
        Do("Lv. 100", "px_level", () => Apply(new EntityEdit(Level: 100)), off: _detail.Level >= 100);
        Legalize();
    }

    /// <summary>The ability's own name: its slot stands above it already.</summary>
    private static string Plain(string choice)
    {
        var at = choice.IndexOfAny(['·', ':']);
        return at >= 0 && at < choice.Length - 1 ? choice[(at + 1)..].Trim() : choice;
    }

    // ── Awards ─────────────────────────────────────────────────────────────

    private const int RibbonColumns = 6, RibbonRows = 5, FormColumns = 3, FormRows = 2;

    private void Awards()
    {
        var ribbons = Ask(() => Session.GetRibbons(_box, _slot)) ?? [];
        ReadLegalRibbons();
        var pokerus = Session.GetPokerus(_box, _slot);
        var title = Session.GetAffixedRibbon(_box, _slot);
        var medals = Ask(() => SuperTrainingService.GetMedals(Session, _box, _slot));
        // The fingers have all of them in a list of their own, five across.
        var across = ByTouch ? Across : RibbonColumns;
        var rows = (ribbons.Count + across - 1) / across;
        _rowsMore = ByTouch ? 0 : Math.Max(0, rows - RibbonRows);
        if (!ByTouch) _list = ("rib", RibbonColumns, RibbonRows);
        _row = Math.Clamp(_row, 0, _rowsMore);
        var wide = (Right - Left + 3) / across;
        for (var i = _row * across; i < (ByTouch ? ribbons.Count : Math.Min(ribbons.Count, (_row + RibbonRows) * across)); i++)
        {
            var ribbon = ribbons[i];
            var (r, c) = (i / across - _row, i % across);
            Add(new($"rib{i}", EditKind.Ribbon, Left + c * wide, Left + (c + 1) * wide - 3, 43 + r * 43.6f, 43 + r * 43.6f + 41)
            {
                Picture = AwardsEditor.RibbonIconPath(ribbon.Id, ribbon.MaxValue, ribbon.Value), On = ribbon.Value != 0, Value = ribbon.MaxValue > 1 && ribbon.Value > 0 ? $"{ribbon.Value}" : "",
                Mood = CanGain(ribbon) ? 1 : 0,
            }, new(() => RibbonAsync(ribbon), ribbon.Name, Standing(ribbon) + ".",
                Verb: ribbon.MaxValue > 1 ? "Type" : ribbon.Value != 0 ? "Take it off" : "Give it",
                Turn: ribbon.MaxValue > 1 && !ribbon.IsReadOnly ? Reeled(ribbon.Value, 0, ribbon.MaxValue, v => Count(ribbon.Id, v)) : null));
        }
        var under = 284f + (ByTouch ? Math.Max(0, rows - RibbonRows) * 43.6f : 0);
        if (ribbons.Count > 0)
            Add(new("h1", EditKind.Caption, Left, Right, under - 22, under - 5) { Label = "Ribbons and marks", Value = RibbonCount(ribbons) });

        var fields = new List<(EditCell, Stop)>();
        if (title.Supported) fields.Add((Cell("title") with { Label = "Title", Value = title.SelectedName, Dark = true }, new(() => Editor(AwardsEditor.EditAffixedRibbonAsync), title.SelectedName, "shown with its name.")));
        if (pokerus.Supported || pokerus.Status != PokerusStatus.Susceptible)
        {
            var state = pokerus.Status switch { PokerusStatus.Infectious => $"{pokerus.Days} day{(pokerus.Days == 1 ? "" : "s")}", PokerusStatus.Cured => "Cured", _ => "Never" };
            fields.Add((Cell("pokerus") with { Label = "Pokérus", Value = state, Dark = true }, new(() => Editor(AwardsEditor.EditPokerusAsync), $"Pokérus: {state}", "it doubles the EVs won in battle.")));
        }
        if (medals is not null)
            fields.Add((Cell("medals") with { Label = "Medals", Value = $"{medals.Medals} of {MonSuperTraining.RegularCount + MonSuperTraining.SecretCount}", Dark = true }, new(() => Editor(AwardsEditor.EditSuperTrainingAsync), "Super Training", $"{medals.Medals} medals.")));
        var top = ribbons.Count > 0 ? under : 43f;
        var each = fields.Count == 0 ? 0 : (Right - Left + 4) / fields.Count;
        for (var i = 0; i < fields.Count; i++)
            Add(fields[i].Item1 with { Left = Left + i * each, Right = Left + (i + 1) * each - 4, Top = top, Bottom = top + 43 }, fields[i].Item2);

        if (_cells.Count == 0) { _empty = "This game has no ribbons and no Pokérus."; return; }
        if (title.Supported)
            Do("Wear its title", "px_rarity", async () =>
            {
                var worn = _spot.StartsWith("rib", StringComparison.Ordinal) && int.TryParse(_spot.AsSpan(3), out var i) && i < ribbons.Count ? title.Choices.FirstOrDefault(c => ribbons[i].Id == $"Ribbon{(PKHeX.Core.RibbonIndex)c.Id}") : null;
                if (worn is null) { Edited(await AwardsEditor.EditAffixedRibbonAsync(_host, Session, _box, _slot)); return; }
                Session.SetAffixedRibbon(_box, _slot, worn.Id);
                Edited();
            }, "Y", "Title");
        if (ribbons.Count > 0 && Session.SupportsLegalityAnalysis) Do("Every legal one", AllIcon, AwardAllAsync, "X", "All legal");
        if (ribbons.Count > 0) Do("Clear them all", "px_clear", ClearRibbonsAsync, off: !ribbons.Any(r => !r.IsReadOnly && r.Value != 0));
        Legalize();
    }

    private IReadOnlyDictionary<string, int>? _legalRibbons;
    private int _legalRibbonsOf = -1;

    /// <summary>Which ribbons are legal for it: a whole analysis, read after the verdict and off the main thread.</summary>
    private async void ReadLegalRibbons()
    {
        if (!Session.SupportsLegalityAnalysis || _pending || _legalRibbonsOf == _run) return;
        var (run, session) = (_legalRibbonsOf = _run, Session);
        try
        {
            var read = await Task.Run(() => session.GetObtainableRibbonMaxima(_box, _slot));
            if (run != _run || _closed) return;
            _legalRibbons = read;
            if (_page == 5) Build();
        }
        catch (Exception error) { AppLog.Warn("editor", $"Legal ribbons not read: {error.Message}"); }
    }

    private bool CanGain(RibbonEntry ribbon) => ribbon.Value == 0 && RibbonAlbum.Legal(ribbon, _legalRibbons) == true;

    /// <summary>Whether it has a ribbon, and whether that is legal, or would be.</summary>
    private string Standing(RibbonEntry ribbon)
    {
        if (ribbon.IsReadOnly) return "counted from the others";
        var has = ribbon.MaxValue > 1 ? $"{ribbon.Value} of {ribbon.MaxValue}" : ribbon.Value != 0 ? "it has it" : "not yet";
        return (ribbon.Value, RibbonAlbum.Legal(ribbon, _legalRibbons)) switch
        {
            (0, true) => $"{has}, but legal",
            (_, false) => $"{has}, not legal",
            _ => has,
        };
    }

    private string RibbonCount(IReadOnlyList<RibbonEntry> ribbons) =>
        $"{ribbons.Count(r => r.Value != 0)} of {ribbons.Count}" + (ribbons.Count(CanGain) is > 0 and var more ? $", {more} more legal" : "");

    private async Task RibbonAsync(RibbonEntry ribbon)
    {
        if (ribbon.IsReadOnly)
        {
            await EditorMenu.ShowAsync(_host, ribbon.Name, "The game counts this from the other ribbons. Change those instead.", "OK");
            return;
        }
        var value = ribbon.Value == 0 ? 1 : 0;
        if (ribbon.MaxValue > 1)
        {
            if (await StatsPopup.ShowSingleAsync(_host, ribbon.Name, ribbon.Value, ribbon.MaxValue) is not { } chosen || chosen == ribbon.Value) return;
            value = chosen;
        }
        if (AwardsEditor.TryEdit(() => { Session.SetRibbon(_box, _slot, ribbon.Id, value); return 1; }, out _, out var refusal)) Edited();
        else await EditorMenu.ShowAsync(_host, ribbon.Name, refusal, "OK");
    }

    private async Task AwardAllAsync()
    {
        var session = Session;
        var overlay = LoadingOverlay.Show(_host, "Finding its ribbons…");
        int given;
        try { given = await Task.Run(() => session.AwardAllObtainableRibbons(_box, _slot)); }
        finally { overlay.Close(); }
        Edited(given > 0);
        if (given == 0) await EditorMenu.ShowAsync(_host, "Ribbons", "It has every ribbon it can have.", "OK");
    }

    private async Task ClearRibbonsAsync()
    {
        var keeps = Session.SupportsLegalityAnalysis ? "An event Pokémon keeps its own ribbon." : null;
        if (!await PadMenu.ConfirmAsync(_host, "Clear every ribbon?", keeps, "Clear")) return;
        if (AwardsEditor.TryEdit(() => Session.RemoveAllRibbons(_box, _slot), out var removed, out var refusal)) Edited(removed > 0);
        else await EditorMenu.ShowAsync(_host, "Ribbons", refusal, "OK");
    }

    // ── Form ───────────────────────────────────────────────────────────────

    private void Form()
    {
        var d = _detail;
        var supported = MonFieldService.IsSupported(Session);
        var form = supported ? Ask(() => MonFieldService.GetForm(Session, _box, _slot)) : null;
        var shiny = supported && Session.Generation >= 3 ? Ask(() => MonFieldService.GetShiny(Session, _box, _slot)) : null;
        var argument = supported ? Ask(() => MonFieldService.GetFormArgument(Session, _box, _slot)) : null;
        // In the game first, then what only the other games or a battle have; the one it wears always there.
        var choices = form?.Choices.Where(c => HaXMode.IsOn || (ByTouch && _allForms) || c.Form == form.Form || (c.InGame && !c.BattleOnly)).ToList() ?? [];
        var tiles = choices.Count > 1;
        _rowsMore = tiles ? Math.Max(0, (choices.Count + FormColumns - 1) / FormColumns - FormRows) : 0;
        _row = Math.Clamp(_row, 0, _rowsMore);
        // The fingers have every one of them in a list of their own.
        var shown = ByTouch ? choices.Count : FormRows * FormColumns;
        if (ByTouch) (_row, _rowsMore) = (0, 0);
        else if (tiles) _list = ("form", FormColumns, FormRows);
        if (tiles)
        {
            var wide = (Right - Left + 4) / FormColumns;
            for (var i = _row * FormColumns; i < Math.Min(choices.Count, _row * FormColumns + shown); i++)
            {
                var c = choices[i];
                var (r, k) = (i / FormColumns - _row, i % FormColumns);
                var worn = c.Form == form!.Form;
                Add(new($"form{i}", EditKind.Form, Left + k * wide, Left + (k + 1) * wide - 4, 43 + r * 83, 43 + r * 83 + 79)
                {
                    Value = c.Name, Look = new SpriteLook(d.Species, c.Form, d.IsShiny, worn ? d.Traits : default), On = worn, Dark = c.BattleOnly || !c.InGame,
                }, new(() => SetFormAsync(c, worn), c.Name, worn ? "its form now." : c.BattleOnly ? "it only exists during a battle." : !c.InGame ? "it is not in this game." : _rowsMore > 0 ? $"form {i + 1} of {choices.Count}." : "", Verb: "Choose"));
            }
        }

        var facts = new List<(EditCell, Stop)>();
        if (shiny is not null)
        {
            facts.Add((Cell("pid", EditKind.Fact) with { Label = "PID", Value = MonFieldsEditor.Hex(shiny.Pid) }, new(() => Editor((h, s, b, i) => MonFieldsEditor.EditPidAsync(h, s, b, i, shiny)), $"PID {MonFieldsEditor.Hex(shiny.Pid)}", "it decides whether it is shiny.", Verb: "Type")));
            if (shiny.EncryptionConstant is { } ec)
                facts.Add((Cell("ec", EditKind.Fact) with { Label = "Encryption", Value = MonFieldsEditor.Hex(ec) }, new(() => Editor((h, s, b, i) => MonFieldsEditor.EditEcAsync(h, s, b, i, shiny)), $"Encryption constant {MonFieldsEditor.Hex(ec)}", Verb: "Type")));
        }
        if (argument is not null)
            facts.Add((Cell("argument", EditKind.Fact) with { Label = argument.Label, Value = MonFieldsEditor.ArgumentValue(argument) }, new(() => Editor((h, s, b, i) => MonFieldsEditor.EditArgumentAsync(h, s, b, i, argument)), argument.Label, MonFieldsEditor.ArgumentValue(argument))));

        var top = tiles ? 209f + (ByTouch ? Math.Max(0, (choices.Count + FormColumns - 1) / FormColumns - FormRows) * 83 : 0) : 43f;
        var bottom = tiles && ByTouch ? top + 71 : tiles || facts.Count == 0 ? Foot - 2 : 230;
        var beside = tiles && facts.Count > 0;
        var each = beside ? 101f : (Right - Left + 4) / 2;
        for (var i = 0; i < 2; i++)
        {
            var bright = i == 1;
            var kind = bright && shiny is { SupportsKind: true, Kind: ShinyKind.Square } ? "Square shiny" : bright ? "Shiny" : "Normal";
            Add(new(bright ? "shiny" : "normal", EditKind.Colours, Left + i * each, Left + (i + 1) * each - 4, top, bottom)
            {
                Value = kind, Look = new SpriteLook(d.Species, d.Form, bright, d.Traits), On = d.IsShiny == bright,
            }, new(() => ShinyAsync(bright, shiny), kind, d.IsShiny == bright ? "its colors now." : "", Verb: "Choose"));
        }
        for (var i = 0; i < facts.Count; i++)
        {
            var (cell, stop) = facts[i];
            if (beside)
            {
                var tall = (bottom - top + 4) / Math.Max(3, facts.Count);
                Add(cell with { Left = Left + 202, Right = Right, Top = top + i * tall, Bottom = top + (i + 1) * tall - 4 }, stop);
            }
            else
            {
                var across = (Right - Left + 4) / facts.Count;
                Add(cell with { Left = Left + i * across, Right = Left + (i + 1) * across - 4, Top = 236, Bottom = 280 }, stop);
            }
        }

        Do(d.IsShiny ? "Not shiny" : "Make it shiny", "star", () => ShinyAsync(!d.IsShiny, d.IsShiny ? null : shiny), "Y", d.IsShiny ? "Not shiny" : "Shiny");
        if (shiny is not null) Do("New PID", "art_random", NewPidAsync, "X");
        if (form is not null && _rowsMore > 0) Do("All the forms", ByTouch ? "px_show" : "px_all", () => Editor((h, s, b, i) => MonFieldsEditor.PickFormAsync(h, s, b, i, form)));
        Undo("");
        Legalize();
    }

    private async Task SetFormAsync(FormChoice choice, bool worn)
    {
        if (worn) return;
        var result = MonFieldService.SetForm(Session, _box, _slot, choice.Form);
        Edited(result.Changed);
        var said = string.Join("\n", result.Notes.Append(result.Warning).Where(line => !string.IsNullOrEmpty(line)));
        if (said.Length > 0) await EditorMenu.ShowAsync(_host, choice.Name, said, "OK");
    }

    private async Task ShinyAsync(bool bright, ShinyField? field)
    {
        if (bright && field is { SupportsKind: true }) { Edited(await MonFieldsEditor.PickShinyAsync(_host, Session, _box, _slot, field)); return; }
        if (bright == _detail.IsShiny) return;
        if (MonFieldService.IsSupported(Session) && Session.Generation >= 3) Edited(MonFieldService.SetShinyKind(Session, _box, _slot, bright ? ShinyKind.Star : ShinyKind.None));
        else Apply(new EntityEdit(IsShiny: bright));
    }

    /// <summary>Another PID that keeps what it is: its colours, and where the PID says them its nature, gender and ability.</summary>
    private Task NewPidAsync()
    {
        Edited(Session.RerollNatureKeepShiny(_box, _slot, _detail.Nature));
        return Task.CompletedTask;
    }

    // ── Trainers ───────────────────────────────────────────────────────────

    private void Trainers()
    {
        var d = _detail;
        var t = MonFieldService.IsSupported(Session) ? Ask(() => MonFieldService.GetTrainers(Session, _box, _slot)) : null;
        var ids = Ask(() => Session.GetMetInfo(_box, _slot))?.Ids;
        var kept = t is { HasHandler: true, HandlerName.Length: > 0 };
        var away = kept && t!.CurrentHandler == 1;
        void Edit(TrainerFieldsEdit edit) { MonFieldService.ApplyTrainerEdit(Session, _box, _slot, edit); Edited(); }

        void Block(string key, float a, string label, string name, Stop named, int? gender, Func<Task> sex, IReadOnlyList<(string Key, string Label, string Value, Stop Stop)> facts, int friendship, Func<Task> bond, Action<int> give, MemoryField? memory, bool holds)
        {
            Add(new(key + "block", EditKind.Trainer, Left, Right, a, a + (memory is null ? 104 : 141)) { Label = label, On = holds, End = holds && kept ? "It is with them now" : "" });
            Add(new(key, EditKind.Bare, Left + 4, Right - (gender is null ? 6 : 44), a + 25, a + 57) { Value = name }, named);
            if (gender is { } g)
                Add(new(key + "g", EditKind.Bare, Right - 41, Right - 7, a + 25, a + 57) { Icon = g == 1 ? "art_female" : "art_male", Ink = g == 1 ? Pksm.Female : Pksm.SignalBlue }, new(sex, MonFieldsEditor.Gender(g), "the Trainer's gender."));
            for (var i = 0; i < facts.Count; i++)
                Add(new(facts[i].Key, EditKind.Bare, Left + 4 + i * 98, Left + 100 + i * 98, a + 60, a + 96) { Label = facts[i].Label, Value = facts[i].Value }, facts[i].Stop);
            if (Session.Generation >= 2) Add(new(key + "f", EditKind.Bare, Left + 200, Right - 7, a + 60, a + 96) { Label = "Friendship", Value = friendship.ToString(CultureInfo.InvariantCulture), Numbers = [friendship] }, new(bond, $"Friendship {friendship}", "of 255.", Verb: "Type", Turn: Reeled(friendship, 0, 255, give)));
            if (memory is not null)
                Add(new(key + "m", EditKind.Memory, Left + 7, Right - 7, a + 100, a + 135) { Value = memory.Editable ? memory.Memory == 0 ? "No memory yet." : memory.Text : memory.Reason ?? "No memory here." },
                    new(() => Editor((h, s, b, i) => MonFieldsEditor.EditMemoryAsync(h, s, b, i, memory)), "Its memory"));
        }
        async Task Bond(string title, int now, Func<int, TrainerFieldsEdit> edit)
        {
            if (await StatsPopup.ShowSingleAsync(_host, title, now, 255) is { } v && v != now) Edit(edit(v));
        }
        async Task Sex(string title, Func<int, TrainerFieldsEdit> edit)
        {
            if (await MonFieldsEditor.AskGenderAsync(_host, title) is { } g) Edit(edit(g));
        }

        var first = new List<(string, string, string, Stop)>();
        if (ids is { } own)
        {
            first.Add(("tid", "Trainer ID", own.TidText, new(() => EditIdAsync(secret: false), own.TidText, "Trainer ID.", Verb: "Type")));
            if (Session.Generation >= 3) first.Add(("sid", "Secret ID", own.SidText, new(() => EditIdAsync(secret: true), own.SidText, "Secret ID.", Verb: "Type")));
        }
        Block("ot", 43, "Its first Trainer", d.OriginalTrainer, new(EditOtAsync, d.OriginalTrainer, "its first Trainer.", Verb: "Type"),
            t?.OtGender, () => Sex("Its first Trainer", g => new(OtGender: g)), first, t is { HasHandler: true } ? t.OtFriendship : d.Friendship,
            () => t is { HasHandler: true } ? Bond("Friendship", t.OtFriendship, f => new(OtFriendship: f)) : EditFriendshipAsync(),
            v => { if (t is { HasHandler: true }) Edit(new(OtFriendship: v)); else Apply(new EntityEdit(Friendship: v)); },
            t is null ? null : Ask(() => MonFieldService.GetMemory(Session, _box, _slot, handler: false)), !away);

        if (t is { HasHandler: true })
        {
            var then = new List<(string, string, string, Stop)>();
            if (kept && t.HandlerLanguage is { } language)
            {
                var languages = MonFieldService.GetHandlerLanguageChoices(Session, _box, _slot);
                var spoken = languages.FirstOrDefault(l => l.Id == language)?.Name ?? "None";
                then.Add(("htl", "Language", spoken, new(async () =>
                {
                    if (await PickerMenu.ShowAsync(_host, "Language", languages.Select(l => new PickItem(l.Id, l.Name)).ToList(), language) is { } pick && pick.Id != language) Edit(new(HandlerLanguage: pick.Id));
                }, spoken)));
            }
            var top = _cells.First(c => c.Key == "otblock").Bottom + 5;
            var rename = new Stop(async () =>
            {
                var name = await TextPopup.ShowLineAsync(_host, "The Trainer it was traded to", "Empty if it was never traded.", t.HandlerName, maxLength: t.MaxNameLength);
                if (name is not null && name != t.HandlerName) Edit(new(HandlerName: name[..Math.Min(name.Length, t.MaxNameLength)]));
            }, kept ? t.HandlerName : "Never traded", "the Trainer it was traded to.", Verb: "Type");
            if (kept)
                Block("ht", top, "Traded to", t.HandlerName, rename, t.HandlerGender, () => Sex("Traded to", g => new(HandlerGender: g)), then, t.HandlerFriendship,
                    () => Bond("Friendship", t.HandlerFriendship, f => new(HandlerFriendship: f)), v => Edit(new(HandlerFriendship: v)), Ask(() => MonFieldService.GetMemory(Session, _box, _slot, handler: true)), away);
            else Add(new("ht", EditKind.Field, Left, Right, top, top + 48) { Label = "Traded to", Value = "Nobody yet", Dark = true }, rename);
        }

        Do("Make it mine", "art_card", MakeMineAsync, "Y", "Mine");
        if (kept) Do("Change who has it", "px_link", () => Edit(new(CurrentHandler: away ? 0 : 1)), "X", "Who has it");
        if (Session.Generation >= 2) Do("Friendship 255", "art_friendship", () =>
        {
            if (t is { HasHandler: true }) Edit(away ? new(HandlerFriendship: 255) : new(OtFriendship: 255));
            else Apply(new EntityEdit(Friendship: 255));
        }, off: (away ? t!.HandlerFriendship : t is { HasHandler: true } ? t.OtFriendship : d.Friendship) >= 255);
        Legalize();
    }

    private async Task EditOtAsync()
    {
        var text = await TypeAsync("ot", "Its first Trainer", _detail.OriginalTrainer);
        if (!string.IsNullOrWhiteSpace(text) && text.Trim() != _detail.OriginalTrainer) Apply(new EntityEdit(OriginalTrainer: text.Trim()));
    }

    // ── Looks ──────────────────────────────────────────────────────────────

    private static readonly string[] ContestNames = ["Cool", "Beauty", "Cute", "Smart", "Tough", "Sheen"];
    private static readonly SKColor[] ContestInks = [new(240, 110, 70), new(90, 150, 250), new(250, 140, 190), new(110, 210, 120), new(245, 210, 80), new(190, 220, 255)];

    private void ApplyLooks(CosmeticEdit edit)
    {
        Session.ApplyCosmeticEdit(_box, _slot, edit);
        Edited();
    }

    private void Looks()
    {
        var c = Session.GetCosmetics(_box, _slot);
        var y = 43f;
        void Title(string text) { Add(new($"h{y}", EditKind.Caption, Left, Right, y, y + 17) { Label = text }); y += 18; }
        var wide = (Right - Left + 4) / 6;
        if (c.ContestStats.Count == 6)
        {
            Title("Contest");
            for (var i = 0; i < 6; i++)
            {
                var stat = i;
                var now = c.ContestStats[i];
                var before = c.ContestStats.ToArray();
                Add(new($"contest{i}", EditKind.Bar, Left + i * wide, Left + (i + 1) * wide - 4, y, y + 111) { Label = ContestNames[i], Value = $"{now}", Numbers = [now], Ink = ContestInks[i] },
                    new(null, $"{ContestNames[i]} {now}", "255 is the most.", Turn: new(by =>
                    {
                        var next = c.ContestStats.ToArray();
                        next[stat] = by switch { 2 => 255, -2 => 0, > 0 => Math.Min(255, now + 5 - now % 5), _ => Math.Max(0, now - (now % 5 == 0 ? 5 : now % 5)) };
                        if (next[stat] != now) ApplyLooks(new CosmeticEdit(ContestStats: next));
                    }, () => ApplyLooks(new CosmeticEdit(ContestStats: before)))
                    {
                        Now = () => now, Most = 255,
                        Set = v =>
                        {
                            var next = Session.GetCosmetics(_box, _slot).ContestStats.ToArray();
                            next[stat] = v;
                            ApplyLooks(new CosmeticEdit(ContestStats: next));
                        },
                    }));
            }
            y += 114;
        }
        if (c.Markings.Count > 0)
        {
            Title("Marks");
            for (var i = 0; i < c.Markings.Count; i++)
            {
                var at = i;
                var mark = c.Markings[i];
                Add(new($"mark{i}", EditKind.Mark, Left + i * wide, Left + (i + 1) * wide - 4, y, y + 36) { Label = mark.Name, Mood = mark.Value },
                    new(() =>
                    {
                        var next = c.Markings.Select(m => m.Value).ToArray();
                        next[at] = (next[at] + 1) % (mark.MaxValue + 1);
                        ApplyLooks(new CosmeticEdit(Markings: next));
                        return Task.CompletedTask;
                    }, mark.Name, mark.Value switch { 0 => "off.", 1 when mark.MaxValue > 1 => "blue.", 2 => "red.", _ => "on." }));
            }
            y += 46;
        }

        var facts = new List<(EditCell Cell, Stop Stop)>();
        void Fact(string key, string label, string value, string icon, Func<Task> run, string more = "", string verb = "Type", Turn? turn = null) =>
            facts.Add((Cell(key, EditKind.Fact) with { Label = label, Value = value, Icon = icon }, new(run, $"{label}: {value}", more, Verb: verb, Turn: turn)));
        void Switch(string key, string label, bool on, string icon, CosmeticEdit edit) =>
            facts.Add((Cell(key, EditKind.Fact) with { Label = label, On = on, Mood = 1, Icon = icon }, new(() => { ApplyLooks(edit); return Task.CompletedTask; }, label, on ? "on." : "off.", Verb: on ? "Turn off" : "Turn on")));
        if (c.SupportsSize || c.SupportsScale)
        {
            var size = c.SupportsScale ? c.Scale : c.HeightScalar;
            Fact("size", "Size", $"{size switch { 0 => "XXXS", 255 => "XXXL", < 25 => "XXS", < 60 => "XS", < 100 => "S", <= 155 => "M", <= 195 => "L", <= 230 => "XL", _ => "XXL" }}, {size}", "px_range", () => Editor(CosmeticsEditor.EditSizeAsync), "of 255.", "Change");
        }
        if (c.SupportsDynamax)
        {
            Fact("dynamax", "Dynamax Level", $"{c.DynamaxLevel} of 10", "px_level", async () =>
            {
                if (await StatsPopup.ShowSingleAsync(_host, "Dynamax Level", c.DynamaxLevel, 10) is { } v && v != c.DynamaxLevel) ApplyLooks(new CosmeticEdit(DynamaxLevel: v));
            }, "more HP when it Dynamaxes.", turn: Reeled(c.DynamaxLevel, 0, 10, v => ApplyLooks(new CosmeticEdit(DynamaxLevel: v))));
            Switch("giga", "Gigantamax", c.CanGigantamax, "px_battle", new CosmeticEdit(CanGigantamax: !c.CanGigantamax));
        }
        if (MonFieldService.IsSupported(Session) && Ask(() => MonFieldService.GetStatNature(Session, _box, _slot) is { } n ? (object)n : null) is int mint)
            Fact("mint", "Mint", mint == _detail.Nature ? "None" : Named(_data.NatureNames, mint), "px_nature", () => Editor((h, s, b, i) => MonFieldsEditor.PickMintAsync(h, s, b, i, _data)), "its stats follow this nature.", "Change");
        if (c.SupportsFavorite) Switch("favourite", "Favorite", c.IsFavorite, "star", new CosmeticEdit(IsFavorite: !c.IsFavorite));
        if (c.SupportsAlpha) Switch("alpha", "Alpha", c.IsAlpha, "px_battle", new CosmeticEdit(IsAlpha: !c.IsAlpha));
        if (c.SupportsSociability)
            Fact("social", "Sociability", $"{c.Sociability}", "px_link", async () =>
            {
                var now = (int)Math.Min(c.Sociability, int.MaxValue);
                if (await StatsPopup.ShowSingleAsync(_host, "Sociability", now, int.MaxValue) is { } v && v != now) ApplyLooks(new CosmeticEdit(Sociability: (uint)v));
            });
        var care = c.SupportsAffection || c.SupportsFullnessEnjoyment;
        if (facts.Count > 0)
        {
            var columns = facts.Count > 4 && y > 180 ? 3 : 2;
            var rows = (facts.Count + columns - 1) / columns;
            var tall = MathF.Min(48, (Foot - 2 - y + 4) / rows);
            var across = (Right - Left + 4) / columns;
            for (var i = 0; i < facts.Count; i++)
            {
                var (row, column) = (i / columns, i % columns);
                Add(facts[i].Cell with { Left = Left + column * across, Right = Left + (column + 1) * across - 4, Top = y + row * tall, Bottom = y + (row + 1) * tall - 4 }, facts[i].Stop);
            }
        }
        if (_cells.Count == 0)
        {
            if (!care) { _empty = "This game keeps no contest stats, marks or size."; return; }
            _empty = "Only its care is kept in this game.";
        }

        if (c.ContestStats.Count == 6)
        {
            Do("Max for contests", "art_achievements", () => ApplyLooks(new CosmeticEdit(ContestStats: [255, 255, 255, 255, 255, 255])), "Y", "Contests", off: c.ContestStats.All(v => v == 255));
            Do("Clear the contests", "px_clear", () => ApplyLooks(new CosmeticEdit(ContestStats: new int[6])), off: c.ContestStats.All(v => v == 0));
        }
        if (care) Do("Cooking and care", "px_heal", () => Editor(CosmeticsEditor.EditCareAsync));
        if (c.SupportsSize || c.SupportsScale)
            Do("Biggest size", "px_range", () => ApplyLooks(new CosmeticEdit(HeightScalar: c.SupportsSize ? 255 : null, WeightScalar: c.SupportsSize ? 255 : null, Scale: c.SupportsScale ? 255 : null)));
        if (c.Markings.Count > 0) Do("Clear the marks", "px_delete", () => ApplyLooks(new CosmeticEdit(Markings: new int[c.Markings.Count])), "X", "Marks", off: c.Markings.All(m => m.Value == 0));
        Legalize();
    }

    // ── Egg ────────────────────────────────────────────────────────────────

    private void Egg()
    {
        if (!EggService.IsSupported(Session))
        {
            _empty = "This game has no eggs to change here.";
            return;
        }
        var e = EggService.Get(Session, _box, _slot);
        if (!e.IsEgg)
        {
            Add(new("cycles", EditKind.Egg, Left, 270, 43, Foot - 2) { Note = e.MakeEggRefusal is null ? $"{e.Species} could\nbe in there" : "Not an egg" });
            Add(new("words", EditKind.Words, 274, Right, 43, Foot - 2)
            {
                Value = e.MakeEggRefusal ?? $"{e.Species} can go back into its egg. It loses its level, its moves and its ribbons, and keeps its nature and IVs{(e.Judged ? " where that is legal" : " and its colors")}.",
            });
            Do("Turn into an egg", "art_egg", async () =>
            {
                if (await PadMenu.ConfirmAsync(_host, "Turn into an egg?", $"{e.Species} loses its level, moves and ribbons.", "Turn into an egg")) await Say(EggService.MakeEgg(Session, _box, _slot));
            }, "Y", "Egg", off: e.MakeEggRefusal is not null);
            Undo("X");
            Legalize();
            return;
        }

        var most = Math.Max(1, e.MaxHatchCounter);
        Add(new("cycles", EditKind.Egg, Left, 270, 43, Foot - 2)
        {
            Value = $"{e.HatchCounter}", Numbers = [Math.Max(0, most - e.HatchCounter), most],
            Note = $"cycle{(e.HatchCounter == 1 ? "" : "s")} left\nabout {e.StepsLeft:N0} steps",
        }, new(async () =>
        {
            if (await StatsPopup.ShowSingleAsync(_host, "Cycles left", e.HatchCounter, e.MaxHatchCounter, min: e.MinHatchCounter) is { } v && v != e.HatchCounter) await Say(EggService.SetHatchCounter(Session, _box, _slot, v), quiet: true);
        }, $"{e.HatchCounter} cycles left", $"{e.MinHatchCounter} to {e.MaxHatchCounter}.", Verb: "Type",
            Turn: Reeled(e.HatchCounter, Math.Min(e.HatchCounter, e.MinHatchCounter), Math.Max(e.HatchCounter, e.MaxHatchCounter), v => Hatches(EggService.SetHatchCounter(Session, _box, _slot, v)))));

        var met = Ask(() => Session.GetMetInfo(_box, _slot));
        if (met is not null)
            Add(new("from", EditKind.Field, 274, Right, 43, 103) { Label = "From", Value = met.EggLocationName, Note = met.EggDate.Length == 0 ? "No date" : Day(met.EggDate) },
                new(async () =>
                {
                    if (await MetOriginEditor.PickChoiceAsync(_host, "Where the egg came from", Session.GetLocationChoices(_box, _slot, egg: true), met.EggLocation) is { } v && v != met.EggLocation) ApplyMet(new MetEdit(EggLocation: v));
                }, met.EggLocationName, "its date is on the Met page."));
        var ability = _detail.AbilityName ?? Named(_data.AbilityNames, _detail.Ability);
        Add(new("inside", EditKind.Field, 274, Right, 107, 167) { Label = "It will be", Value = e.Species, Note = $"{Named(_data.NatureNames, _detail.Nature)}, {ability}" });
        Add(new("h1", EditKind.Caption, 274, Right, 171, 188) { Label = "Starting moves" });
        var moves = e.Moves.Concat(Enumerable.Repeat(0, 4)).Take(4).ToArray();
        for (var i = 0; i < 4; i++)
        {
            var slot = i;
            var name = moves[i] == 0 ? "" : Named(_data.MoveNames, moves[i]);
            Add(new($"start{i}", EditKind.Small, 274, Right, 191 + i * 34.4f, 191 + i * 34.4f + 31) { Value = name, Type = moves[i] == 0 ? -1 : InfoPickers.Info?.GetMove(Session, moves[i])?.Type ?? -1 },
                new(() => StartingMoveAsync(moves, slot), name.Length == 0 ? "No move" : name));
        }

        Do("Hatch it now", "art_egg", async () =>
        {
            if (await PadMenu.ConfirmAsync(_host, "Hatch it now?", $"The {e.Species} joins the Pokédex.", "Hatch")) await Say(EggService.Hatch(Session, _box, _slot));
        }, "Y", "Hatch");
        Do("One step left", "px_next", () => Say(EggService.SetHatchCounter(Session, _box, _slot, e.MinHatchCounter), quiet: true), "X", "One step", off: e.HatchCounter <= e.MinHatchCounter);
        Undo("");
        Legalize();
    }

    private async Task Say(GenerationOutcome outcome, bool quiet = false)
    {
        Edited(outcome.Success);
        _wide = true;
        if (!quiet || !outcome.Success) await EditorMenu.ShowAsync(_host, "Egg", outcome.Message, "OK");
    }

    private async Task StartingMoveAsync(int[] moves, int which)
    {
        var items = new List<PickItem> { new(0, "None", Detail: "Leave this slot empty") };
        items.AddRange(EggService.GetEggMoveChoices(Session, _box, _slot).Select(c => new PickItem(c.Move, c.Name, Detail: c.Source)));
        if (await PickerMenu.ShowAsync(_host, $"Starting move {which + 1}", items, moves[which]) is not { } pick || pick.Id == moves[which]) return;
        var next = moves.ToArray();
        // One it knows already changes places.
        if (pick.Id != 0 && Array.IndexOf(next, pick.Id) is >= 0 and var other) next[other] = next[which];
        next[which] = pick.Id;
        await Say(EggService.SetEggMoves(Session, _box, _slot, next), quiet: true);
    }
}
