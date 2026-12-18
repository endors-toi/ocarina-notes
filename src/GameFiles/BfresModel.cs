using System.Numerics;

namespace OcarinaNotes;

public sealed record BfresBone(string Name, int Parent, Vector3 Scale, Vector3 Rotation, Vector3 Translation);

public sealed record BfresMaterial(string Name, IReadOnlyDictionary<string, string> Samplers, string Mode, float[] Parameters);

public sealed class BfresShape
{
    public required string Name { get; init; }
    public required int Material { get; init; }
    public required int Owner { get; init; }
    public required int SkinCount { get; init; }
    public required Vector3[] Positions { get; init; }
    public required Vector3[] Normals { get; init; }
    public required Vector4[] Tangents { get; init; }
    public required Vector2[] Uvs { get; init; }
    public required byte[] Bones { get; init; }
    public required float[] Weights { get; init; }
    public required int[] Triangles { get; init; }
}

public sealed class BfresModel
{
    const uint Float3 = 0x1805;
    const uint HalfFour = 0x1505;
    const uint Packed = 0x0E02;
    const uint UnormPair = 0x1201;
    const uint SnormPair = 0x1202;
    const uint HalfPair = 0x1205;
    const uint ByteFour = 0x0B03;
    const uint BytePair = 0x0903;
    const uint ByteOne = 0x0203;
    const uint UnormFour = 0x0B01;
    const uint UnormTwo = 0x0901;
    static readonly string[] Modes = { "opaque", "translucent", "mask" };

    BfresModel(IReadOnlyList<BfresBone> bones, int[] matrixBones, Matrix4x4[] inverseBinds, IReadOnlyList<BfresShape> shapes, IReadOnlyList<BfresMaterial> materials)
    {
        Bones = bones;
        MatrixBones = matrixBones;
        InverseBinds = inverseBinds;
        Shapes = shapes;
        Materials = materials;
    }

    public IReadOnlyList<BfresBone> Bones { get; }
    public int[] MatrixBones { get; }
    public Matrix4x4[] InverseBinds { get; }
    public int Smooth => InverseBinds.Length;
    public IReadOnlyList<BfresShape> Shapes { get; }
    public IReadOnlyList<BfresMaterial> Materials { get; }

    public static BfresModel Parse(byte[] data)
    {
        var f = new Bfres(data);
        var model = f.Ptr(0x28);
        f.Expect(model, "FMDL");
        var skeleton = f.Ptr(model + 0x18);
        f.Expect(skeleton, "FSKL");
        var boneCount = f.U16(skeleton + 0x38);
        var smooth = f.U16(skeleton + 0x3A);
        var rigid = f.U16(skeleton + 0x3C);
        var boneArray = f.Ptr(skeleton + 0x10);
        var bones = new List<BfresBone>(boneCount);
        for (var i = 0; i < boneCount; i++)
        {
            var b = boneArray + i * 0x58;
            var parent = f.U16(b + 0x22);
            bones.Add(new BfresBone(f.NameAt(b), parent == 0xFFFF ? -1 : parent,
                new Vector3(f.F32(b + 0x30), f.F32(b + 0x34), f.F32(b + 0x38)),
                new Vector3(f.F32(b + 0x3C), f.F32(b + 0x40), f.F32(b + 0x44)),
                new Vector3(f.F32(b + 0x4C), f.F32(b + 0x50), f.F32(b + 0x54))));
            if (bones[^1].Parent >= i)
                throw new InvalidDataException($"bone {bones[^1].Name} comes before its parent");
        }
        var list = f.Ptr(skeleton + 0x18);
        var matrixBones = new int[smooth + rigid];
        for (var i = 0; i < matrixBones.Length; i++)
        {
            matrixBones[i] = f.U16(list + 2 * i);
            if (matrixBones[i] >= boneCount)
                throw new InvalidDataException("the matrix list names a bone the skeleton lacks");
        }
        var inverse = f.Ptr(skeleton + 0x20);
        var inverseBinds = new Matrix4x4[smooth];
        for (var i = 0; i < smooth; i++)
        {
            var at = inverse + i * 48;
            float R(int row, int column) => f.F32(at + (row * 4 + column) * 4);
            inverseBinds[i] = new Matrix4x4(
                R(0, 0), R(1, 0), R(2, 0), 0,
                R(0, 1), R(1, 1), R(2, 1), 0,
                R(0, 2), R(1, 2), R(2, 2), 0,
                R(0, 3), R(1, 3), R(2, 3), 1);
        }

        var materials = new List<BfresMaterial>();
        var materialArray = f.Ptr(model + 0x38);
        var materialCount = f.U16(model + 0x6C);
        for (var i = 0; i < materialCount; i++)
        {
            var m = materialArray + i * 0xB0;
            var textureCount = f.U8(m + 0xA2);
            var samplers = f.Dict(f.Ptr(m + 0x38));
            var names = f.Ptr(m + 0x20);
            var bound = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var t = 0; t < textureCount && t < samplers.Count; t++)
                bound[samplers[t]] = f.NameAt(names + 8 * t);
            var mode = "opaque";
            var from = f.Ptr(m + 0x40);
            var to = f.Ptr(m + 0x48);
            for (var at = from; from > 0 && at + 8 <= to; at += 8)
            {
                var pointer = BitConverter.ToUInt64(data, at);
                if (pointer == 0 || pointer + 2 >= (ulong)data.Length)
                    continue;
                var word = f.Name((int)pointer);
                if (Modes.Contains(word))
                {
                    mode = word;
                    break;
                }
            }
            var parameters = Array.Empty<float>();
            var block = f.Ptr(m + 0x58);
            var size = (int)f.U32(m + 0xA8);
            if (block > 0 && size > 0 && block + size <= data.Length)
            {
                parameters = new float[size / 4];
                for (var p = 0; p < parameters.Length; p++)
                    parameters[p] = f.F32(block + 4 * p);
            }
            materials.Add(new BfresMaterial(f.NameAt(m + 8), bound, mode, parameters));
        }

