using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

public sealed partial class BoxBrowserPage
{
    /// <summary>
    /// The bag: its pouches on the disc, the open one's items beside it. A on an item turns how many
    /// there are, Y adds one, and an item can go to the Item Bank or come from it.
    /// </summary>
    private sealed partial class BagWindow : DialWindow
    {
        private readonly BoxBrowserPage _pageHost;
        private readonly BoxBrowserViewModel _viewModel;
        private readonly PKForge.Infrastructure.ItemBankStore? _bankStore;
        private readonly bool _bankSupported;
        // The OPEN GAME's item table: Gen 1 Rare Candy lives at a different index than in the modern list.
        private readonly IReadOnlyList<string> _itemNames;
        private readonly int _slotSeed;
        private readonly Dictionary<(string Pouch, int Item), int> _pendingCounts = [];
        private readonly SemaphoreSlim _pendingWriteGate = new(1, 1);
        private readonly Dictionary<string, ItemLore?> _lore = new(StringComparer.Ordinal);
        private int _pendingRevision;
        private IReadOnlyList<BagPouch> _bag = [];
        private string _status = "", _query = "", _sought = "";
        private bool _adding, _fromBank;
        private int _heldRow;
        private string _heldCursor = "";
        private List<int> _catalog = [];
        private IReadOnlyList<ItemBankOffer> _offers = [];

        public static async Task ShowAsync(BoxBrowserPage page)
        {
            if (page._sessionsFor()?.GetBag().Count is null or 0)
            {
                page._viewModel.Status = "This game's bag can't be edited here.";
                return;
            }
            await new BagWindow(page).Completion;
        }

        private BagWindow(BoxBrowserPage page) : base(page._hostGrid, page._sprites)
        {
            (_pageHost, _viewModel) = (page, page._viewModel);
            _slotSeed = Math.Max(0, _viewModel.SelectedSlot);
            _itemNames = Session.GetItemNames();
            _bankStore = IPlatformApplication.Current?.Services.GetService<PKForge.Infrastructure.ItemBankStore>();
            _bankSupported = _bankStore is not null && Engine.ItemBankService.IsSupported(Session);
            Read();
            _cursor = "i0";
            if (!Guard.CanEditInventory) _status = HardcoreMode.StatusLine;
            Open();
            Study();
        }

        private ISaveEngineSession Session => _pageHost._sessionsFor() ?? throw new InvalidOperationException("The save is closed.");

        private BagPouch Pouch => _bag[_page];

        /// <summary>What the pouch shows: all of it, or what was searched for.</summary>
        private IReadOnlyList<BagItem> Items => _sought.Length == 0 ? Pouch.Items : [.. Pouch.Items.Where(x => SpritePack.Letters(ItemName(x.Id)).Contains(SpritePack.Letters(_sought), StringComparison.Ordinal))];

        private string ItemName(int id) => id >= 0 && id < _itemNames.Count && _itemNames[id].Length > 0 ? _itemNames[id] : $"#{id}";

        private string OfferName(ItemBankOffer offer) => offer.Place is { } place ? ItemName(place.ItemId) : offer.Entry.Name;

        private int Owned(int id) => Pouch.Items.FirstOrDefault(item => item.Id == id)?.Count ?? 0;

        private int Count(BagItem item) => _pendingCounts.GetValueOrDefault((Pouch.Name, item.Id), item.Count);

        private void Read()
        {
            _bag = Session.GetBag();
            _pages = [.. _bag.Select(p => BagPouchLooks.Of(p.Name)).Select(look => (Short(look.Title), Path.GetFileNameWithoutExtension(PKForge.Chrome.PksmIconCatalog.Asset(look.Icon))))];
            if (_page >= _bag.Count) _page = 0;
        }

        // The disc's own word, when the pouch's is too long for its place.
        private static string Short(string title) => title switch
        {
            "TMs & HMs" => "TMs", "Poké Balls" => "Balls", "Battle Items" => "Battle", "PC Storage" => "PC", "Mega Stones" => "Mega", "Free Space" => "Free",
            "Ingredients" => "Food", _ => title,
        };

        private IReadOnlyList<(string Name, string Icon)> _pages = [];
        protected override IReadOnlyList<(string Name, string Icon)> Pages => _pages;

