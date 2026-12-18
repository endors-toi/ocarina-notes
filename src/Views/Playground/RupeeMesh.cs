using System.Buffers.Binary;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace OcarinaNotes;

public sealed record RupeeFace(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal)
{
    public bool[] Creases { get; init; } = { true, true, true };
}

public sealed record RupeeTint(Color Dark, Color Base, Color Light);

public sealed record RupeeModels(RupeeMesh Body, RupeeMesh Gold, IReadOnlyDictionary<string, RupeeTint> Tints);

public sealed class RupeeMesh
{
    const uint HalfFour = 0x1505;
    const uint Packed1010102 = 0x0E02;
    const uint Triangles = 3;
    const uint ShortIndex = 1;

    RupeeMesh(IReadOnlyList<RupeeFace> faces, float height)
    {
        Faces = faces;
        Height = height;
    }

    public IReadOnlyList<RupeeFace> Faces { get; }
    public float Height { get; }

    public static RupeeMesh Parse(byte[] d)
    {
        if (d.Length < 0x40 || Encoding.ASCII.GetString(d, 0, 4) != "FRES")
            throw new InvalidDataException("not a BFRES file");
        var model = U64(d, 0x28);
        Expect(d, model, "FMDL");
        var vertexArray = U64(d, model + 0x20);
        var shapeArray = U64(d, model + 0x28);
        Expect(d, vertexArray, "FVTX");
        Expect(d, shapeArray, "FSHP");
        var relocation = U32(d, 0x18);
        Expect(d, relocation, "_RLT");
        if (U32(d, relocation + 8) < 2)
            throw new InvalidDataException("the relocation table names no buffer section");
        var pool = U32(d, relocation + 0x10 + 24 + 8);

        var attributes = U64(d, vertexArray + 0x08);
        var attributeCount = d[vertexArray + 0x4C];
        var stride = U32(d, U64(d, vertexArray + 0x38));
        var poolOffset = U32(d, vertexArray + 0x48);
        var vertexCount = U32(d, vertexArray + 0x50);
        int? position = null, normal = null;
        for (var i = 0; i < attributeCount; i++)
        {
            var at = attributes + i * 0x10;
            var name = Name(d, U64(d, at));
            var format = U32(d, at + 8);
            var offset = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 12));
            if (name == "_p0" && format == HalfFour)
                position = offset;
            if (name == "_n0" && format == Packed1010102)
                normal = offset;
        }
        if (position is null || normal is null)
            throw new InvalidDataException("no half-float position or packed normal attribute");

        var vertices = new (Vector3 P, Vector3 N)[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var at = (int)(pool + poolOffset + i * stride);
            var p = new Vector3(Half(d, at + position.Value), Half(d, at + position.Value + 2), Half(d, at + position.Value + 4));
            var packed = U32(d, at + normal.Value);
            var n = new Vector3(Snorm10(packed), Snorm10(packed >> 10), Snorm10(packed >> 20));
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                throw new InvalidDataException("a vertex position is not finite");
            vertices[i] = (p, n);
        }

        var mesh = U64(d, shapeArray + 0x18);
        var faceOffset = U32(d, mesh + 0x20);
        if (U32(d, mesh + 0x24) != Triangles || U32(d, mesh + 0x28) != ShortIndex)
            throw new InvalidDataException("the mesh is not an indexed triangle list of 16-bit indices");
        var indexCount = U32(d, mesh + 0x2C);
        var faces = new List<RupeeFace>();
        for (var t = 0; t + 2 < indexCount; t += 3)
        {
            var at = (int)(pool + faceOffset + t * 2);
            var ia = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
            var ib = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 2));
            var ic = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at + 4));
            if (ia >= vertexCount || ib >= vertexCount || ic >= vertexCount)
                throw new InvalidDataException("an index lies outside the vertices");
            var (a, na) = vertices[ia];
            var (b, nb) = vertices[ib];
            var (c, nc) = vertices[ic];
            var n = Vector3.Cross(b - a, c - a);
            if (n.LengthSquared() < 1e-12f)
                continue;
            n = Vector3.Normalize(n);
            if (Vector3.Dot(n, na + nb + nc) < 0)
                n = -n;
            faces.Add(new RupeeFace(a, b, c, n));
        }
        if (faces.Count == 0)
            throw new InvalidDataException("the mesh has no faces");
        var height = vertices.Max(v => v.P.Y) - vertices.Min(v => v.P.Y);
        return new RupeeMesh(WithCreases(faces), height);
    }

    static (long, long, long, long, long, long) EdgeKey(Vector3 a, Vector3 b)
    {
        static (long, long, long) K(Vector3 v) => ((long)MathF.Round(v.X * 1e4f), (long)MathF.Round(v.Y * 1e4f), (long)MathF.Round(v.Z * 1e4f));
        var ka = K(a);
        var kb = K(b);
        return ka.CompareTo(kb) <= 0 ? (ka.Item1, ka.Item2, ka.Item3, kb.Item1, kb.Item2, kb.Item3) : (kb.Item1, kb.Item2, kb.Item3, ka.Item1, ka.Item2, ka.Item3);
    }

    static List<RupeeFace> WithCreases(List<RupeeFace> faces)
    {
        var normals = new Dictionary<(long, long, long, long, long, long), List<Vector3>>();
        foreach (var face in faces)
            foreach (var (a, b) in new[] { (face.A, face.B), (face.B, face.C), (face.C, face.A) })
            {
                var key = EdgeKey(a, b);
                if (!normals.TryGetValue(key, out var list))
                    normals[key] = list = new List<Vector3>();
                list.Add(face.Normal);
            }
        bool Crease(Vector3 a, Vector3 b)
        {
            var list = normals[EdgeKey(a, b)];
            return list.Count != 2 || Vector3.Dot(list[0], list[1]) < 0.995f;
        }
        return faces.Select(f => f with { Creases = new[] { Crease(f.A, f.B), Crease(f.B, f.C), Crease(f.C, f.A) } }).ToList();
    }

    public static RupeeTint Tint(Bitmap stamp)
    {
        var data = stamp.LockBits(new Rectangle(0, 0, stamp.Width, stamp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var pixels = new byte[stamp.Width * stamp.Height * 4];
        try
        {
            for (var y = 0; y < stamp.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * stamp.Width * 4, stamp.Width * 4);
        }
        finally
        {
            stamp.UnlockBits(data);
        }
        var samples = new List<(float S, Color C)>();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 200)
                continue;
            var c = Color.FromArgb(pixels[i + 2], pixels[i + 1], pixels[i]);
            samples.Add((c.GetSaturation() * c.GetBrightness(), c));
        }
        if (samples.Count == 0)
            throw new InvalidDataException("the stamp has no opaque pixels");
        var rich = samples.OrderByDescending(s => s.S).Take(Math.Max(1, samples.Count / 3)).Select(s => s.C).ToList();
        var r = (int)rich.Average(c => c.R);
        var g = (int)rich.Average(c => c.G);
        var b = (int)rich.Average(c => c.B);
        var colour = Color.FromArgb(r, g, b);
        var hue = colour.GetHue();
        var saturation = MathF.Min(0.92f, colour.GetSaturation() * 1.1f + 0.05f);
        return new RupeeTint(Hsl(hue, saturation, 0.16f), Hsl(hue, saturation * 0.95f, 0.47f), Hsl(hue, saturation * 0.8f, 0.76f));
    }

    static Color Hsl(float hue, float saturation, float lightness)
    {
        var c = (1 - MathF.Abs(2 * lightness - 1)) * saturation;
        var x = c * (1 - MathF.Abs(hue / 60f % 2 - 1));
        var m = lightness - c / 2;
        var (r, g, b) = hue switch
        {
            < 60 => (c, x, 0f),
            < 120 => (x, c, 0f),
            < 180 => (0f, c, x),
            < 240 => (0f, x, c),
            < 300 => (x, 0f, c),
            _ => (c, 0f, x)
        };
        return Color.FromArgb((int)MathF.Round((r + m) * 255), (int)MathF.Round((g + m) * 255), (int)MathF.Round((b + m) * 255));
    }

    static int U64(byte[] d, long at) => checked((int)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan((int)at)));
    static uint U32(byte[] d, long at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)at));
    static float Half(byte[] d, int at) => (float)BinaryPrimitives.ReadHalfLittleEndian(d.AsSpan(at));

    static float Snorm10(uint v)
    {
        var raw = (int)(v & 0x3FF);
        return (raw & 0x200) != 0 ? (raw - 1024) / 511f : raw / 511f;
    }

    static string Name(byte[] d, int at)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(at));
        return Encoding.UTF8.GetString(d, at + 2, length);
    }

    static void Expect(byte[] d, long at, string magic)
    {
        if (at <= 0 || at + 4 > d.Length || Encoding.ASCII.GetString(d, (int)at, 4) != magic)
            throw new InvalidDataException($"no {magic} where the file points");
    }
}
