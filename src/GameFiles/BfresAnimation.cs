using System.Numerics;

namespace OcarinaNotes;

public sealed class BfresCurve
{
    readonly float[] _frames;
    readonly float[] _values;
    readonly float[] _slopes;

    public BfresCurve(float[] frames, float[] values, float[] slopes)
    {
        _frames = frames;
        _values = values;
        _slopes = slopes;
    }

    public float Sample(float frame)
    {
        if (_frames.Length == 0)
            return 0;
        if (frame <= _frames[0])
            return _values[0];
        var last = _frames.Length - 1;
        if (frame >= _frames[last])
            return _values[last];
        var lo = 0;
        var hi = last;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (_frames[mid] <= frame)
                lo = mid;
            else
                hi = mid;
        }
        var span = _frames[hi] - _frames[lo];
        if (span <= 0)
            return _values[hi];
        var t = (frame - _frames[lo]) / span;
        var t2 = t * t;
        var t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * _values[lo] + (t3 - 2 * t2 + t) * span * _slopes[lo] + (-2 * t3 + 3 * t2) * _values[hi] + (t3 - t2) * span * _slopes[hi];
    }
}

public sealed class BfresTrack
{
    public required string Bone { get; init; }
    public required Vector3? Scale { get; init; }
    public required Vector3? Rotation { get; init; }
    public required Vector3? Translation { get; init; }
    public required BfresCurve?[] Channels { get; init; }
    public bool Animated => Channels.Any(c => c is not null);

    public void Sample(float frame, ref Vector3 scale, ref Vector3 rotation, ref Vector3 translation)
    {
        if (Scale is { } s)
            scale = s;
        if (Rotation is { } r)
            rotation = r;
        if (Translation is { } t)
            translation = t;
        for (var i = 0; i < 3; i++)
        {
            if (Channels[i] is { } sc)
                scale = With(scale, i, sc.Sample(frame));
            if (Channels[3 + i] is { } tc)
                translation = With(translation, i, tc.Sample(frame));
            if (Channels[6 + i] is { } rc)
                rotation = With(rotation, i, rc.Sample(frame));
        }
    }

    static Vector3 With(Vector3 v, int axis, float value) => axis switch
    {
        0 => v with { X = value },
        1 => v with { Y = value },
        _ => v with { Z = value }
    };
}

public sealed record BfresClip(string Name, int Frames, bool Looping, IReadOnlyList<BfresTrack> Tracks);

public static class BfresAnimation
{
    public static IReadOnlyList<BfresClip> Parse(byte[] data, Func<string, bool>? wanted = null)
    {
        var f = new Bfres(data);
        var array = f.Ptr(0x58);
        var dict = f.Ptr(0x60);
        var count = dict > 0 ? (int)f.U32(dict + 4) : 0;
        var clips = new List<BfresClip>();
        for (var i = 0; i < count; i++)
        {
            var c = array + i * 0x50;
            f.Expect(c, "FSKA");
            var name = f.NameAt(c + 8);
            if (wanted is not null && !wanted(name))
                continue;
            var flags = f.U32(c + 4);
            if ((flags & 0x1000) == 0)
                throw new InvalidDataException($"{name}: rotations are not Euler angles");
            var frames = f.I32(c + 0x40);
            var boneCount = f.U16(c + 0x4C);
            var bones = f.Ptr(c + 0x28);
            var tracks = new List<BfresTrack>(boneCount);
            for (var b = 0; b < boneCount; b++)
                tracks.Add(Track(f, bones + b * 0x38, name));
            clips.Add(new BfresClip(name, Math.Max(1, frames), (flags & 4) != 0, tracks));
        }
        return clips;
    }

    static BfresTrack Track(Bfres f, int ba, string clip)
    {
        var flags = f.U32(ba + 0x28);
        var at = f.Ptr(ba + 0x10);
        Vector3? scale = null, rotation = null, translation = null;
        Vector3 Read(int p) => new(f.F32(p), f.F32(p + 4), f.F32(p + 8));
        if (at > 0)
        {
            if ((flags & 0x8) != 0)
            {
                scale = Read(at);
                at += 12;
            }
            if ((flags & 0x10) != 0)
            {
                rotation = Read(at);
                at += 16;
            }
            if ((flags & 0x20) != 0)
                translation = Read(at);
        }
        var channels = new BfresCurve?[9];
        var curves = f.Ptr(ba + 8);
        var curveCount = f.U8(ba + 0x2E);
        for (var k = 0; k < curveCount; k++)
        {
            var ca = curves + k * 0x30;
            var target = f.U32(ca + 0x14);
            var slot = target switch
            {
                0x04 => 0,
                0x08 => 1,
                0x0C => 2,
                0x10 => 3,
                0x14 => 4,
                0x18 => 5,
                0x20 => 6,
                0x24 => 7,
                0x28 => 8,
                _ => -1
            };
            if (slot >= 0)
                channels[slot] = Curve(f, ca, clip);
        }
        return new BfresTrack { Bone = f.NameAt(ba), Scale = scale, Rotation = rotation, Translation = translation, Channels = channels };
    }

    static BfresCurve Curve(Bfres f, int ca, string clip)
    {
        var flags = f.U16(ca + 0x10);
        var keys = f.U16(ca + 0x12);
        var frameType = flags & 3;
        var keyType = flags >> 2 & 3;
        var curveType = flags >> 4 & 7;
        if (curveType != 0)
            throw new InvalidDataException($"{clip}: curve type {curveType} is not a Hermite curve");
        var frameAt = f.Ptr(ca);
        var keyAt = f.Ptr(ca + 8);
        var scale = f.F32(ca + 0x24);
        var offset = f.F32(ca + 0x28);
        var slopeScale = f.F32(keyAt);
        var slopeOffset = f.F32(keyAt + 4);
        var frames = new float[keys];
        var values = new float[keys];
        var slopes = new float[keys];
        var size = keyType switch
        {
            0 => 4,
            1 => 2,
            2 => 1,
            _ => throw new InvalidDataException($"{clip}: key type {keyType}")
        };
        for (var j = 0; j < keys; j++)
        {
            frames[j] = frameType switch
            {
                0 => f.F32(frameAt + 4 * j),
                1 => f.I16(frameAt + 2 * j) / 32f,
                2 => f.U8(frameAt + j),
                _ => throw new InvalidDataException($"{clip}: frame type {frameType}")
            };
            var q = keyAt + 8 + j * 2 * size;
            float Step(int p) => size switch
            {
                4 => f.F32(p),
                2 => f.U16(p),
                _ => f.U8(p)
            };
            values[j] = offset + scale * Step(q);
            slopes[j] = slopeScale * Step(q + size) + slopeOffset;
        }
        return new BfresCurve(frames, values, slopes);
    }
}