        /// <summary>The Hardcore refusal inside the bag: the reason shows in the bag itself, never swallowed.</summary>
        private bool Refuse()
        {
            if (!HardcoreMode.Blocks(SaveAction.EditInventory, out var status)) return false;
            Report(status);
            return true;
        }

        private void Report(string message) => _status = message;

        // ── The pages ─────────────────────────────────────────────────────

        protected override void Lay()
        {
            if (_adding) { LayAdding(); return; }
            var items = Items;
            var can = Guard.CanEditInventory;
            Many("i", items.Count, ByTouch ? 1 : 2, 44, Foot, ByTouch ? 42 : 37, i =>
            {
                var item = items[i];
                var (name, count) = (ItemName(item.Id), Count(item));
                return (Cell("", EditKind.Line) with { Value = name, Note = ByTouch ? "" : $"×{count}", End = ByTouch ? $"×{count}" : "", Item = name, Numbers = [count] },
                    new Stop(null, name, "", Turn: can ? new Turn(by => Turned(item, by), () => Nudge(item, item.Count), "Most, one") { Now = () => Count(item), Set = to => Nudge(item, to), Least = 1, Quick = [99] } : null, Verb: "How many"));
            });
            if (items.Count == 0) _empty = _sought.Length > 0 ? $"Nothing named \"{_sought}\" in this pouch." : "Nothing in this pouch yet.";
            if (!ByTouch) Do("Add an item", "px_create", AddAsync, "+", "Add", off: !can);
            if (Chosen is { } on)
            {
                var name = ItemName(on.Id);
                // For the fingers, a touch on the number that turns types it.
                if (!ByTouch) Do("Type how many", "px_rename", () => TypeCountAsync(on), off: !can);
                if (_bankSupported && Engine.ItemBankService.WhyKept(Session, Pouch.Name, on.Id) is null)
                    Do("To the Item Bank", "art_bank", async () =>
                    {
                        if (Refuse()) return;
                        await FlushPendingAsync();
                        var held = Owned(on.Id);
                        if (held > 0 && await AskAsync(name, held, held, "How many go to the Item Bank") is > 0 and var n) await DepositAsync(on, n);
                    }, "X", "Bank", off: !can);
                Do("Throw away", "px_clear", async () =>
                {
                    // The count that was still turning is written, whatever the answer.
                    if (ByTouch) await FlushPendingAsync();
                    if (Refuse() || !await PadMenu.ConfirmAsync(_host, $"Throw away {name}?", "Restore points can undo it.", "Throw away")) return;
                    await WriteAsync(on.Id, 0);
                }, off: !can);
            }
            // What is for the whole pouch comes after: it stands over the list.
            if (ByTouch) Do("Add an item", "px_create", AddAsync, "+", "Add", off: !can);
            Do("Presets", "art_preset", async () => { if (!Refuse()) await ShowPresetsAsync(); }, "Y", "Presets", off: !can);
        }

        private void LayAdding()
        {
            Add(Cell("search", EditKind.Line) with { Icon = "art_search", Value = _query.Length == 0 ? "Search" : _query, Left = Left, Right = Right, Top = 44, Bottom = 68, Dark = _query.Length == 0 },
                new(SearchAsync, "Search", "part of the item's name.", Verb: "Type"));
            if (_fromBank)
            {
                Many("a", _offers.Count, 1, 72, Foot, 36, i =>
                {
                    var offer = _offers[i];
                    var name = OfferName(offer);
                    var from = offer.Entry.Origins.Count > 0 ? $"from {offer.Entry.Origins[^1].Game}" : "in the Item Bank";
                    return (Cell("", EditKind.Line) with { Value = name, Item = name, Note = offer.Reason ?? from, End = $"×{offer.Entry.Count}", Dark = !offer.CanWithdraw },
                        new Stop(() => TakeOutAsync(offer), name, offer.CanWithdraw ? "" : offer.Reason ?? "", Verb: "Take out"));
                });
                if (_offers.Count == 0) _empty = _query.Length > 0 ? $"Nothing named \"{_query}\" in the Item Bank." : "The Item Bank has nothing for this pouch.";
            }
            else
            {
                Many("a", _catalog.Count, 3, 72, Foot, 61, i =>
                {
                    var (id, name) = (_catalog[i], ItemName(_catalog[i]));
                    var owned = Owned(id);
                    return (Cell("", EditKind.Tile) with { Value = name, Item = name, End = owned > 0 ? $"×{owned}" : "" },
                        new Stop(() => PutAsync(id, null), name, owned > 0 ? $"you have {owned}." : "", Verb: "Add"));
                });
                if (_catalog.Count == 0) _empty = _query.Length > 0 ? $"Nothing named \"{_query}\" in this pouch." : "This pouch takes nothing more.";
                if (At("a") is { } at && at < _catalog.Count)
                {
                    var id = _catalog[at];
                    Do("Add some", "px_create", () => PutAsync(id, null));
                    Do("Add 99", "px_fill", () => PutAsync(id, 99), "X", "Add 99");
                }
            }
            Do("Search", "art_search", SearchAsync, "-");
            if (_bankSupported) Do(_fromBank ? "Every item" : "Item Bank", _fromBank ? "art_bag" : "art_bank", () =>
            {
                _fromBank = !_fromBank;
                Find();
            }, "Y");
        }

