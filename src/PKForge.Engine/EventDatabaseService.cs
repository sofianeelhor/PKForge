using System.Collections.Concurrent;
using PKForge.Domain;
using PKForge.Engine.BoundlessBlack2;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// Adapts PKHeX.Core's embedded Mystery Gift database (every real distribution,
/// bundled offline). Gifts are matched to the open save's entity context so only
/// receivable cards are offered. Pokémon cards go into a box; item cards into the bag.
/// </summary>
public sealed class EventDatabaseService : IEventDatabaseService
{
    /// <summary>Card content hash → the gallery file it was loaded from (event name, language).</summary>
    private static readonly ConcurrentDictionary<string, (int Generation, string File)> Sources = new(StringComparer.Ordinal);

    /// <summary>
    /// Remembers which gallery file every card in <paramref name="folder"/> came from, so the
    /// album can show English event names, languages and regions. PKHeX's local tables keep
    /// only the card bytes; this keeps the file names beside them, keyed by content.
    /// </summary>
    /// <param name="generation">Whose cards these are: they take the place of the same generation's, the others stay.</param>
    public static void IndexArchive(string folder, int generation = 0)
    {
        foreach (var (key, known) in Sources)
            if (known.Generation == generation) Sources.TryRemove(key, out _);
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try
            {
                var info = new FileInfo(file);
                if (!MysteryGift.IsMysteryGift(info.Length)) continue;
                if (MysteryGift.GetMysteryGift(File.ReadAllBytes(file), info.Extension) is not { } gift) continue;
                if (ContentKey(gift) is { } key)
                    Sources.TryAdd(key, (generation, Path.GetRelativePath(folder, file).Replace('\\', '/')));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // One unreadable file never costs the album its other names.
            }
        }
    }

    /// <summary>A content fingerprint (FNV-1a 64 + length): cheap, platform-neutral, and
    /// equal exactly when two cards carry the same bytes.</summary>
    private static string? ContentKey(MysteryGift gift)
    {
        if (gift is not DataMysteryGift data) return null;
        var bytes = data.Write();
        var hash = 14695981039346656037UL;
        foreach (var b in bytes)
            hash = (hash ^ b) * 1099511628211UL;
        return $"{bytes.Length:x}:{hash:x16}";
    }

    public IReadOnlyList<EventGift> GetGifts(ISaveEngineSession session)
    {
        if (GiftSave(session) is not { } save) return [];
        var strings = GameInfo.Strings;
        var result = new List<EventGift>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal); // content key → index in result
        var raw = GetRawGifts(save);
        for (var index = 0; index < raw.Count; index++)
        {
            var gift = raw[index];
            var kind = gift.IsEntity && gift.Species > 0 ? EventGiftKind.Pokemon
                : (gift.IsItem && gift.ItemID > 0) || LegendsZaMission.Of(gift) is not null ? EventGiftKind.Item
                : (EventGiftKind?)null;
            if (kind is null) continue;

            var key = ContentKey(gift);
            var source = key is null ? null : Sources.GetValueOrDefault(key).File;
            var entry = new EventGift(
                index,
                TitleOf(gift, raw, strings),
                gift.CardHeader,
                kind == EventGiftKind.Pokemon ? gift.Species : 0,
                kind == EventGiftKind.Pokemon ? gift.LevelMin : 0,
                kind == EventGiftKind.Pokemon && gift.IsShiny,
                gift.CardID,
                gift.Generation,
                CardLanguage(gift),
                CardYear(gift, source),
                kind.Value,
                Describe(gift, kind.Value, source, strings));

            // The embedded database and the gallery overlap: one card, shown once - the
            // copy that knows its gallery file wins (it carries the English event name).
            if (key is not null && seen.TryGetValue(key, out var existing))
            {
                if (result[existing].Details?.SourceFile is null && source is not null) result[existing] = entry;
                continue;
            }
            if (key is not null) seen[key] = result.Count;
            result.Add(entry);
        }
        // Pokémon cards first (the order callers have always seen), item cards after them.
        return [.. result.Where(g => g.Kind == EventGiftKind.Pokemon), .. result.Where(g => g.Kind == EventGiftKind.Item)];
    }

    /// <summary>The card's own title. A Z-A mission takes the mission's name, and a card given in several
    /// patterns says which: they share one number and one title, and their Pokémon can look the same.</summary>
    private static string TitleOf(MysteryGift gift, IReadOnlyList<MysteryGift> all, GameStrings strings)
    {
        if (LegendsZaMission.Of(gift) is { } mission) return mission.Title;
        var title = gift.CardTitle.Replace('　', ' ').Trim();
        if (gift is not WA9 { IsEntity: true } card || !all.Any(o => o is WA9 && o.CardID == card.CardID && o.Species == card.Species && o.Form != card.Form)) return title;
        var form = FormConverter.GetStringFromForm(card.Species, card.Form, strings, GameInfo.GenderSymbolASCII, card.Context);
        return form.Length > 0 ? $"{title} ({form})" : title;
    }

    /// <summary>The game whose tables describe the card: PKHeX says Scarlet for a Z-A card that names no game.</summary>
    private static GameVersion GameOf(MysteryGift gift) => gift is WA9 ? GameVersion.ZA : gift.Version;

    /// <summary>The printed facts, resolved to English names. Every read is guarded: a
    /// malformed card loses a fact, never the album.</summary>
    private static EventGiftDetails Describe(MysteryGift gift, EventGiftKind kind, string? source, GameStrings strings)
    {
        static string Name(string[] list, int id) => id > 0 && id < list.Length ? list[id] : "";
        static T Try<T>(Func<T> read, T fallback)
        {
            try { return read(); }
            catch (Exception e) when (e is not OutOfMemoryException) { return fallback; }
        }

        var details = new EventGiftDetails
        {
            SourceFile = source,
            Format = gift.Type,
            Date = CardDate(gift, source),
            Items = kind == EventGiftKind.Item ? Try(() => ItemsOf(gift, strings), []) : [],
            Opens = LegendsZaMission.Of(gift)?.Opens ?? "",
        };
        if (kind != EventGiftKind.Pokemon) return details;

        var ot = Try(() => gift.OriginalTrainerName?.Trim() ?? "", "");
        return details with
        {
            Form = Try(() => (int)gift.Form, 0),
            IsEgg = Try(() => gift.IsEgg, false),
            Ball = Try(() => (int)gift.Ball, 0),
            BallName = Try(() => Name(strings.balllist, gift.Ball), ""),
            HeldItem = Try(() => gift.HeldItem, 0),
            HeldItemName = Try(() => Name(strings.itemlist, gift.HeldItem), ""),
            Moves = Try(() => MovesOf(gift, strings), []),
            MoveIds = Try(() => MoveIdsOf(gift), []),
            FixedNature = Try(() => gift is INature n && n.Nature.IsFixed && (int)n.Nature < strings.natures.Length ? strings.natures[(int)n.Nature] : "", ""),
            FixedAbility = Try(() => FixedAbilityOf(gift, strings), ""),
            PerfectIvs = Try(() => PerfectIvsOf(gift), 0),
            OriginalTrainer = ot,
            TrainerId = ot.Length == 0 ? "" : Try(() => gift.TrainerIDDisplayFormat == TrainerIDFormat.SixDigit
                ? gift.DisplayTID.ToString("000000") : gift.TID16.ToString("00000"), ""),
            // PKHeX numbers the places that share a name ("a lovely place (40001)"), to tell them apart in a list.
            MetLocation = Try(() => gift.Location == 0 ? "" : System.Text.RegularExpressions.Regex.Replace(
                GameInfo.GetLocationName(false, gift.Location, gift.Generation, gift.Generation, GameOf(gift)) ?? "", @" \(\d+\)$", ""), ""),
        };
    }

    private static IReadOnlyList<string> MovesOf(MysteryGift gift, GameStrings strings)
    {
        var moves = gift.Moves;
        return new[] { moves.Move1, moves.Move2, moves.Move3, moves.Move4 }
            .Where(m => m > 0 && m < strings.movelist.Length)
            .Select(m => strings.movelist[m])
            .ToArray();
    }

    private static IReadOnlyList<int> MoveIdsOf(MysteryGift gift)
    {
        var moves = gift.Moves;
        return new[] { (int)moves.Move1, moves.Move2, moves.Move3, moves.Move4 }.Where(m => m > 0).ToArray();
    }

    /// <summary>The ability a card pins (first, second or hidden), by name; empty when it can roll.</summary>
    private static string FixedAbilityOf(MysteryGift gift, GameStrings strings)
    {
        var index = gift.Ability switch
        {
            AbilityPermission.OnlyFirst => 0,
            AbilityPermission.OnlySecond => 1,
            AbilityPermission.OnlyHidden => 2,
            _ => -1,
        };
        if (index < 0) return "";
        var personal = GameData.GetPersonal(GameOf(gift)).GetFormEntry(gift.Species, gift.Form);
        if (index >= personal.AbilityCount) return "";
        var ability = personal.GetAbilityAtIndex(index);
        return ability > 0 && ability < strings.abilitylist.Length ? strings.abilitylist[ability] : "";
    }

    /// <summary>IVs the card fixes at 31, or the flawless count it guarantees, whichever is more.</summary>
    private static int PerfectIvsOf(MysteryGift gift)
    {
        Span<int> ivs = stackalloc int[6];
        gift.GetIVs(ivs);
        var fixedPerfect = 0;
        foreach (var iv in ivs) if (iv == 31) fixedPerfect++;
        var flawless = gift is IFlawlessIVCount f ? f.FlawlessIVCount : 0;
        return Math.Max(fixedPerfect, flawless);
    }

    private static IReadOnlyList<EventGiftItem> ItemsOf(MysteryGift gift, GameStrings strings)
    {
        if (LegendsZaMission.Of(gift) is { } mission) return [.. mission.Items.Select(i => new EventGiftItem(i.Item, strings.itemlist[i.Item], i.Quantity))];
        Func<int, int>? item = null, quantity = null;
        switch (gift)
        {
            case WC7 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WB7 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WC8 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WB8 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WA8 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WC9 c: item = c.GetItem; quantity = c.GetQuantity; break;
            case WA9 c: item = c.GetItem; quantity = c.GetQuantity; break;
        }
        string NameOf(int id) => id > 0 && id < strings.itemlist.Length && strings.itemlist[id].Length > 0 ? strings.itemlist[id] : $"Item {id}";
        if (item is null || quantity is null)
            return [new EventGiftItem(gift.ItemID, NameOf(gift.ItemID), Math.Max(1, gift.Quantity))];

        var items = new List<EventGiftItem>();
        for (var i = 0; i < 6; i++)
        {
            var id = item(i);
            if (id == 0) break;
            items.Add(new EventGiftItem(id, NameOf(id), Math.Max(1, quantity(i))));
        }
        return items;
    }

    /// <summary>
    /// Blank saves of a generation's games, held by the open save's trainer: what the cards of games
    /// other than the open one are read from and made for, on their way to the Bank.
    /// </summary>
    public IReadOnlyList<ISaveEngineSession> StandIns(ISaveEngineSession session, int generation)
    {
        GameVersion[] games = generation switch
        {
            4 => [GameVersion.Pt], 5 => [GameVersion.B2], 6 => [GameVersion.AS], 7 => [GameVersion.UM, GameVersion.GE],
            8 => [GameVersion.SW, GameVersion.BD, GameVersion.PLA], 9 => [GameVersion.VL, GameVersion.ZA], _ => [],
        };
        var trainer = session.GetTrainer();
        var language = (LanguageID)(GetSaveProfile(session)?.Language ?? 0);
        if (language is LanguageID.None or LanguageID.UNUSED_6 || !Enum.IsDefined(language)) language = LanguageID.English;
        // The first games in Chinese are Sun and Moon.
        if (generation < 7 && language > LanguageID.Korean) language = LanguageID.English;
        return [.. games.Select(game =>
        {
            var save = BlankSaveFile.Get(game, trainer.Name.Length > 0 ? trainer.Name : "PKForge", language);
            save.TID16 = (ushort)trainer.TID;
            save.SID16 = (ushort)trainer.SID;
            save.Gender = (byte)Math.Clamp(trainer.Gender, 0, 1);
            return new SaveEngineSession(save, null);
        })];
    }

    public EventGiftSaveProfile? GetSaveProfile(ISaveEngineSession session) => session switch
    {
        SaveEngineSession engineSession => new EventGiftSaveProfile(
            engineSession.SaveFile.Generation,
            engineSession.SaveFile.Language,
            engineSession.GameNames.Count > 0 ? engineSession.GameNames[0] : engineSession.SaveFile.Version.ToString()),
        BoundlessBlack2EngineSession boundless when boundless.StandIn(GameVersion.B2) is var standIn =>
            new EventGiftSaveProfile(standIn.Generation, standIn.Language, BoundlessBlack2EngineSession.GameName),
        _ => null,
    };

    /// <summary>
    /// The save a card is made for. A Boundless Black 2 save gets Black 2's cards, made with its
    /// trainer on a blank Black 2 (<see cref="BoundlessBlack2EngineSession.StandIn"/>), then brought
    /// in the way a Pokémon from Black 2 comes.
    /// </summary>
    private static SaveFile? GiftSave(ISaveEngineSession session) => session switch
    {
        SaveEngineSession engineSession => engineSession.SaveFile,
        BoundlessBlack2EngineSession boundless => boundless.StandIn(GameVersion.B2),
        _ => null,
    };

    /// <summary>The card's language restriction, the way distributions expressed it: gen 5
    /// PGFs and gen 6/7 wonder cards carry a RestrictLanguage byte (0 = every language).
    /// Gen 4 cards have none and gen 8+ cards are multilingual (per-language OT slots that
    /// the receive path resolves itself), so both report 0 = never blocked by language.</summary>
    private static int CardLanguage(MysteryGift gift) => gift switch
    {
        PGF pgf => pgf.RestrictLanguage,
        WC6 wc6 => wc6.RestrictLanguage,
        WC7 wc7 => wc7.RestrictLanguage,
        _ => 0,
    };

    /// <summary>The year on the card itself, when the format stores a distribution date;
    /// gen 4 cards and gen 8+ cards carry none, so they report null (undated).</summary>
    private static int? CardYear(MysteryGift gift, string? source) => CardDate(gift, source)?.Year;

    /// <summary>PKHeX stamps today's date into cards read from .wc6full / .wc7full
    /// distribution files (the date they would be received), so those carry no real date.</summary>
    private static bool IsReceiveStamped(string? source) =>
        source is not null && (source.EndsWith(".wc6full", StringComparison.OrdinalIgnoreCase)
            || source.EndsWith(".wc7full", StringComparison.OrdinalIgnoreCase));

    /// <summary>The printed date, or the start of the known distribution window (Switch cards).</summary>
    private static DateOnly? CardDate(MysteryGift gift, string? source)
    {
        if (IsReceiveStamped(source)) return null;
        try
        {
            return gift switch
            {
                PGF pgf => pgf.Date,
                WC6 wc6 => wc6.Date,
                WC7 wc7 => wc7.Date,
                WB7 wb7 => wb7.Date ?? (wb7.GetDistributionWindow(out var w) ? w.Start : null),
                WC8 wc8 => wc8.GetDistributionWindow(out var w) ? w.Start : null,
                WB8 wb8 => wb8.GetDistributionWindow(out var w) ? w.Start : null,
                WA8 wa8 => wa8.GetDistributionWindow(out var w) ? w.Start : null,
                WC9 wc9 => wc9.GetDistributionWindow(out var w) ? w.Start : null,
                WA9 wa9 => wa9.GetDistributionWindow(out var w) ? w.Start : null,
                _ => null,
            };
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or ArgumentException)
        {
            return null; // an impossible printed date (0/0) is simply undated
        }
    }

    /// <summary>
    /// The card's Pokémon. PKHeX builds the HOME starters of Z-A unlike the gift it then checks for: the card
    /// promises three perfect IVs and leaves the others at 0, which it takes for the IVs themselves, where the
    /// gift has one same value; and what comes from HOME is in its receiver's hands, not in its trainer's.
    /// </summary>
    internal static PKM Create(MysteryGift gift, SaveFile save)
    {
        var made = gift.ConvertToPKM(save);
        // One in 4096 is rolled shiny on a card that never is: PKHeX turns it plain, then no longer knows it as this gift.
        for (var i = 0; i < 8 && gift is WA9 { IsHOMEGift: false, PIDType: ShinyType8.Never } plain && plain.TryGetSeed(made, out _) != SeedCorrelationResult.Success; i++)
            made = gift.ConvertToPKM(save);
        if (gift is not WA9 { IsHOMEGift: true } card || made is not PA9 pk) return made;
        if (card.FlawlessIVCount > 0)
        {
            Span<int> ivs = stackalloc int[6];
            ivs.Fill(card.HomeBaseIV);
            ivs[..card.FlawlessIVCount].Fill(31);
            Random.Shared.Shuffle(ivs);
            pk.SetIVs(ivs);
        }
        if (pk.CurrentHandler == 0)
        {
            (pk.CurrentHandler, pk.HandlingTrainerName, pk.HandlingTrainerGender, pk.HandlingTrainerLanguage) = (1, save.OT, save.Gender, (byte)save.Language);
            pk.CurrentFriendship = pk.PersonalInfo.BaseFriendship;
        }
        made.ResetPartyStats();
        made.RefreshChecksum();
        return made;
    }

    public GenerationOutcome Receive(ISaveEngineSession session, int giftId, int box, int slot)
    {
        if (GiftSave(session) is not { } save)
            return new GenerationOutcome(false, HackRefusal.Unsupported);

        var gifts = GetRawGifts(save);
        if (giftId < 0 || giftId >= gifts.Count)
            return new GenerationOutcome(false, "Unknown gift.");

        var gift = gifts[giftId];
        var created = Create(gift, save);
        if (created.Species == 0)
            return new GenerationOutcome(false, "This gift could not be converted for your save.");

        if (BattleRevolutionTrainers.FormRefusal(save, created.Species, created.Form) is { } lacks)
            return new GenerationOutcome(false, lacks);
        created = BattleRevolutionTrainers.Native(save, created);

        const string Welcome = "Here's your gift. Take good care of it!";
        if (session is BoundlessBlack2EngineSession boundless)
        {
            var notes = new List<string>();
            return boundless.Receive(box, slot, created, notes) is { } refusal
                ? new GenerationOutcome(false, refusal)
                : new GenerationOutcome(true, string.Join(" ", [Welcome, .. notes]));
        }
        var settings = NewcomerImport.For(save, created);
        if (box == -1)
        {
            if (SaveEngineSession.JoinParty(save, created, settings) is { } full) return new GenerationOutcome(false, full);
        }
        else if (save.GetBoxSlotAtIndex(box, slot).Species != 0) return new GenerationOutcome(false, "Someone is already in that space.");
        else save.SetBoxSlotAtIndex(created, box, slot, settings);
        return new GenerationOutcome(true, Welcome);
    }

    public GenerationOutcome ReceiveItems(ISaveEngineSession session, int giftId)
    {
        if (GiftSave(session) is not { } save)
            return new GenerationOutcome(false, HackRefusal.Unsupported);
        if (save is SAV4BR) return new GenerationOutcome(false, "Battle Revolution has no bag to put it in.");
        var gifts = GetRawGifts(save);
        if (giftId < 0 || giftId >= gifts.Count || gifts[giftId] is not { } gift || (LegendsZaMission.Of(gift) is var mission && mission is null && !gift.IsItem))
            return new GenerationOutcome(false, "Unknown item gift.");

        (EventWorkFlagStorage Table, int Index)? opening = null;
        if (mission is not null)
        {
            if (save is not SAV9ZA za) return new GenerationOutcome(false, "Only Legends: Z-A has this mission.");
            // The revision says the game was updated since, not that its player bought the DLC.
            if (mission.NeedsMegaDimension && za.SaveRevision == 0) return new GenerationOutcome(false, "This save is from before Mega Dimension.");
            opening = mission.Find(za);
            if (opening is not { } place) return new GenerationOutcome(false, "This save doesn't list this mission, so PKForge can't open it.");
            if (place.Table.GetValue(place.Index)) return new GenerationOutcome(false, $"{mission.Title} is already open in this save.");
            if (mission.Items.Count == 0) return Open();
        }

        // The switch goes on last: a mission is never open without the stones it is played for.
        GenerationOutcome Open()
        {
            opening!.Value.Table.SetValue(opening.Value.Index, true);
            return new GenerationOutcome(true, $"{mission!.Title} is open, {mission.Where}.");
        }

        var items = ItemsOf(gift, GameInfo.Strings);
        if (session is BoundlessBlack2EngineSession boundless)
        {
            var given = items.Where(item => boundless.GiveItem(item.ItemId, item.Quantity))
                .Select(item => item.Quantity > 1 ? $"{item.Name} ×{item.Quantity}" : item.Name).ToList();
            return given.Count == 0
                ? new GenerationOutcome(false, "This game's bag has no room for these items.")
                : new GenerationOutcome(true, $"Received {string.Join(", ", given)}. Check your bag!");
        }
        try
        {
            var bag = save.Inventory;
            var delivered = new List<string>();
            // Mega Stones come one of each: a player who already has a mission's can still open it.
            if (mission is not null) items = [.. items.Where(i => !bag.Pouches.Any(p => p.Items.Any(held => held.Index == i.ItemId && held.Count > 0)))];
            foreach (var item in items)
            {
                var pouch = bag.Pouches.FirstOrDefault(p => bag.Info.GetItems(p.Type).Contains((ushort)item.ItemId));
                if (pouch is null) continue;
                if (pouch.GiveItem(bag, (ushort)item.ItemId, item.Quantity) < 0) continue;
                delivered.Add(item.Quantity > 1 ? $"{item.Name} ×{item.Quantity}" : item.Name);
            }
            if (mission is null ? delivered.Count == 0 : delivered.Count < items.Count)
                return new GenerationOutcome(false, "This game's bag has no room for these items.");
            pouchCleanup(bag);
            bag.CopyTo(save);
            if (mission is not null)
                return delivered.Count == 0 ? Open() : Open() with { Message = $"Received {string.Join(", ", delivered)}. {mission.Title} is open, {mission.Where}." };
            return new GenerationOutcome(true, $"Received {string.Join(", ", delivered)}. Check your bag!");
        }
        catch (Exception e) when (e is NotSupportedException or NotImplementedException or InvalidOperationException)
        {
            return new GenerationOutcome(false, "This game's bag cannot take gift items.");
        }

        static void pouchCleanup(PlayerBag bag)
        {
            foreach (var pouch in bag.Pouches) pouch.ClearCount0();
        }
    }

    public SlotExport? ExportCard(ISaveEngineSession session, int giftId)
    {
        if (GiftSave(session) is not { } save) return null;
        var gifts = GetRawGifts(save);
        if (giftId < 0 || giftId >= gifts.Count || gifts[giftId] is not DataMysteryGift gift) return null;
        return new SlotExport(gift.Write().ToArray(), SafeName($"{gift.CardID:0000} {gift.CardTitle}") + "." + gift.Extension);
    }

    public SlotExport? ExportEntity(ISaveEngineSession session, int giftId)
    {
        if (GiftSave(session) is not { } save) return null;
        var gifts = GetRawGifts(save);
        if (giftId < 0 || giftId >= gifts.Count || !gifts[giftId].IsEntity) return null;
        var created = Create(gifts[giftId], save);
        if (created.Species == 0) return null;
        var data = new byte[created.SIZE_PARTY];
        created.WriteDecryptedDataParty(data);
        return new SlotExport(data, SafeName(created.FileName), EntityBytes.FormatOf(created));
    }

    private static string SafeName(string name) =>
        string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ' ' ? c : '_')).Trim();

    /// <summary>The context-correct gift table, in a stable order (indices are gift ids).</summary>
    private static IReadOnlyList<MysteryGift> GetRawGifts(SaveFile save) => save.Context switch
    {
        // MGDB is PKHeX's embedded database; EGDB holds the EventsGallery folders loaded
        // at runtime (EventArchive), which carry every language and later additions.
        EntityContext.Gen4 => [.. EncounterEvent.MGDB_G4, .. EncounterEvent.EGDB_G4],
        EntityContext.Gen5 => [.. EncounterEvent.MGDB_G5, .. EncounterEvent.EGDB_G5],
        EntityContext.Gen6 => [.. EncounterEvent.MGDB_G6, .. EncounterEvent.EGDB_G6],
        EntityContext.Gen7 => [.. EncounterEvent.MGDB_G7, .. EncounterEvent.EGDB_G7],
        EntityContext.Gen7b => [.. EncounterEvent.MGDB_G7GG, .. EncounterEvent.EGDB_G7GG],
        EntityContext.Gen8 => [.. EncounterEvent.MGDB_G8, .. EncounterEvent.EGDB_G8],
        EntityContext.Gen8a => [.. EncounterEvent.MGDB_G8A, .. EncounterEvent.EGDB_G8A],
        EntityContext.Gen8b => [.. EncounterEvent.MGDB_G8B, .. EncounterEvent.EGDB_G8B],
        EntityContext.Gen9 => [.. EncounterEvent.MGDB_G9, .. EncounterEvent.EGDB_G9],
        EntityContext.Gen9a => [.. EncounterEvent.MGDB_G9A, .. EncounterEvent.EGDB_G9A],
        _ => [],
    };
}
