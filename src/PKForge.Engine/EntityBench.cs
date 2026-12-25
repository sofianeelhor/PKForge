using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>
/// One Pokémon's stats at any numbers, by PKHeX's own calculation for its format: DVs and Stat Exp, forms,
/// Let's Go's friendship and AVs, Legends: Arceus' Grit. It works on its own copy, never on the slot.
/// </summary>
internal sealed class EntityBench : IStatBench
{
    private readonly PKM _work;
    private readonly TuneSide _side;
    private readonly ushort[] _stats = new ushort[6];

    private EntityBench(PKM stored)
    {
        _work = stored.Clone();
        Limits = LimitsOf(stored);
        _side = new(stored.IsShiny, stored.Gender, stored.Form);
        Mint = stored.Format >= 8 && stored.StatAlignment != stored.Nature ? (int)stored.StatAlignment : null;
        Stored = new(stored.CurrentLevel, (int)stored.Nature, SaveEngineSession.GetIVsInAppOrder(stored), TrainingOf(stored));
        // A trained stat is asked for as 31 instead: what training adds then shows as its own share.
        if (_work is IHyperTrain trained) trained.HyperTrainFlags = 0;
    }

    /// <summary>Null for an empty slot.</summary>
    public static EntityBench? For(PKM stored) => stored.Species == 0 ? null : new EntityBench(stored);

    public TuneValues Stored { get; }
    public TuneLimits Limits { get; }
    public int? Mint { get; }

    public static TuneLimits LimitsOf(PKM entity)
    {
        var limits = entity switch
        {
            PB7 => TuneLimits.Awakening with { StrayEVs = entity.EVTotal > 0 },
            PA8 => TuneLimits.Grit,
            _ => TuneLimits.For(entity.Format, SaveEngineSession.TrainingCapsOf(entity)),
        };
        return limits with
        {
            MetLevel = entity.MetLevel,
            Trained = entity is IHyperTrain t ? [t.HT_HP, t.HT_ATK, t.HT_DEF, t.HT_SPA, t.HT_SPD, t.HT_SPE] : limits.Trained,
        };
    }

    private static int[] TrainingOf(PKM entity) => entity switch
    {
        PB7 a => [a.AV_HP, a.AV_ATK, a.AV_DEF, a.AV_SPA, a.AV_SPD, a.AV_SPE],
        PA8 g => [g.GV_HP, g.GV_ATK, g.GV_DEF, g.GV_SPA, g.GV_SPD, g.GV_SPE],
        _ => SaveEngineSession.GetEVsInAppOrder(entity),
    };

    public IReadOnlyList<int> Compute(int level, int nature, IReadOnlyList<int> ivs, IReadOnlyList<int> training)
    {
        ArgumentNullException.ThrowIfNull(ivs);
        ArgumentNullException.ThrowIfNull(training);
        Put(level, ivs);
        PutNature((Nature)nature);
        switch (_work)
        {
            case PB7 a:
                (a.AV_HP, a.AV_ATK, a.AV_DEF) = ((byte)training[0], (byte)training[1], (byte)training[2]);
                (a.AV_SPA, a.AV_SPD, a.AV_SPE) = ((byte)training[3], (byte)training[4], (byte)training[5]);
                break;
            case PA8 g:
                (g.GV_HP, g.GV_ATK, g.GV_DEF) = ((byte)training[0], (byte)training[1], (byte)training[2]);
                (g.GV_SPA, g.GV_SPD, g.GV_SPE) = ((byte)training[3], (byte)training[4], (byte)training[5]);
                break;
            default:
                SaveEngineSession.SetEVsFromAppOrder(_work, training);
                break;
        }
        _work.LoadStats(_work.PersonalInfo, _stats);
        // PKHeX keeps Speed before the two Specials.
        return [_stats[0], _stats[1], _stats[2], _stats[4], _stats[5], _stats[3]];
    }

    private void Put(int level, IReadOnlyList<int> ivs)
    {
        if (_work.CurrentLevel != level) _work.CurrentLevel = (byte)Math.Clamp(level, 1, 100);
        SaveEngineSession.SetIVsFromAppOrder(_work, ivs);
    }

    private void PutNature(Nature nature)
    {
        if (_work.Format <= 2 || _work.StatAlignment == nature) return;
        _work.StatAlignment = nature;
        // Generations 3 and 4 read the nature from the personality. Only the stats of this copy are
        // looked at, so any personality with the right remainder will do.
        if (_work.StatAlignment != nature) _work.PID = _work.PID % 0x7FFF_FFFFu / 25 * 25 + (uint)nature;
    }

    public TuneSide Side(TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (_work.Format > 2) return _side;
        SaveEngineSession.SetIVsFromAppOrder(_work, values.IVs);
        return new(_work.IsShiny, _work.Gender, _work.Form);
    }

    public IReadOnlyList<int>? Least(TuneValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (_work is not PB7 letsGo) return null;
        Put(values.Level, values.IVs);
        PutNature((Nature)values.Nature);
        Span<byte> least = stackalloc byte[6];
        AwakeningUtil.SetExpectedMinimumAVs(letsGo, least);
        return [least[0], least[1], least[2], least[3], least[4], least[5]];
    }
}