        protected override EditScene Dress(EditScene scene)
        {
            var name = OnName();
            var looked = name is null ? null : _lore.GetValueOrDefault(name);
            var title = BagPouchLooks.Of(Pouch.Name).Title;
            var total = Pouch.Items.Sum(Count);
            var facts = new List<(string, string)>();
            if (_adding && name is not null && !_fromBank && At("a") is { } at && at < _catalog.Count) facts.Add(("In the bag", $"×{Owned(_catalog[at])}"));
            if (_adding && _fromBank && At("a") is { } from && from < _offers.Count && _offers[from].Place is { } place) facts.Add(("In the bag", $"×{Owned(place.ItemId)}"));
            return scene with
            {
                Title = _adding ? _fromBank ? "Item Bank" : "Add an item" : title,
                Aside = _adding ? _fromBank ? title : $"{title}, {_catalog.Count} kinds" : Pouch.Items.Count == 0 ? "" : $"{Pouch.Items.Count} {(Pouch.Items.Count == 1 ? "kind" : "kinds")}, {total:N0} in all",
                Item = name, Emblem = name is null ? _pages[_page].Icon : null, Name = name ?? title,
                Note = NoteOf(looked), Facts = facts,
                Told = _status.Length > 0 ? _status : scene.Told, More = _status.Length > 0 ? "" : scene.More.Length == 0 && looked?.FirstSeen is { } first ? $"first seen in {first}." : scene.More,
            };
        }

        /// <summary>What it does, and who may carry one. Where it began is here too by touch, which has no key bar.</summary>
        private string NoteOf(ItemLore? lore)
        {
            if (lore is null) return "";
            var held = lore.HeldBy is { } wild ? $"Wild {wild} may hold one." : "";
            var first = ByTouch && lore.FirstSeen is { } game ? $"First seen in {game}." : "";
            // Six lines in all: what it does is what gives way.
            var about = Cut(lore.About ?? "", ByTouch ? 150 - held.Length - first.Length : held.Length > 0 ? 100 : 144);
            return string.Join(ByTouch ? ' ' : '\n', new[] { about, held, first }.Where(line => line.Length > 0));
        }

        private static string Cut(string words, int most)
        {
            words = words.ReplaceLineEndings(" ");
            if (words.Length <= most) return words;
            var end = words.LastIndexOf(' ', most);
            return words[..(end > 0 ? end : most)].TrimEnd(',', '.', ' ') + "...";
        }

        private BagItem? Chosen => At("i") is { } i && Items is var items && i < items.Count ? items[i] : null;

        private string? OnName() => !_adding ? Chosen is { } item ? ItemName(item.Id) : null
            : At("a") is not { } i ? null
            : _fromBank ? i < _offers.Count ? OfferName(_offers[i]) : null
            : i < _catalog.Count ? ItemName(_catalog[i]) : null;

        protected override (string Told, string More) Resting => (OnName() ?? "", "");

        protected override IEnumerable<(string, string)> LastKeys => [("LR", "Pouch"), ("B", _adding ? "Bag" : "Close")];

        protected override void Aimed()
        {
            _status = "";
            // What can be done is about the item under the cursor.
            if (ActOf(_cursor) is null) Build();
            Study();
        }

