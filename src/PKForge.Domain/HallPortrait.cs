using System.Numerics;

namespace PKForge.Domain;

/// <summary>One Pokémon to stand in a group portrait: its size there, and its outline four times smaller.</summary>
public sealed class PortraitBody
{
    internal const int Coarse = 4;

    /// <summary><paramref name="solid"/> says whether the point at a fraction of the width and height is drawn.</summary>
    public PortraitBody(float width, float height, Func<float, float, bool> solid)
    {
        (Width, Height) = (Math.Max(1, width), Math.Max(1, height));
        (Columns, Rows) = (Math.Max(1, (int)Width / Coarse), Math.Max(1, (int)Height / Coarse));
        Words = (Columns + 63) / 64;
        (Outline, Face) = (new ulong[Rows * Words], new ulong[Rows * Words]);
        for (var y = 0; y < Rows; y++)
            for (var x = 0; x < Columns; x++)
            {
                if (!solid((x + 0.5f) / Columns, (y + 0.5f) / Rows)) continue;
                Outline[y * Words + x / 64] |= 1UL << x % 64;
                // What it is known by: the upper half, away from the edges.
                if (x >= Columns / 4 && x < Columns * 3 / 4 && y < Rows * 11 / 20) Face[y * Words + x / 64] |= 1UL << x % 64;
            }
        foreach (var word in Outline) Area += BitOperations.PopCount(word);
        foreach (var word in Face) FaceArea += BitOperations.PopCount(word);
    }

    public float Width { get; }
    public float Height { get; }
    internal int Columns { get; }
    internal int Rows { get; }
    internal int Words { get; }
    internal ulong[] Outline { get; }
    internal ulong[] Face { get; }
    internal int Area { get; }
    internal int FaceArea { get; }
}

/// <summary>Where a Pokémon stands: the middle of its feet, and how high it is above the front row.</summary>
public readonly record struct PortraitSpot(int Member, float X, float Y, float Lift);

/// <summary>
/// The group portrait of a winning team. Every order of the six is tried on the same steps, rising then
/// falling, and the one that hides nobody wins (the least visible Pokémon decides, its face counting most),
/// with one clear summit a little past the middle.
/// </summary>
public static class HallPortrait
{
    // How high each place stands, left to right.
    private static readonly float[][] Steps = [[], [3], [24, 3], [4, 32, 3], [3, 28, 42, 4], [3, 24, 44, 24, 2], [3, 20, 36, 48, 24, 2]];

    /// <summary>The team from left to right, between two sides, under <paramref name="top"/> and on <paramref name="foot"/>.</summary>
    public static IReadOnlyList<PortraitSpot> Compose(IReadOnlyList<PortraitBody> team, float left, float right, float top, float foot)
    {
        var n = Math.Min(team.Count, Steps.Length - 1);
        if (n == 0) return [];
        var (order, best, score) = (Enumerable.Range(0, n).ToArray(), Array.Empty<int>(), float.MinValue);
        var trial = new Trial(n, right, foot);
        do
        {
            var s = trial.Score(team, order, left, right, top, foot);
            if (s <= score) continue;
            (score, best) = (s, [.. order]);
        }
        while (Next(order));
        return Place(team, best, left, right, top, foot);
    }

    private static PortraitSpot[] Place(IReadOnlyList<PortraitBody> team, int[] order, float left, float right, float top, float foot)
    {
        var spots = new PortraitSpot[order.Length];
        Place(team, order, left, right, top, foot, spots);
        return spots;
    }

    private static void Place(IReadOnlyList<PortraitBody> team, int[] order, float left, float right, float top, float foot, Span<PortraitSpot> spots)
    {
        var n = order.Length;
        if (n == 0) return;
        var (first, last) = (team[order[0]].Width, team[order[n - 1]].Width);
        var gaps = 0f;
        for (var k = 0; k < n - 1; k++) gaps += (team[order[k]].Width + team[order[k + 1]].Width) / 2;
        // They overlap a little even with room to spare: a team, not a row.
        var close = gaps > 0 ? MathF.Min(0.86f, (right - left - (first + last) / 2) / gaps) : 0;
        var x = left + (right - left - gaps * close - (first + last) / 2) * 0.7f + first / 2;
        for (var k = 0; k < n; k++)
        {
            var body = team[order[k]];
            var lift = Math.Max(0, Math.Min(Steps[n][k], foot - top - body.Height));
            spots[k] = new PortraitSpot(order[k], x, foot - lift, lift);
            if (k < n - 1) x += (body.Width + team[order[k + 1]].Width) / 2 * close;
        }
    }

