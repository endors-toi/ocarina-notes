using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace OcarinaNotes;

[StructLayout(LayoutKind.Sequential)]
public struct SceneFrame
{
    public Matrix4x4 ViewProjection;
    public Vector4 Eye;
    public Vector4 Light;
}

[StructLayout(LayoutKind.Sequential)]
public struct Placed
{
    public Vector4 Row0;
    public Vector4 Row1;
    public Vector4 Row2;
    public Vector4 Colour;

    public Placed(Matrix4x4 m, Vector4 colour)
    {
        Row0 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        Row1 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        Row2 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        Colour = colour;
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct Blob
{
    public Vector4 Centre;
    public Vector4 Shape;
}

public sealed class PlaygroundScene : IDisposable
{
    public const int Gold = 0;
    public static readonly Vector3 SceneLight = Vector3.Normalize(PlaygroundPalette.Light * new Vector3(1, 1, -1));

    const string Common = """
        cbuffer Frame : register(b0)
        {
            row_major float4x4 ViewProjection;
            float4 Eye;
            float4 Light;
        };
        float3 Apply(float4 r0, float4 r1, float4 r2, float3 p) { float4 q = float4(p, 1); return float3(dot(r0, q), dot(r1, q), dot(r2, q)); }
        float3 Turn(float4 r0, float4 r1, float4 r2, float3 n) { return float3(dot(r0.xyz, n), dot(r1.xyz, n), dot(r2.xyz, n)); }
        float3 ToLinear(float3 c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
        struct Placed { float4 Row0 : ROW0; float4 Row1 : ROW1; float4 Row2 : ROW2; float4 Colour : COLOR; };
        struct Lit { float4 Position : SV_Position; float3 World : WORLD; float3 Normal : NORMAL; float4 Colour : COLOR; };
        Lit Place(float3 p, float3 n, Placed i)
        {
            Lit o;
            o.World = Apply(i.Row0, i.Row1, i.Row2, p);
            o.Normal = normalize(Turn(i.Row0, i.Row1, i.Row2, n));
            o.Position = mul(float4(o.World, 1), ViewProjection);
            o.Colour = i.Colour;
            return o;
        }
        """;

    const string Boxes = Common + """
        Lit BoxVertex(float3 p : POSITION, float3 n : NORMAL, Placed i) { return Place(p, n, i); }
        float4 BoxPixel(Lit i) : SV_Target
        {
            float3 n = normalize(i.Normal);
            float key = max(0, dot(n, Light.xyz));
            float sky = 0.5 + 0.5 * n.y;
            return float4(i.Colour.rgb * (0.28 + 0.22 * sky + 0.75 * key), 1);
        }
        """;

    const string Rupees = Common + """
        cbuffer Tints : register(b1) { float4 Dark[5]; float4 Base[5]; float4 Lite[5]; };
        Lit RupeeVertex(float3 p : POSITION, float3 n : NORMAL, Placed i) { return Place(p, n, i); }
        float3 Sky(float3 r, int k)
        {
            float3 horizon = lerp(float3(0.66, 0.62, 0.6), Lite[k].rgb, 0.4);
            float3 zenith = float3(0.97, 0.97, 1);
            float3 below = lerp(Dark[k].rgb, float3(0.5, 0.27, 0.12), 0.5);
            return r.y < 0 ? lerp(horizon * 0.75, below, saturate(-r.y * 3)) : lerp(horizon, zenith, sqrt(r.y));
        }
        float4 RupeePixel(Lit i) : SV_Target
        {
            int k = (int)i.Colour.x;
            float3 n = normalize(i.Normal);
            float3 into = normalize(i.World - Eye.xyz);
            if (dot(n, into) > 0) n = -n;
            float3 l = Light.xyz;
            float nv = saturate(-dot(n, into));
            float3 inner = refract(into, n, 0.64);
            float glow = saturate(0.5 + 0.5 * dot(inner, normalize(float3(l.x, -l.y, l.z))));
            float key = saturate(dot(n, l));
            float t = saturate(0.05 + 0.6 * glow * glow + 0.45 * key);
            float3 c = t < 0.7 ? lerp(Dark[k].rgb, Base[k].rgb, t / 0.7) : lerp(Base[k].rgb, Lite[k].rgb, (t - 0.7) / 0.3);
            float3 r = reflect(into, n);
            float edge = pow(1 - nv, 3);
            c = lerp(c, Sky(r, k), 0.06 + 0.6 * edge);
            float rl = saturate(dot(r, l));
            float glint = pow(rl, 300) * 1.6 + pow(rl, 24) * 0.3;
            float fill = pow(saturate(dot(r, normalize(float3(-l.x, 0.45, -l.z)))), 60) * 0.45;
            c += (glint + fill) * lerp(float3(1, 1, 1), Lite[k].rgb, 0.25);
            return float4(ToLinear(saturate(c)), 1);
        }
        """;

    const string Shadows = Common + """
        struct BlobIn { float4 Centre : CENTRE; float4 Shape : SHAPE; };
        struct BlobOut { float4 Position : SV_Position; float2 At : AT; float Alpha : ALPHA; };
        BlobOut ShadowVertex(uint v : SV_VertexID, BlobIn i)
        {
            float2 corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
            float2 c = corners[v];
            BlobOut o;
            float3 w = i.Centre.xyz + float3(c.x * i.Shape.x, 0, c.y * i.Shape.y);
            o.Position = mul(float4(w, 1), ViewProjection);
            o.At = c;
            o.Alpha = i.Shape.z;
            return o;
        }
        float4 ShadowPixel(BlobOut i) : SV_Target
        {
            float d = saturate(1 - length(i.At));
            return float4(0, 0, 0, i.Alpha * d * d);
        }
        """;

    readonly PlaygroundGpu _gpu;
    readonly ID3D11Buffer _frame;
    readonly ID3D11Buffer _tints;
    readonly ID3D11VertexShader _boxVertex;
    readonly ID3D11PixelShader _boxPixel;
    readonly ID3D11InputLayout _boxLayout;
    readonly ID3D11Buffer _cube;
    readonly ID3D11VertexShader _rupeeVertex;
    readonly ID3D11PixelShader _rupeePixel;
    readonly ID3D11InputLayout _rupeeLayout;
    readonly ID3D11VertexShader _shadowVertex;
    readonly ID3D11PixelShader _shadowPixel;
    readonly ID3D11InputLayout _shadowLayout;
    readonly ID3D11Buffer? _bodyMesh;
    readonly ID3D11Buffer? _goldMesh;
    readonly int _bodyCount;
    readonly int _goldCount;
    ID3D11Buffer? _boxes;
    int _boxCapacity;
    ID3D11Buffer? _rupees;
    int _rupeeCapacity;
    ID3D11Buffer? _blobs;
    int _blobCapacity;

    public PlaygroundScene(PlaygroundGpu gpu, RupeeModels? models)
    {
        _gpu = gpu;
        var device = gpu.Device;
        _frame = gpu.Constants(Marshal.SizeOf<SceneFrame>());
        _tints = gpu.Constants(16 * 15);

        var boxVertex = gpu.Compile(Boxes, "BoxVertex", "vs_5_0");
        _boxVertex = device.CreateVertexShader(boxVertex);
        _boxPixel = device.CreatePixelShader(gpu.Compile(Boxes, "BoxPixel", "ps_5_0"));
        _boxLayout = device.CreateInputLayout(MeshElements(), boxVertex);
        var cube = Cube();
        _cube = device.CreateBuffer(cube, BindFlags.VertexBuffer);

        var rupeeVertex = gpu.Compile(Rupees, "RupeeVertex", "vs_5_0");
        _rupeeVertex = device.CreateVertexShader(rupeeVertex);
        _rupeePixel = device.CreatePixelShader(gpu.Compile(Rupees, "RupeePixel", "ps_5_0"));
        _rupeeLayout = device.CreateInputLayout(MeshElements(), rupeeVertex);

        var shadowVertex = gpu.Compile(Shadows, "ShadowVertex", "vs_5_0");
        _shadowVertex = device.CreateVertexShader(shadowVertex);
        _shadowPixel = device.CreatePixelShader(gpu.Compile(Shadows, "ShadowPixel", "ps_5_0"));
        _shadowLayout = device.CreateInputLayout(new[]
        {
            new InputElementDescription("CENTRE", 0, Format.R32G32B32A32_Float, 0, 0, InputClassification.PerInstanceData, 1),
            new InputElementDescription("SHAPE", 0, Format.R32G32B32A32_Float, 16, 0, InputClassification.PerInstanceData, 1)
        }, shadowVertex);

        if (models is not null)
        {
            var body = Flat(models.Body);
            var gold = Flat(models.Gold);
            _bodyMesh = device.CreateBuffer(body, BindFlags.VertexBuffer);
            _goldMesh = device.CreateBuffer(gold, BindFlags.VertexBuffer);
            _bodyCount = body.Length / 6;
            _goldCount = gold.Length / 6;
            var tints = new Vector4[15];
            for (var k = 0; k < 5; k++)
                if (models.Tints.TryGetValue(PlaygroundRupees.Stamps[k], out var tint))
                {
                    tints[k] = PlaygroundPalette.Colour(tint.Dark);
                    tints[5 + k] = PlaygroundPalette.Colour(tint.Base);
                    tints[10 + k] = PlaygroundPalette.Colour(tint.Light);
                }
                else
                    tints[k] = tints[5 + k] = tints[10 + k] = PlaygroundPalette.Colour(PlaygroundRupees.Plain[k]);
            gpu.Context.UpdateSubresource(tints, _tints, 0, 0, 0, null);
        }
    }

    static InputElementDescription[] MeshElements() => new[]
    {
        new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
        new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0, InputClassification.PerVertexData, 0),
        new InputElementDescription("ROW", 0, Format.R32G32B32A32_Float, 0, 1, InputClassification.PerInstanceData, 1),
        new InputElementDescription("ROW", 1, Format.R32G32B32A32_Float, 16, 1, InputClassification.PerInstanceData, 1),
        new InputElementDescription("ROW", 2, Format.R32G32B32A32_Float, 32, 1, InputClassification.PerInstanceData, 1),
        new InputElementDescription("COLOR", 0, Format.R32G32B32A32_Float, 48, 1, InputClassification.PerInstanceData, 1)
    };

    static float[] Flat(RupeeMesh mesh)
    {
        var data = new List<float>(mesh.Faces.Count * 18);
        foreach (var face in mesh.Faces)
            foreach (var p in new[] { face.A, face.B, face.C })
                data.AddRange(new[] { p.X, p.Y, p.Z, face.Normal.X, face.Normal.Y, face.Normal.Z });
        return data.ToArray();
    }

    static float[] Cube()
    {
        var data = new List<float>();
        void Face(Vector3 n, Vector3 u, Vector3 v)
        {
            var c = n * 0.5f;
            var corners = new[] { c - u * 0.5f - v * 0.5f, c + u * 0.5f - v * 0.5f, c + u * 0.5f + v * 0.5f, c - u * 0.5f + v * 0.5f };
            foreach (var i in new[] { 0, 1, 2, 0, 2, 3 })
                data.AddRange(new[] { corners[i].X, corners[i].Y, corners[i].Z, n.X, n.Y, n.Z });
        }
        Face(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        Face(-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY);
        Face(Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX);
        Face(-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);
        Face(Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);
        Face(-Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX);
        return data.ToArray();
    }

    public bool HasRupees => _bodyMesh is not null;

    public void Frame(Matrix4x4 view, Matrix4x4 projection, Vector3 eye)
    {
        var frame = new SceneFrame { ViewProjection = view * projection, Eye = new Vector4(eye, 1), Light = new Vector4(SceneLight, 0) };
        _gpu.Context.UpdateSubresource(in frame, _frame, 0, 0, 0, null);
        _gpu.Context.VSSetConstantBuffer(0, _frame);
        _gpu.Context.PSSetConstantBuffer(0, _frame);
    }

    public ID3D11Buffer FrameBuffer => _frame;

    ID3D11Buffer Ensure(ref ID3D11Buffer? buffer, ref int capacity, int count, int stride)
    {
        if (buffer is null || capacity < count)
        {
            buffer?.Dispose();
            capacity = Math.Max(64, Math.Max(count, capacity * 2));
            buffer = _gpu.Dynamic(capacity * stride, BindFlags.VertexBuffer);
        }
        return buffer;
    }

    public void DrawBoxes(ReadOnlySpan<Placed> boxes)
    {
        if (boxes.Length == 0)
            return;
        var stride = Marshal.SizeOf<Placed>();
        var buffer = Ensure(ref _boxes, ref _boxCapacity, boxes.Length, stride);
        _gpu.Upload(buffer, boxes);
        var c = _gpu.Context;
        c.IASetInputLayout(_boxLayout);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.IASetVertexBuffer(0, _cube, 24, 0);
        c.IASetVertexBuffer(1, buffer, (uint)stride, 0);
        c.VSSetShader(_boxVertex);
        c.PSSetShader(_boxPixel);
        c.OMSetBlendState(_gpu.Opaque);
        c.OMSetDepthStencilState(_gpu.Depth, 0);
        c.DrawInstanced(36, (uint)boxes.Length, 0, 0);
    }

    public void DrawRupees(ReadOnlySpan<Placed> body, ReadOnlySpan<Placed> gold)
    {
        if (_bodyMesh is null || _goldMesh is null)
            return;
        var c = _gpu.Context;
        c.IASetInputLayout(_rupeeLayout);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.VSSetShader(_rupeeVertex);
        c.PSSetShader(_rupeePixel);
        c.PSSetConstantBuffer(1, _tints);
        c.OMSetBlendState(_gpu.Opaque);
        c.OMSetDepthStencilState(_gpu.Depth, 0);
        var stride = Marshal.SizeOf<Placed>();
        var all = new Placed[body.Length + gold.Length];
        body.CopyTo(all);
        gold.CopyTo(all.AsSpan(body.Length));
        if (all.Length == 0)
            return;
        var buffer = Ensure(ref _rupees, ref _rupeeCapacity, all.Length, stride);
        _gpu.Upload<Placed>(buffer, all);
        if (body.Length > 0)
        {
            c.IASetVertexBuffer(0, _bodyMesh, 24, 0);
            c.IASetVertexBuffer(1, buffer, (uint)stride, 0);
            c.DrawInstanced((uint)_bodyCount, (uint)body.Length, 0, 0);
        }
        if (gold.Length > 0)
        {
            c.IASetVertexBuffer(0, _goldMesh, 24, 0);
            c.IASetVertexBuffer(1, buffer, (uint)stride, (uint)(body.Length * stride));
            c.DrawInstanced((uint)_goldCount, (uint)gold.Length, 0, 0);
        }
    }

    public void DrawShadows(ReadOnlySpan<Blob> blobs)
    {
        if (blobs.Length == 0)
            return;
        var stride = Marshal.SizeOf<Blob>();
        var buffer = Ensure(ref _blobs, ref _blobCapacity, blobs.Length, stride);
        _gpu.Upload(buffer, blobs);
        var c = _gpu.Context;
        c.IASetInputLayout(_shadowLayout);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.IASetVertexBuffer(0, buffer, (uint)stride, 0);
        c.VSSetShader(_shadowVertex);
        c.PSSetShader(_shadowPixel);
        c.OMSetBlendState(_gpu.Blended);
        c.OMSetDepthStencilState(_gpu.DepthRead, 0);
        c.DrawInstanced(6, (uint)blobs.Length, 0, 0);
    }

    public void Dispose()
    {
        _frame.Dispose();
        _tints.Dispose();
        _boxVertex.Dispose();
        _boxPixel.Dispose();
        _boxLayout.Dispose();
        _cube.Dispose();
        _rupeeVertex.Dispose();
        _rupeePixel.Dispose();
        _rupeeLayout.Dispose();
        _shadowVertex.Dispose();
        _shadowPixel.Dispose();
        _shadowLayout.Dispose();
        _bodyMesh?.Dispose();
        _goldMesh?.Dispose();
        _boxes?.Dispose();
        _rupees?.Dispose();
        _blobs?.Dispose();
    }
}