        /// <summary>What the item is for, asked once.</summary>
        private async void Study()
        {
            if (OnName() is not { } name || !_lore.TryAdd(name, null)) return;
            try { _lore[name] = await ItemLoreSource.GetAsync(name); }
            catch (Exception error)
            {
                // async void, and only a few words less on the page.
                AppLog.Warn("bag", $"No words for an item: {error.Message}");
                return;
            }
            if (!_closed && OnName() == name) MainThread.BeginInvokeOnMainThread(() => { if (!_closed) Show(); });
        }

        protected override void TurnPage(int page)
        {
            Run(async () =>
            {
                await FlushPendingAsync();
                (_status, _query, _sought) = ("", "", "");
                base.TurnPage(page);
                if (_adding) Find();
                _cursor = _adding ? "a0" : "i0";
            });
            Study();
        }

        // ── How many ──────────────────────────────────────────────────────

        private void Turned(BagItem item, int by)
        {
            var now = Count(item);
            Nudge(item, by switch { 2 => 999, -2 => 1, _ => Math.Clamp(now + by, 1, 999) });
        }

        /// <summary>Quantity changes feel immediate, but a quick run of presses becomes one restore point and one write after a pause.</summary>
        private void Nudge(BagItem item, int count)
        {
            if (Refuse() || count == Count(item)) return;
            if (ByTouch)
            {
                // Written once, by Done or by leaving: until then Undo has nothing to take back.
                if (count == Owned(item.Id)) _pendingCounts.Remove((Pouch.Name, item.Id));
                else _pendingCounts[(Pouch.Name, item.Id)] = count;
                return;
            }
            _pendingCounts[(Pouch.Name, item.Id)] = count;
            SaveAfterPauseAsync(++_pendingRevision).Observe("bag", error => FailedAsync(error).Observe("bag"));
        }

        protected override void Turned()
        {
            if (!ByTouch) { Run(async () => await FlushPendingAsync()); return; }
            // What was touched to end it comes first: a write under way would refuse it.
            MainThread.BeginInvokeOnMainThread(() => { if (!_closed) Run(async () => await FlushPendingAsync()); });
        }

        private async Task TypeCountAsync(BagItem item)
        {
            if (Refuse()) return;
            await FlushPendingAsync();
            if (await AskAsync(ItemName(item.Id), Owned(item.Id), 999, "0 removes it", 0) is { } count) await WriteAsync(item.Id, count);
        }

        private Task<int?> AskAsync(string name, int now, int most, string hint, int least = 1) =>
            StatsPopup.ShowSingleAsync(_host, name, now, most, hint, ChipItems.Of(name, () => { })?.Image, "×", least);

        // ── Adding ────────────────────────────────────────────────────────

        private async Task AddAsync()
        {
            if (Refuse()) return;
            await FlushPendingAsync();
            (_heldRow, _heldCursor) = (_row, _spot);
            (_adding, _fromBank, _query, _status, _sought) = (true, false, "", "", "");
            Find();
        }

        private void Back(int? onItem = null)
        {
            _adding = false;
            (_row, _cursor) = (_heldRow, _heldCursor);
            if (onItem is { } id && Pouch.Items.Select(x => x.Id).ToList().IndexOf(id) is >= 0 and var i) _cursor = $"i{i}";
            _spot = _cursor;
        }

        public override async Task<bool> LeaveAsync()
        {
            if (_adding)
            {
                _status = "";
                Back();
                Build();
                return false;
            }
            await FlushPendingAsync();
            Close(true);
            return true;
        }