    private static bool Next(int[] order)
    {
        var i = order.Length - 2;
        while (i >= 0 && order[i] > order[i + 1]) i--;
        if (i < 0) return false;
        var j = order.Length - 1;
        while (order[j] < order[i]) j--;
        (order[i], order[j]) = (order[j], order[i]);
        Array.Reverse(order, i + 1, order.Length - i - 1);
        return true;
    }

    /// <summary>The coarse picture the outlines are laid on, front row first.</summary>
    private sealed class Trial(int n, float right, float foot)
    {
        private const int Margin = 24;
        private readonly int _rows = (int)(foot / PortraitBody.Coarse) + 2, _words = ((int)(right / PortraitBody.Coarse) + Margin * 2 + 127) / 64;
        private readonly ulong[] _taken = new ulong[((int)(foot / PortraitBody.Coarse) + 2) * (((int)(right / PortraitBody.Coarse) + Margin * 2 + 127) / 64)];
        private readonly PortraitSpot[] _spots = new PortraitSpot[n];
        private readonly int[] _front = new int[n];

        public float Score(IReadOnlyList<PortraitBody> team, int[] order, float left, float right, float top, float foot)
        {
            Place(team, order, left, right, top, foot, _spots);
            Array.Clear(_taken);
            for (var k = 0; k < n; k++) _front[k] = k;
            // Stable, so that two at the same height keep their order.
            for (var a = 1; a < n; a++)
                for (var b = a; b > 0 && _spots[_front[b]].Lift < _spots[_front[b - 1]].Lift; b--)
                    (_front[b], _front[b - 1]) = (_front[b - 1], _front[b]);
            var (least, sum) = (float.MaxValue, 0f);
            foreach (var k in _front)
            {
                var seen = Lay(team[order[k]], _spots[k]);
                (least, sum) = (Math.Min(least, seen), sum + seen);
            }
            var peak = 0;
            float Head(int k) => _spots[k].Y - team[order[k]].Height;
            for (var k = 1; k < n; k++)
                if (Head(k) < Head(peak)) peak = k;
            // Heads that go down before the summit, or up after it.
            var broken = 0f;
            for (var k = 0; k < n - 1; k++) broken += Math.Max(0, k < peak ? Head(k + 1) - Head(k) : Head(k) - Head(k + 1));
            return least * 2 + sum / n - broken / 160 - Math.Abs(_spots[peak].X - (left + (right - left) * 0.56f)) / 700;
        }

        /// <summary>Stands one behind those already there; how much of it shows.</summary>
        private float Lay(PortraitBody body, PortraitSpot spot)
        {
            var x = Math.Max(0, (int)(spot.X / PortraitBody.Coarse - body.Columns / 2f) + Margin);
            var y = (int)(spot.Y / PortraitBody.Coarse - body.Rows);
            var (word, shift) = (x / 64, x % 64);
            var (seen, face) = (0, 0);
            for (var row = Math.Max(0, -y); row < body.Rows && y + row < _rows; row++)
                for (var w = 0; w < body.Words; w++)
                {
                    var (outline, front) = (body.Outline[row * body.Words + w], body.Face[row * body.Words + w]);
                    if (outline == 0) continue;
                    var at = (y + row) * _words + word + w;
                    Cover(at, outline << shift, front << shift, ref seen, ref face);
                    if (shift > 0) Cover(at + 1, outline >> 64 - shift, front >> 64 - shift, ref seen, ref face);
                }
            return Math.Min(seen / (float)Math.Max(1, body.Area), face / (float)Math.Max(1, body.FaceArea) * 0.9f);
        }

        private void Cover(int at, ulong outline, ulong face, ref int seen, ref int faceSeen)
        {
            if (at >= _taken.Length) return;
            var free = ~_taken[at];
            seen += BitOperations.PopCount(outline & free);
            faceSeen += BitOperations.PopCount(face & free);
            _taken[at] |= outline;
        }
    }
}
