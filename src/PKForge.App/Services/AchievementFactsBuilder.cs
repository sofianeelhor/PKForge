using PKForge.Domain;
using PKForge.Domain.Achievements;
using PKForge.Engine;
using PKForge.Infrastructure;

namespace PKForge.App.Services;

/// <summary>
/// Builds the achievements' facts (<see cref="AchievementFacts"/>) from what PKForge already keeps:
/// the National Pokédex, the Bank (its index and the byte facts cached by <see cref="BankAchievementCache"/>),
/// the shelf as the last scan saw it, the Item Bank, the park's stores and the ledger. Each source
/// is read again only after it changed (its store says so), so a warm build reads two small
/// preferences and the ledger. Called on the achievements' queue, never on the UI thread.
/// </summary>
public sealed class AchievementFactsBuilder
{
    private readonly NationalDexStore _dex;
    private readonly IBankService _bank;
    private readonly ItemBankStore _items;
    private readonly PokeparkTreasureStore _treasures;
    private readonly PokeparkWildsStore _wilds;
    private readonly BankAchievementCache _bankCache = new(FileSystem.CacheDirectory);

    private readonly Lock _gate = new();
    private AchievementFacts _base = AchievementFacts.Empty;
    private bool _dexDirty = true, _bankDirty = true, _itemsDirty = true;
    private IReadOnlyList<DetectedSave>? _shelf;

    public AchievementFactsBuilder(NationalDexStore dex, IBankService bank, ItemBankStore items, PokeparkTreasureStore treasures, PokeparkWildsStore wilds)
    {
        _dex = dex; _bank = bank; _items = items; _treasures = treasures; _wilds = wilds;
        dex.Changed += () => { lock (_gate) _dexDirty = true; };
        bank.Changed += () => { lock (_gate) _bankDirty = true; };
        items.Changed += () => { lock (_gate) _itemsDirty = true; };
    }

    /// <summary>The saves on the shelf, as the scan just found them.</summary>
    public void ObserveShelf(IReadOnlyList<DetectedSave> saves)
    {
        lock (_gate) _shelf = saves;
    }

    /// <summary>The facts now, with <paramref name="ledger"/>'s activity.</summary>
    public AchievementFacts Build(ActivityLedger ledger)
    {
        bool dex, bank, items;
        IReadOnlyList<DetectedSave>? shelf;
        lock (_gate)
        {
            (dex, bank, items, shelf) = (_dexDirty, _bankDirty, _itemsDirty, _shelf);
            (_dexDirty, _bankDirty, _itemsDirty, _shelf) = (false, false, false, null);
        }
        var facts = _base;
        try
        {
            if (dex) facts = AchievementSources.WithDex(facts, _dex.Read());
            if (bank)
            {
                var entries = _bank.GetAll();
                facts = AchievementSources.WithBank(facts, entries, _bankCache.Read(_bank, entries));
            }
            if (items) facts = AchievementSources.WithItems(facts, _items.Read());
            if (shelf is not null) facts = AchievementSources.WithShelf(facts, shelf);
        }
        catch
        {
            // Read again next time: what failed stays dirty.
            lock (_gate)
            {
                _dexDirty |= dex; _bankDirty |= bank; _itemsDirty |= items;
                _shelf ??= shelf;
            }
            throw;
        }
        _base = facts;
        // The park's stores are two small preferences, read every time.
        facts = AchievementSources.WithPark(facts, _treasures.Load().Keys, _wilds.Load());
        return AchievementRules.WithLedger(facts, ledger);
    }
}