        /// <summary>What can be added, narrowed by the search: accents and spaces don't matter, "poke ba" finds Poké Ball.</summary>
        private void Find()
        {
            var needle = SpritePack.Letters(_query);
            bool Fits(string name) => needle.Length == 0 || SpritePack.Letters(name).Contains(needle, StringComparison.Ordinal);
            (_catalog, _offers) = ([], []);
            if (!_fromBank)
                _catalog = [.. Session.GetPouchLegalItems(Pouch.Name).Where(id => id < _itemNames.Count && _itemNames[id].Length > 0 && Fits(_itemNames[id]))
                    .OrderBy(id => _itemNames[id], StringComparer.CurrentCultureIgnoreCase)];
            else if (_bankStore is not null)
            {
                try
                {
                    var places = Engine.ItemBankService.Places(Session);
                    _offers = [.. ItemBankOffers.ForPouch(_bankStore.Read(), Pouch.Name, Engine.ItemBankService.Family(Session), key => places.GetValueOrDefault(key))
                        .Where(offer => Fits(OfferName(offer)))];
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                {
                    Report(Domain.ErrorText.After("The Item Bank couldn't be read.", error));
                }
            }
            (_row, _cursor, _spot) = (0, "a0", "a0");
        }

        private async Task SearchAsync()
        {
            if (await TextPopup.ShowLineAsync(_host, "Search", "Part of the item's name", _query, confirm: "Search") is not { } typed) return;
            _query = typed;
            Find();
        }

        /// <summary>Puts an amount on top of what the bag holds, then shows it in the bag.</summary>
        private async Task PutAsync(int id, int? amount)
        {
            if (Refuse()) return;
            amount ??= await AskAsync(ItemName(id), 1, 999, "How many to add");
            if (amount is not { } n) return;
            await WriteAsync(id, Math.Min(999, Owned(id) + n));
            Back(id);
        }

        private async Task TakeOutAsync(ItemBankOffer offer)
        {
            if (!offer.CanWithdraw) { Report(offer.Reason ?? "This game can't hold it."); return; }
            if (await AskAsync(OfferName(offer), offer.Entry.Count, offer.Entry.Count, "How many to take out") is > 0 and var n) await WithdrawAsync(offer, n);
        }

        /// <summary>Takes the chosen amount out of the Item Bank into this pouch. The bag edit and the
        /// bank write happen together: the bank takes the change inside the save's mutation, and gives
        /// it back only if the save write itself fails, so an item is never lost nor doubled.</summary>
        private async Task WithdrawAsync(ItemBankOffer offer, int amount)
        {
            if (Refuse() || _bankStore is not { } store) return;
            if (!offer.CanWithdraw) { Report(offer.Reason ?? "This game can't hold it."); return; }
            var name = OfferName(offer);
            if (!await _viewModel.SettleHackRiskAsync()) { Report(_viewModel.Status); return; }
            ItemBank before;
            try { before = store.Read(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                Report(Domain.ErrorText.After("The Item Bank couldn't be read.", error));
                return;
            }
            var moved = 0;
            ItemBank? after = null;
            var outcome = await _viewModel.RunMutationAsync(s =>
            {
                var taken = PKForge.Engine.ItemBankService.Withdraw(s, before, offer.Entry.Key, amount, out moved);
                if (moved <= 0) return new GenerationOutcome(false, $"No room for {name}: the pouch is full or at this game's cap.");
                store.Apply(before, taken);
                after = taken;
                return new GenerationOutcome(true, $"{name} ×{moved} from the Item Bank.");
            }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
            var bankWritten = after is not null;
            if (!outcome && bankWritten) RestoreBank(store, after!, before);
            Read(); // what came in, or the save as the game left it
            if (!outcome) { Report(_viewModel.Status); return; }
            Report(moved < Math.Min(amount, offer.Entry.Count)
                ? $"{name} ×{moved} came out: this game stops there. The rest stays banked."
                : $"Saved: {name} ×{moved} from the Item Bank.");
            Back(offer.Place!.ItemId);
        }

        /// <summary>Sends the chosen amount of the item under the cursor to the Item Bank. The bank is
        /// written first; the bag gives the items up only once that write has landed, and if the save
        /// write then fails the bank goes back to what it held.</summary>
        private async Task DepositAsync(BagItem item, int amount)
        {
            if (Refuse() || _bankStore is not { } store) return;
            await FlushPendingAsync();
            var pouchName = Pouch.Name;
            if (PKForge.Engine.ItemBankService.WhyKept(Session, pouchName, item.Id) is { } kept) { Report(kept); return; }
            var name = ItemName(item.Id);
            if (!await _viewModel.SettleHackRiskAsync()) { Report(_viewModel.Status); return; }
            ItemBank before;
            try { before = store.Read(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                Report(Domain.ErrorText.After("The Item Bank couldn't be read.", error));
                return;
            }
            var moved = 0;
            ItemBank? after = null;
            var outcome = await _viewModel.RunMutationAsync(s =>
            {
                var plan = PKForge.Engine.ItemBankService.PlanDeposit(s, pouchName, item.Id, amount);
                var banked = before.Deposit(plan.Key, plan.Name, plan.Moved, string.Join("/", s.GameNames), s.Generation);
                store.Apply(before, banked);
                after = banked;
                s.SetItemCount(pouchName, item.Id, plan.Remaining);
                moved = plan.Moved;
                return new GenerationOutcome(true, $"{name} ×{moved} sent to the Item Bank.");
            }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
            var bankWritten = after is not null;
            if (!outcome && bankWritten) RestoreBank(store, after!, before);
            Report(outcome ? $"Saved: {name} ×{moved} is in the Item Bank." : _viewModel.Status);
            Read();
        }

        /// <summary>Undoes one move on the bank as it is now (anything else it took meanwhile stays).</summary>
        private static void RestoreBank(PKForge.Infrastructure.ItemBankStore store, ItemBank after, ItemBank before)
        {
            try { store.Apply(after, before); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                AppLog.Error("item-bank", "The Item Bank could not be put back after a failed save write", error);
            }
        }

        private async Task SaveAfterPauseAsync(int revision)
        {
            await Task.Delay(550);
            if (revision != _pendingRevision || _closed) return;
            await FlushPendingAsync();
            if (!_closed) Build();
        }

        private async Task<bool> FlushPendingAsync()
        {
            await _pendingWriteGate.WaitAsync();
            try
            {
                if (_pendingCounts.Count == 0) return true;
                var changes = _pendingCounts.Select(x => (x.Key.Pouch, x.Key.Item, Count: x.Value)).ToArray();
                _pendingCounts.Clear();
                var outcome = await _viewModel.RunMutationAsync(s =>
                {
                    foreach (var change in changes)
                        s.SetItemCount(change.Pouch, change.Item, change.Count);
                    return new GenerationOutcome(true, $"Updated {changes.Length} item{(changes.Length == 1 ? "" : "s")}.");
                }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
                Read();
                // The game has its own ceiling (99 in most bags): say so instead of staying silent.
                var capped = outcome ? changes.FirstOrDefault(change =>
                    _bag.FirstOrDefault(p => p.Name == change.Pouch)?.Items.FirstOrDefault(i => i.Id == change.Item) is { } held
                    && held.Count < change.Count) : default;
                var cap = capped.Pouch is null ? 0 : _bag.First(p => p.Name == capped.Pouch).Items.First(i => i.Id == capped.Item).Count;
                Report(!outcome ? "Not saved."
                    : capped.Pouch is not null ? $"{ItemName(capped.Item)} stops at ×{cap} in this game."
                    : "Saved. Restart the game to see it.");
                return outcome;
            }
            finally
            {
                _pendingWriteGate.Release();
            }
        }

        /// <summary>One safe write (backup + atomic), then a fresh read of the whole bag.</summary>
        private async Task WriteAsync(int itemId, int count)
        {
            await FlushPendingAsync();
            var pouchName = Pouch.Name;
            var name = ItemName(itemId);
            var stored = count;
            var outcome = await _viewModel.RunMutationAsync(s =>
            {
                stored = s.SetItemCount(pouchName, itemId, count);
                return new GenerationOutcome(true, stored == 0 ? $"{name} removed." : $"{name} ×{stored}");
            }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
            Report(outcome ? $"Saved: {(stored == 0 ? $"{name} removed" : $"{name} ×{stored}")}. Restart the game to see it." : "Not saved.");
            Read();
        }

        private static readonly HashSet<string> BallNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Poké Ball", "Great Ball", "Ultra Ball", "Master Ball", "Safari Ball", "Sport Ball",
            "Fast Ball", "Level Ball", "Lure Ball", "Heavy Ball", "Love Ball", "Friend Ball", "Moon Ball",
            "Net Ball", "Dive Ball", "Nest Ball", "Repeat Ball", "Timer Ball", "Luxury Ball", "Premier Ball",
            "Dusk Ball", "Heal Ball", "Quick Ball", "Cherish Ball", "Park Ball", "Dream Ball", "Beast Ball",
            "Strange Ball",
        };

        private static readonly HashSet<string> HealingNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "Potion", "Super Potion", "Hyper Potion", "Max Potion", "Full Restore", "Fresh Water",
            "Soda Pop", "Lemonade", "Moomoo Milk", "Energy Powder", "Energy Root", "Revive", "Max Revive",
            "Antidote", "Burn Heal", "Ice Heal", "Awakening", "Paralyze Heal", "Full Heal",
        };

        private async Task ShowPresetsAsync()
        {
            if (!await FlushPendingAsync()) return;
            var choice = await PadMenu.ShowAsync(_host, "Item presets", null,
                new PadOption("Save current bag as preset", IconPath: "preset"),
                new PadOption("My item presets", IconPath: "preset"),
                new PadOption("Refill this pouch to 99", IconPath: "fill"),
                new PadOption("Give every Poké Ball x50", IconPath: "ball"),
                new PadOption("Healing supplies x20", IconPath: "heal", Detail: "Potions, drinks, revives, status heals."),
                new PadOption("Nuzlocke starter supplies", IconPath: "skull", Detail: "10 Poké Balls, 10 Potions, 3 Antidotes, 3 Paralyze Heals, 2 Escape Ropes."),
                new PadOption("Remove every item in this pouch", IconPath: "clear"));
            if (choice is null) return;

            if (choice is "Save current bag as preset" or "My item presets")
            {
                try
                {
                    var store = new PKForge.Infrastructure.ItemPresetStore(Path.Combine(FileSystem.AppDataDirectory, "item-presets.json"));
                    if (choice == "Save current bag as preset") await SavePersonalPresetAsync(store);
                    else await ShowPersonalPresetsAsync(store);
                }
                catch (Exception ex)
                {
                    Report(Domain.ErrorText.After("The preset couldn't be applied.", ex));
                    await PadMenu.ShowAsync(_host, "Item preset error", ex.Message, "OK");
                }
                return;
            }

            if (choice == "Remove every item in this pouch")
            {
                var confirmed = await PadMenu.ConfirmAsync(_host, "Empty this pouch?",
                    $"{BagPouchLooks.Of(Pouch.Name).Title}. Restore points can undo it.", "Empty");
                if (!confirmed) return;
            }

            var changes = BuildPreset(choice);
            if (changes.Count == 0)
            {
                Report("Nothing in this preset fits this game.");
                return;
            }

            var ok = await _viewModel.RunMutationAsync(s =>
            {
                foreach (var change in changes)
                    s.SetItemCount(change.Pouch, change.Item, change.Count);
                return new GenerationOutcome(true, $"Preset changed {Words.Count(changes.Count, "item")}.");
            }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
            Report(ok ? $"Preset applied: {Words.Count(changes.Count, "item")}." : _viewModel.Status);
            Read();
        }

        private async Task SavePersonalPresetAsync(PKForge.Infrastructure.ItemPresetStore store, ItemPreset? existing = null)
        {
            var names = Session.GetItemNames();
            var entries = Session.GetBag().SelectMany(pouch => pouch.Items
                .Where(item => item.Count > 0 && item.Id > 0 && item.Id < names.Count
                    && !string.IsNullOrWhiteSpace(names[item.Id])
                    && Session.GetPouchLegalItems(pouch.Name).Contains(item.Id))
                .Select(item => new ItemPresetEntry(pouch.Name, item.Id, names[item.Id], item.Count))).ToArray();
            if (entries.Length == 0)
            {
                Report("Nothing in this bag can go in a preset.");
                return;
            }
            var name = existing?.Name ?? await TextPopup.ShowLineAsync(_host, "Preset name", "Name your bag preset (60 characters max)");
            if (string.IsNullOrWhiteSpace(name)) return;
            store.Save(new ItemPreset(existing?.Id ?? Guid.NewGuid().ToString("N"), name, Session.Generation, entries));
            Report($"Preset saved: {Words.Count(entries.Length, "item")}.");
        }

        private async Task ShowPersonalPresetsAsync(PKForge.Infrastructure.ItemPresetStore store)
        {
            while (true)
            {
                var presets = store.Read();
                if (presets.Count == 0)
                {
                    await PadMenu.ShowAsync(_host, "My item presets", "No preset yet. Use Save current bag as preset.", "OK");
                    return;
                }
                var labels = presets.Select(p => $"{p.Name} (Gen {p.Generation})").ToArray();
                var selected = await PadMenu.ShowAsync(_host, "My item presets", "Other items stay in your bag.", labels);
                var index = Array.IndexOf(labels, selected);
                if (index < 0) return;
                var preset = presets[index];
                var action = await PadMenu.ShowAsync(_host, preset.Name,
                    $"{Words.Count(preset.Items.Count, "item")}, Gen {preset.Generation}",
                    new PadOption("Apply preset", IconPath: "confirm"),
                    new PadOption("Update from current bag", IconPath: "refresh"),
                    new PadOption("Rename", IconPath: "rename"),
                    new PadOption("Delete", IconPath: "delete"));
                if (action == "Rename")
                {
                    var name = await TextPopup.ShowLineAsync(_host, "Rename preset", "Preset name", preset.Name);
                    if (!string.IsNullOrWhiteSpace(name)) store.Save(preset with { Name = name });
                }
                else if (action == "Delete")
                {
                    if (await PadMenu.ConfirmAsync(_host, "Delete preset?", preset.Name, "Delete")) store.Delete(preset.Id);
                }
                else if (action == "Update from current bag")
                {
                    if (await PadMenu.ConfirmAsync(_host, "Update preset?", preset.Name, "Update"))
                        await SavePersonalPresetAsync(store, preset);
                }
                else if (action == "Apply preset")
                {
                    var pouches = Session.GetBag().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
                    var changes = preset.CompatibleItems(Session.Generation, Session.GetItemNames(),
                        pouch => pouches.Contains(pouch) ? Session.GetPouchLegalItems(pouch) : []);
                    if (changes.Count == 0)
                    {
                        await PadMenu.ShowAsync(_host, "No compatible items", $"This preset was made for Gen {preset.Generation}.", "OK");
                        continue;
                    }
                    if (!await PadMenu.ConfirmAsync(_host, "Apply item preset?",
                        $"{Words.Count(changes.Count, "item")} set, {preset.Items.Count - changes.Count} not in this game.", "Apply")) continue;
                    var ok = await _viewModel.RunMutationAsync(s =>
                    {
                        var original = s.GetBag().SelectMany(pouch => pouch.Items.Select(item =>
                            (Key: (pouch.Name, item.Id), item.Count)))
                            .ToDictionary(item => item.Key, item => item.Count);
                        var applied = new List<ItemPresetEntry>();
                        try
                        {
                            foreach (var item in changes)
                            {
                                s.SetItemCount(item.Pouch, item.ItemId, item.Count);
                                applied.Add(item);
                            }
                        }
                        catch
                        {
                            // A full pouch must not leave half of a preset in the live session.
                            foreach (var item in applied.AsEnumerable().Reverse())
                                s.SetItemCount(item.Pouch, item.ItemId, original.GetValueOrDefault((item.Pouch, item.ItemId)));
                            throw;
                        }
                        return new GenerationOutcome(true, $"Preset changed {Words.Count(changes.Count, "item")}.");
                    }, _slotSeed, refreshSlot: false, action: SaveAction.EditInventory);
                    Report(ok ? $"Preset applied: {Words.Count(changes.Count, "item")}." : _viewModel.Status);
                    Read();
                    return;
                }
            }
        }

        private List<(string Pouch, int Item, int Count)> BuildPreset(string choice)
        {
            if (choice == "Refill this pouch to 99")
                return Pouch.Items.Select(i => (Pouch.Name, i.Id, 99)).ToList();
            if (choice == "Remove every item in this pouch")
                return Pouch.Items.Select(i => (Pouch.Name, i.Id, 0)).ToList();

            var desired = choice switch
            {
                "Give every Poké Ball x50" => BallNames.ToDictionary(name => name, _ => 50, StringComparer.OrdinalIgnoreCase),
                "Healing supplies x20" => HealingNames.ToDictionary(name => name, _ => 20, StringComparer.OrdinalIgnoreCase),
                "Nuzlocke starter supplies" => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Poké Ball"] = 10,
                    ["Potion"] = 10,
                    ["Antidote"] = 3,
                    ["Paralyze Heal"] = 3,
                    ["Escape Rope"] = 2,
                },
                _ => [],
            };

            var result = new List<(string Pouch, int Item, int Count)>();
            foreach (var pouch in _bag)
            {
                foreach (var id in Session.GetPouchLegalItems(pouch.Name))
                {
                    var name = ItemName(id);
                    if (desired.TryGetValue(name, out var count))
                        result.Add((pouch.Name, id, count));
                }
            }
            return result;
        }
    }
}