        var shapes = new List<BfresShape>();
        var shapeArray = f.Ptr(model + 0x28);
        var shapeCount = f.U16(model + 0x6A);
        for (var i = 0; i < shapeCount; i++)
            shapes.Add(Shape(f, shapeArray + i * 0x60));
        return new BfresModel(bones, matrixBones, inverseBinds, shapes, materials);
    }

    static BfresShape Shape(Bfres f, int sh)
    {
        f.Expect(sh, "FSHP");
        var name = f.NameAt(sh + 8);
        var vertex = f.Ptr(sh + 0x10);
        f.Expect(vertex, "FVTX");
        var skinCount = f.U8(sh + 0x5A);
        var mesh = f.Ptr(sh + 0x18);
        if (f.U32(mesh + 0x24) != 3 || f.U32(mesh + 0x28) != 1)
            throw new InvalidDataException($"{name}: the first mesh is not a triangle list of 16-bit indices");
        var indexCount = (int)f.U32(mesh + 0x2C);
        var first = (int)f.U32(mesh + 0x30);
        var faces = f.Pool + (int)f.U32(mesh + 0x20);
        var vertexCount = (int)f.U32(vertex + 0x50);
        var triangles = new int[indexCount];
        var used = 0;
        for (var i = 0; i < indexCount; i++)
        {
            var index = f.U16(faces + i * 2) + first;
            if (index >= vertexCount)
                throw new InvalidDataException($"{name}: an index lies outside the vertices");
            triangles[i] = index;
            used = Math.Max(used, index + 1);
        }

        var attributeCount = f.U8(vertex + 0x4C);
        var bufferCount = f.U8(vertex + 0x4D);
        var strides = f.Ptr(vertex + 0x38);
        var sizes = f.Ptr(vertex + 0x30);
        var start = new int[bufferCount];
        var stride = new int[bufferCount];
        var offset = f.Pool + (int)f.U32(vertex + 0x48);
        for (var b = 0; b < bufferCount; b++)
        {
            start[b] = offset;
            stride[b] = (int)f.U32(strides + 16 * b);
            offset += (int)f.U32(sizes + 16 * b);
        }
        var attributes = new Dictionary<string, (uint Format, int Offset, int Buffer)>(StringComparer.Ordinal);
        var attributeArray = f.Ptr(vertex + 8);
        for (var a = 0; a < attributeCount; a++)
        {
            var at = attributeArray + a * 0x10;
            attributes[f.NameAt(at)] = (f.U32(at + 8), f.U16(at + 12), f.U8(at + 14));
        }
        if (!attributes.ContainsKey("_p0"))
            throw new InvalidDataException($"{name}: no position attribute");

        int At(string attribute, int v)
        {
            var (_, off, buffer) = attributes[attribute];
            return start[buffer] + v * stride[buffer] + off;
        }

        var positions = new Vector3[used];
        var normals = new Vector3[used];
        var tangents = new Vector4[used];
        var uvs = new Vector2[used];
        var bones = new byte[used * 4];
        var weights = new float[used * 4];
        var (positionFormat, _, _) = attributes["_p0"];
        attributes.TryGetValue("_n0", out var normal);
        attributes.TryGetValue("_t0", out var tangent);
        attributes.TryGetValue("_u0", out var uv);
        attributes.TryGetValue("_i0", out var index0);
        attributes.TryGetValue("_w0", out var weight0);
        for (var v = 0; v < used; v++)
        {
            var p = At("_p0", v);
            positions[v] = positionFormat switch
            {
                Float3 => new Vector3(f.F32(p), f.F32(p + 4), f.F32(p + 8)),
                HalfFour => new Vector3(f.Half(p), f.Half(p + 2), f.Half(p + 4)),
                _ => throw new InvalidDataException($"{name}: position format 0x{positionFormat:x4}")
            };
            normals[v] = normal.Format == Packed ? Unpack(f.U32(At("_n0", v))) : Vector3.UnitY;
            if (tangent.Format == Packed)
            {
                var packed = f.U32(At("_t0", v));
                var t = Unpack(packed);
                tangents[v] = new Vector4(t, (packed >> 30) is 1 or 0 ? 1 : -1);
            }
            else
                tangents[v] = new Vector4(1, 0, 0, 1);
            if (uv.Format != 0)
            {
                var u = At("_u0", v);
                uvs[v] = uv.Format switch
                {
                    UnormPair => new Vector2(f.U16(u) / 65535f, f.U16(u + 2) / 65535f),
                    SnormPair => new Vector2(Math.Max(-1, f.I16(u) / 32767f), Math.Max(-1, f.I16(u + 2) / 32767f)),
                    HalfPair => new Vector2(f.Half(u), f.Half(u + 2)),
                    _ => throw new InvalidDataException($"{name}: texture coordinate format 0x{uv.Format:x4}")
                };
            }
            var count = index0.Format switch
            {
                ByteFour => 4,
                BytePair => 2,
                ByteOne => 1,
                0 => 0,
                _ => throw new InvalidDataException($"{name}: bone index format 0x{index0.Format:x4}")
            };
            var bi = count == 0 ? 0 : At("_i0", v);
            for (var k = 0; k < count; k++)
                bones[v * 4 + k] = f.U8(bi + k);
            var weightCount = weight0.Format switch
            {
                UnormFour => 4,
                UnormTwo => 2,
                _ => 0
            };
            if (weightCount == 0)
                weights[v * 4] = 1;
            else
            {
                var w = At("_w0", v);
                var sum = 0f;
                for (var k = 0; k < weightCount && k < count; k++)
                {
                    weights[v * 4 + k] = f.U8(w + k) / 255f;
                    sum += weights[v * 4 + k];
                }
                if (sum <= 0)
                    weights[v * 4] = sum = 1;
                for (var k = 0; k < 4; k++)
                    weights[v * 4 + k] /= sum;
            }
        }
        return new BfresShape
        {
            Name = name,
            Material = f.U16(sh + 0x52),
            Owner = f.U16(sh + 0x54),
            SkinCount = skinCount,
            Positions = positions,
            Normals = normals,
            Tangents = tangents,
            Uvs = uvs,
            Bones = bones,
            Weights = weights,
            Triangles = triangles
        };
    }

    static Vector3 Unpack(uint packed) => new(Snorm10(packed), Snorm10(packed >> 10), Snorm10(packed >> 20));

    static float Snorm10(uint v)
    {
        var raw = (int)(v & 0x3FF);
        return Math.Max(-1f, (raw & 0x200) != 0 ? (raw - 1024) / 511f : raw / 511f);
    }

    public static Matrix4x4 Local(Vector3 scale, Quaternion rotation, Vector3 translation) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);

    public static Quaternion Euler(Vector3 r) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X);

    public void Sample(int b, BfresTrack track, float frame, float weight, Vector3[] scales, Quaternion[] rotations, Vector3[] translations)
    {
        var scale = Bones[b].Scale;
        var euler = Bones[b].Rotation;
        var translation = Bones[b].Translation;
        track.Sample(frame, ref scale, ref euler, ref translation);
        var rotation = Euler(euler);
        if (weight >= 1)
        {
            scales[b] = scale;
            rotations[b] = rotation;
            translations[b] = translation;
        }
        else if (weight > 0)
        {
            scales[b] = Vector3.Lerp(scales[b], scale, weight);
            rotations[b] = Quaternion.Slerp(rotations[b], rotation, weight);
            translations[b] = Vector3.Lerp(translations[b], translation, weight);
        }
    }

    public void Skin(Vector3[] scales, Quaternion[] rotations, Vector3[] translations, Matrix4x4 placement, Matrix4x4[] world, Vector4[] palette)
    {
        for (var i = 0; i < world.Length; i++)
        {
            var local = Local(scales[i], rotations[i], translations[i]);
            var parent = Bones[i].Parent;
            world[i] = parent >= 0 ? local * world[parent] : local * placement;
        }
        for (var m = 0; m < MatrixBones.Length && (m + 1) * 3 <= palette.Length; m++)
        {
            var skin = m < Smooth ? InverseBinds[m] * world[MatrixBones[m]] : world[MatrixBones[m]];
            palette[m * 3] = new Vector4(skin.M11, skin.M21, skin.M31, skin.M41);
            palette[m * 3 + 1] = new Vector4(skin.M12, skin.M22, skin.M32, skin.M42);
            palette[m * 3 + 2] = new Vector4(skin.M13, skin.M23, skin.M33, skin.M43);
        }
    }
}
