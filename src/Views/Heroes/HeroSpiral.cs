namespace OcarinaNotes;

public readonly record struct Spot(double X, double Y);

public sealed class HeroSpiral
{
    public const double Door = 80;
    public const double Bend = 4;
    public const double Swirl = 24;
    public const int ProfileCap = 400;
    const double Spacing = 7;
    const int BendPoints = 40;
    const int SwirlPoints = 1060;
    const int Bins = 20;
    const double Spin = -0.06;
    const int TailPoints = 160;

    readonly Spot[] _points;
    readonly double[] _lengths;
    readonly double[] _nx;
    readonly double[] _ny;
    readonly double[] _sums = new double[Bins + 1];
    readonly int[] _ranks;
    readonly Spot[] _tail = new Spot[TailPoints + 1];
    readonly double[] _tailLengths = new double[TailPoints + 1];

    public HeroSpiral(IReadOnlyList<WorldProfile> profiles, WorldProfile? own, int? ownPercent)
    {
        var finished = new List<(long Minutes, int Index)>();
        for (var i = 0; i < profiles.Count; i++)
            if (profiles[i].Percent >= 100)
                finished.Add((profiles[i].PlayedMinutes, i));
        if (ownPercent >= 100)
            finished.Add((own?.PlayedMinutes ?? 0, -1));
        Done = finished.Count;
        _ranks = Enumerable.Repeat(-1, profiles.Count).ToArray();
        OwnRank = -1;
        var ordered = finished.OrderBy(f => f.Minutes).ThenBy(f => f.Index).ToList();
        for (var k = 0; k < ordered.Count; k++)
        {
            if (ordered[k].Index < 0)
                OwnRank = k;
            else
                _ranks[ordered[k].Index] = k;
        }

        Center = new Spot(Door + Bend + Swirl, -Bend);
        Hole = Math.Clamp(0.4 * Swirl * Math.Sqrt(Done / (double)ProfileCap), 0.09 * Swirl, 0.4 * Swirl);
        Inner = Hole * 1.38 + 1;
        Turns = Math.Clamp((Swirl - Inner) / Spacing, 1.2, 2.5);
        Gap = (Swirl - Inner) / Turns;

        var counts = new double[Bins];
        foreach (var profile in profiles)
            if (profile.Percent is >= (int)Door and < 100)
                counts[profile.Percent - (int)Door]++;
        if (ownPercent is { } mine && mine >= Door && mine < 100)
            counts[mine - (int)Door]++;
        var mean = Math.Max(0.5, counts.Average());
        for (var j = 0; j < Bins; j++)
            _sums[j + 1] = _sums[j] + 0.45 * mean + counts[j];

        var total = BendPoints + SwirlPoints + 1;
        _points = new Spot[total];
        _lengths = new double[total];
        _nx = new double[total];
        _ny = new double[total];
        for (var k = 0; k < BendPoints; k++)
        {
            var t = k / (double)BendPoints * Math.PI / 2;
            _points[k] = new Spot(Door + Bend * Math.Sin(t), -Bend + Bend * Math.Cos(t));
            Normal(k, Math.Cos(t), -Math.Sin(t));
        }
        var sweep = Turns * Math.PI * 2;
        var fall = -(Swirl - Inner) / sweep;
        for (var k = 0; k <= SwirlPoints; k++)
        {
            var a = Math.PI + sweep * k / SwirlPoints;
            var r = Swirl + fall * (a - Math.PI);
            var cos = Math.Cos(a);
            var sin = Math.Sin(a);
            var at = BendPoints + k;
            _points[at] = new Spot(Center.X + r * cos, Center.Y + r * sin);
            Normal(at, fall * cos - r * sin, fall * sin + r * cos);
        }
        for (var k = 1; k < total; k++)
        {
            var dx = _points[k].X - _points[k - 1].X;
            var dy = _points[k].Y - _points[k - 1].Y;
            _lengths[k] = _lengths[k - 1] + Math.Sqrt(dx * dx + dy * dy);
        }

        var depth = 0.45 * Hole;
        var drop = Inner - depth;
        var plunge = Math.Clamp(Math.PI * drop / Gap, 0.5 * Math.PI, 1.4 * Math.PI);
        var w = Math.Clamp(-fall * plunge / drop, 0, 1);
        var end = Math.PI + sweep;
        for (var k = 0; k <= TailPoints; k++)
        {
            var u = k / (double)TailPoints;
            var a = end + plunge * u;
            var r = Inner - drop * (w * u + (1 - w) * u * u);
            _tail[k] = new Spot(Center.X + r * Math.Cos(a), Center.Y + r * Math.Sin(a));
            if (k > 0)
            {
                var dx = _tail[k].X - _tail[k - 1].X;
                var dy = _tail[k].Y - _tail[k - 1].Y;
                _tailLengths[k] = _tailLengths[k - 1] + Math.Sqrt(dx * dx + dy * dy);
            }
        }
    }

