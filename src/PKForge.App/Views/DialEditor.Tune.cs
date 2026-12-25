using System.Globalization;
using PKForge.Domain;

namespace PKForge.App.Views;

// The numbers behind the six stats: what this game lets a cell change, and the wheel that shows what they do.
internal sealed partial class DialEditor
{
    private Task TuneAsync(TunePage page, int stat = 0, bool readyMade = false) =>
        TuneWheel.ShowAsync(_host, _sprites, new(Session, _box, _slot, _detail, _read?.IsEgg ?? Ask(() => Session.GetMetInfo(_box, _slot))?.IsEgg == true, Apply), page, stat, readyMade);

    private void Apply(TuneChange change)
    {
        if (change.Edit is { } edit) Apply(edit);
        if (change.Potential is { } potential) ApplyPotential(potential);
    }

    /// <summary>The wheel on the number the cursor was on: a cell's key is its part and its stat.</summary>
    private Task TuneStatsAsync() =>
        TuneAsync(_spot.StartsWith("iv", StringComparison.Ordinal) ? TunePage.IVs : TunePage.Training, _spot.Length == 3 && char.IsDigit(_spot[2]) ? _spot[2] - '0' : 0);

    /// <summary>A number's stop: it turns when the game lets it, and says why when it doesn't.</summary>
    private Stop NumberOf(TuneLimits limits, TuneValues now, TunePart part, int stat, string name, int based)
    {
        var value = now.Of(part)[stat];
        var told = limits.ValuesKnown ? string.Create(CultureInfo.InvariantCulture, $"{StatNames[stat]} {name} {value}") : $"{StatNames[stat]} {name}";
        if (limits.Why(part) is { } why) return new(null, told, why);
        if (!limits.Turns(part, stat)) return new(null, told, !limits.GameBoy ? TuneLimits.NoIVs : stat == 0 ? "comes from the four others." : "goes with Sp. Atk.");
        var more = part == TunePart.IVs ? $"of {limits.IvMax}, base {based}."
            : limits.Left(now) is { } left ? left < 0 ? $"{-left} too many in all." : $"{left} left to give."
            : limits.Kind == TrainingKind.Grit ? $"of {limits.Most(part, stat, now)}, base {based}." : $"base {based}.";
        return new(null, told, more, Turn: new(by =>
        {
            var next = TuneMath.Turn(limits, now, part, stat, by);
            if (next != value) Apply(TuneChange.Between(limits, now, TuneMath.Set(limits, now, part, stat, next)));
        }, () => Apply(TuneChange.Between(limits, TuneValues.Of(Session, _box, _slot, Session.ReadEntity(_box, _slot), limits.Kind), now)))
        {
            // The drum turns through the values worth stopping on, by their place among them.
            Now = () => Array.IndexOf(Ladder(limits, now, part, stat), value),
            Set = i => Write(part, stat, Ladder(limits, now, part, stat)[i]),
            Most = Ladder(limits, now, part, stat).Length - 1,
        });
    }

    /// <summary>What a stat can hold, in the steps the game counts by, with what it holds now and the most it can take.</summary>
    internal static int[] Ladder(TuneLimits limits, TuneValues now, TunePart part, int stat)
    {
        if (part == TunePart.IVs && limits.IvChoices is { } choices) return [.. choices[stat].Append(now.IVs[stat]).Distinct().Order()];
        var (step, most) = (part == TunePart.IVs ? 1 : limits.Step, Math.Max(now.Of(part)[stat], TuneMath.Reach(limits, now, part, stat)));
        return [.. Enumerable.Range(0, most / step + 1).Select(i => i * step).Append(now.Of(part)[stat]).Append(most).Distinct().Order()];
    }

    /// <summary>Gives a stat one value, as close to it as the game and what is left allow.</summary>
    private void Write(TunePart part, int stat, int value)
    {
        var limits = Session.GetTuneLimits(_box, _slot);
        var now = TuneValues.Of(Session, _box, _slot, Session.ReadEntity(_box, _slot), limits.Kind);
        value = part == TunePart.IVs && limits.IvChoices is { } choices ? choices[stat].MinBy(iv => Math.Abs(iv - value)) : Math.Clamp(value, 0, Math.Max(now.Of(part)[stat], TuneMath.Reach(limits, now, part, stat)));
        if (value != now.Of(part)[stat]) Apply(TuneChange.Between(limits, now, TuneMath.Set(limits, now, part, stat, value)));
    }

    private void Give(TuneLimits limits, TuneValues now, TunePart part, Func<int, int> value) =>
        Apply(TuneChange.Between(limits, now, TuneMath.Follow(limits, now.With(part, [.. Enumerable.Range(0, 6).Select(value)]))));
}