    void Normal(int at, double tx, double ty)
    {
        var length = Math.Sqrt(tx * tx + ty * ty);
        (_nx[at], _ny[at]) = length < 1e-9 ? (0, -1) : (ty / length, -tx / length);
    }

    public int Done { get; }

    public int OwnRank { get; }

    public Spot Center { get; }

    public double Hole { get; }

    public double Inner { get; }

    public double Turns { get; }

    public double Gap { get; }

    public double Length => _lengths[^1];

    public double Right => Door + Bend + 2 * Swirl + 3;

    public double Top => -Bend - Swirl - 3;

    public double Bottom => -Bend + Swirl + 3;

    public int Count => _points.Length;

    public Spot Point(int index) => _points[index];

    public double LengthAt(int index) => _lengths[index];

    public int TailCount => _tail.Length;

    public Spot TailPoint(int index) => _tail[index];

    public double TailLength => _tailLengths[^1];

    public Spot InTail(double distance)
    {
        var target = Math.Clamp(distance, 0, TailLength);
        var k = Array.BinarySearch(_tailLengths, target);
        if (k >= 0)
            return _tail[k];
        k = Math.Clamp(~k, 1, _tail.Length - 1);
        var segment = _tailLengths[k] - _tailLengths[k - 1];
        var u = segment <= 0 ? 0 : (target - _tailLengths[k - 1]) / segment;
        return new Spot(_tail[k - 1].X + (_tail[k].X - _tail[k - 1].X) * u, _tail[k - 1].Y + (_tail[k].Y - _tail[k - 1].Y) * u);
    }

    public double Fade(Spot spot)
    {
        var dx = spot.X - Center.X;
        var dy = spot.Y - Center.Y;
        var from = Inner + 0.55 * Gap;
        var to = 0.62 * Hole;
        var u = Math.Clamp((Math.Sqrt(dx * dx + dy * dy) - to) / (from - to), 0, 1);
        return u * u * (3 - 2 * u);
    }

    public int Rank(int index) => index >= 0 && index < _ranks.Length ? _ranks[index] : -1;

    public double Distance(double percent)
    {
        var p = Math.Clamp(percent, Door, 99.999);
        var j = (int)Math.Floor(p) - (int)Door;
        var share = (_sums[j] + (_sums[j + 1] - _sums[j]) * (p - Math.Floor(p))) / _sums[Bins];
        return (0.02 + 0.97 * share) * Length;
    }

    public (Spot At, double Angle) ArmAt(double percent) => Along(Distance(percent));

    public (Spot At, double Angle) Along(double distance)
    {
        var target = Math.Clamp(distance, 0, Length);
        int lo = 1, hi = _lengths.Length - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_lengths[mid] < target)
                lo = mid + 1;
            else
                hi = mid;
        }
        var a = _points[lo - 1];
        var b = _points[lo];
        var segment = _lengths[lo] - _lengths[lo - 1];
        var u = segment <= 0 ? 0 : Math.Clamp((target - _lengths[lo - 1]) / segment, 0, 1);
        var nx = _nx[lo - 1] + (_nx[lo] - _nx[lo - 1]) * u;
        var ny = _ny[lo - 1] + (_ny[lo] - _ny[lo - 1]) * u;
        return (new Spot(a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u), Math.Atan2(ny, nx));
    }

    public Spot OnArm(double percent, double deviation, double across)
    {
        var (at, angle) = ArmAt(percent);
        var lean = (Math.Clamp(deviation / 3, -1, 1) * 0.3 + across * 0.06) * Gap;
        return new Spot(at.X + Math.Cos(angle) * lean, at.Y + Math.Sin(angle) * lean);
    }

    public Spot Inside(int rank)
    {
        var n = Math.Max(1, Done);
        var radius = 0.84 * Hole * Math.Sqrt((rank + 0.5) / n);
        var angle = rank * 2.39996;
        return new Spot(Center.X + radius * Math.Cos(angle), Center.Y + radius * Math.Sin(angle));
    }

    public Spot Turned(Spot spot, double time)
    {
        var angle = Spin * time;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var dx = spot.X - Center.X;
        var dy = spot.Y - Center.Y;
        return new Spot(Center.X + dx * cos - dy * sin, Center.Y + dx * sin + dy * cos);
    }
}
