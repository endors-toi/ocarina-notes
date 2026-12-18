using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace OcarinaNotes;

public sealed class ModelRenderer : IDisposable
{
    public const int Matrices = 256;
    const int IrisMask = 0x60 / 4;
    const int IrisPattern = 0x64 / 4;
    const float DefaultMask = 1.6f;
    const float DefaultPattern = 3.1f;
    const float IrisBright = 0.12f;
    const int Stride = 68;

    const string Shader = """
        cbuffer Frame : register(b0)
        {
            row_major float4x4 ViewProjection;
            float4 Eye;
            float4 Light;
        };
        cbuffer Palette : register(b1) { float4 Rows[768]; };
        cbuffer Material : register(b2) { float4 Has; float4 Kind; float4 Dark; float4 Base; float4 Lite; float4 Iris; float4 IrisTint; };
        Texture2D Albedo : register(t0);
        Texture2D Normals : register(t1);
        Texture2D Rough : register(t2);
        Texture2D Occlusion : register(t3);
        Texture2D Second : register(t4);
        Texture2D Mask : register(t5);
        SamplerState Smooth : register(s0);
        static const float ScleraLift = 1.3;
        struct In { float3 Position : POSITION; float3 Normal : NORMAL; float4 Tangent : TANGENT; float2 Uv : TEXCOORD; uint4 Bones : BLENDINDICES; float4 Weights : BLENDWEIGHT; };
        struct Out { float4 Position : SV_Position; float3 World : WORLD; float3 Normal : NORMAL; float4 Tangent : TANGENT; float2 Uv : TEXCOORD; };
        float3 Skin(uint b, float3 p, float w) { float4 q = float4(p, w); return float3(dot(Rows[b * 3], q), dot(Rows[b * 3 + 1], q), dot(Rows[b * 3 + 2], q)); }
        Out ClerkVertex(In i)
        {
            float3 p = 0; float3 n = 0; float3 t = 0;
            [unroll] for (int k = 0; k < 4; k++)
            {
                float w = i.Weights[k];
                if (w > 0)
                {
                    p += Skin(i.Bones[k], i.Position, 1) * w;
                    n += Skin(i.Bones[k], i.Normal, 0) * w;
                    t += Skin(i.Bones[k], i.Tangent.xyz, 0) * w;
                }
            }
            Out o;
            o.World = p;
            o.Normal = normalize(n);
            o.Tangent = float4(normalize(t), i.Tangent.w);
            o.Uv = i.Uv;
            o.Position = mul(float4(p, 1), ViewProjection);
            return o;
        }
        float4 ClerkPixel(Out i, bool front : SV_IsFrontFace) : SV_Target
        {
            float3 n = normalize(i.Normal);
            float3 toEye = normalize(Eye.xyz - i.World);
            if (dot(n, toEye) < 0 && Kind.y > 0) n = -n;
            if (Kind.x == 3)
            {
                float4 e = Albedo.Sample(Smooth, i.Uv);
                float3 h = normalize(Light.xyz + toEye);
                float glint = pow(max(0, dot(n, h)), 60);
                return float4(e.rgb, saturate(dot(e.rgb, float3(0.3, 0.4, 0.3)) * 0.35 + glint * 0.5));
            }
            float4 albedo = Albedo.Sample(Smooth, i.Uv);
            if (Kind.w > 0)
            {
                float g = pow(saturate(dot(albedo.rgb, float3(0.3, 0.59, 0.11))), 1 / 2.2);
                float3 ramp = g < 0.6 ? lerp(Dark.rgb, Base.rgb, g / 0.6) : lerp(Base.rgb, Lite.rgb, (g - 0.6) / 0.4);
                albedo.rgb = pow(saturate(ramp), 2.2);
            }
            if (Kind.x == 2)
            {
                float2 centred = i.Uv - 0.5;
                float4 sclera = Second.Sample(Smooth, i.Uv);
                float iris = Mask.Sample(Smooth, centred * Iris.x + 0.5).r;
                float4 pattern = Albedo.Sample(Smooth, centred * Iris.y + 0.5);
                if (IrisTint.w > 0)
                    pattern.rgb = IrisTint.rgb * saturate(dot(pattern.rgb, float3(0.3, 0.59, 0.11)) / IrisTint.w);
                albedo = lerp(sclera * ScleraLift, pattern, iris);
                float3 h = normalize(Light.xyz + toEye);
                float shine = pow(max(0, dot(n, h)), 90) * 0.4;
                return float4(albedo.rgb * (0.62 + 0.38 * max(0, dot(n, Light.xyz))) + shine, 1);
            }
            if (Kind.x == 1)
                clip(albedo.a - 0.5);
            if (Has.x > 0)
            {
                float2 xy = Normals.Sample(Smooth, i.Uv).rg * 2 - 1;
                float3 local = float3(xy, sqrt(saturate(1 - dot(xy, xy))));
                float3 t = normalize(i.Tangent.xyz - n * dot(n, i.Tangent.xyz));
                float3 b = cross(n, t) * i.Tangent.w;
                n = normalize(t * local.x + b * local.y + n * local.z);
            }
            float rough = Has.y > 0 ? Rough.Sample(Smooth, i.Uv).r : 0.6;
            float ao = Has.z > 0 ? Occlusion.Sample(Smooth, i.Uv).r : 1;
            float key = max(0, dot(n, Light.xyz));
            float fill = max(0, dot(n, toEye)) * 0.25;
            float sky = 0.5 + 0.5 * n.y;
            float3 h = normalize(Light.xyz + toEye);
            float power = lerp(80, 6, rough);
            float spec = pow(max(0, dot(n, h)), power) * (1 - rough) * 0.35 * key;
            float3 c = albedo.rgb * ((0.22 + 0.18 * sky) * ao + key * 0.85 + fill) + spec * lerp(1, albedo.rgb, Kind.z);
            return float4(c, 1);
        }
        """;

    sealed record Part(int Shape, int Material, ID3D11Buffer Vertices, ID3D11Buffer Indices, int Count, ID3D11ShaderResourceView?[] Views, Vector4 Has, Vector4 Kind, bool Tinted, Vector4 Eye);

    readonly PlaygroundGpu _gpu;
    readonly ID3D11VertexShader _vertex;
    readonly ID3D11PixelShader _pixel;
    readonly ID3D11InputLayout _layout;
    readonly ID3D11Buffer _palette;
    readonly ID3D11Buffer _material;
    readonly ID3D11BlendState _covered;
    readonly List<Part> _parts = new();
    readonly Dictionary<string, (ID3D11Texture2D Texture, ID3D11ShaderResourceView View)> _textures = new(StringComparer.Ordinal);

    public ModelRenderer(PlaygroundGpu gpu, GameModel look)
    {
        _gpu = gpu;
        var device = gpu.Device;
        var vertex = gpu.Compile(Shader, "ClerkVertex", "vs_5_0");
        _vertex = device.CreateVertexShader(vertex);
        _pixel = device.CreatePixelShader(gpu.Compile(Shader, "ClerkPixel", "ps_5_0"));
        _layout = device.CreateInputLayout(new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TANGENT", 0, Format.R32G32B32A32_Float, 24, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 40, 0),
            new InputElementDescription("BLENDINDICES", 0, Format.R8G8B8A8_UInt, 48, 0),
            new InputElementDescription("BLENDWEIGHT", 0, Format.R32G32B32A32_Float, 52, 0)
        }, vertex);
        _palette = gpu.Constants(Matrices * 3 * 16);
        _material = gpu.Constants(112);
        var covered = new BlendDescription { AlphaToCoverageEnable = true };
        covered.RenderTarget[0] = BlendDescription.Opaque.RenderTarget[0];
        _covered = device.CreateBlendState(covered);

        for (var index = 0; index < look.Model.Shapes.Count; index++)
        {
            var shape = look.Model.Shapes[index];
            if (!look.Drawn.Contains(shape.Material) || shape.Positions.Length == 0)
                continue;
            var material = look.Model.Materials[shape.Material];
            ID3D11ShaderResourceView? View(string sampler) =>
                material.Samplers.TryGetValue(sampler, out var name) && look.Textures.TryGetValue(name, out var texture) ? Texture(texture) : null;
            var eyeOuter = material.Samplers.ContainsKey("_e0") && !material.Samplers.ContainsKey("_a0");
            var eyeInner = material.Samplers.ContainsKey("_a1") && material.Samplers.ContainsKey("_gn3");
            var views = new[]
            {
                eyeOuter ? View("_e0") : View("_a0"),
                View("_n0"),
                View("_rgh0"),
                View("_ao0"),
                View("_a1"),
                View("_gn3")
            };
            var kind = eyeOuter ? 3 : eyeInner ? 2 : material.Mode == "mask" ? 1 : 0;
            var metal = material.Samplers.ContainsKey("_mt0") ? 1 : 0;
            var has = new Vector4(views[1] is null || eyeOuter ? 0 : 1, views[2] is null ? 0 : 1, views[3] is null ? 0 : 1, 0);
            _parts.Add(new Part(index, shape.Material, Vertices(shape), device.CreateBuffer(shape.Triangles, BindFlags.IndexBuffer), shape.Triangles.Length, views,
                has, new Vector4(kind, kind == 1 ? 1 : 0, metal, 0), material.Samplers.TryGetValue("_a0", out var albedo) && albedo == ClerkAssets.RupeeBody, kind == 2 ? EyeOf(material) : Vector4.Zero));
        }
        _parts.Sort((a, b) => Order(a).CompareTo(Order(b)));
    }

    public RupeeTint? Tint { get; set; }

    public Color? IrisTint { get; set; }

    static Vector4 EyeOf(BfresMaterial material) =>
        material.Parameters.Length > IrisPattern
            ? new Vector4(material.Parameters[IrisMask], material.Parameters[IrisPattern], 0, 0)
            : new Vector4(DefaultMask, DefaultPattern, 0, 0);

    static int Order(Part part) => part.Kind.X switch
    {
        3 => 2,
        1 => 1,
        _ => 0
    };

    ID3D11Buffer Vertices(BfresShape shape)
    {
        var count = shape.Positions.Length;
        var data = new byte[count * Stride];
        var span = data.AsSpan();
        for (var v = 0; v < count; v++)
        {
            var at = span[(v * Stride)..];
            MemoryMarshal.Write(at, shape.Positions[v]);
            MemoryMarshal.Write(at[12..], shape.Normals[v]);
            MemoryMarshal.Write(at[24..], shape.Tangents[v]);
            MemoryMarshal.Write(at[40..], shape.Uvs[v]);
            for (var k = 0; k < 4; k++)
            {
                at[48 + k] = shape.Bones[v * 4 + k];
                MemoryMarshal.Write(at[(52 + k * 4)..], shape.Weights[v * 4 + k]);
            }
        }
        return _gpu.Device.CreateBuffer(data, BindFlags.VertexBuffer);
    }

    ID3D11ShaderResourceView Texture(ClerkTexture texture)
    {
        if (_textures.TryGetValue(texture.Name, out var known))
            return known.View;
        var device = _gpu.Device;
        ID3D11Texture2D made;
        ID3D11ShaderResourceView view;
        if (texture.Format == ClerkTextureFormat.Rgba8)
        {
            var format = texture.Srgb ? Format.R8G8B8A8_UNorm_SRgb : Format.R8G8B8A8_UNorm;
            made = device.CreateTexture2D(new Texture2DDescription(format, (uint)texture.Width, (uint)texture.Height, 1, 0,
                BindFlags.ShaderResource | BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.GenerateMips));
            _gpu.Context.UpdateSubresource(texture.Data, made, 0, (uint)(texture.Width * 4), 0, null);
            view = device.CreateShaderResourceView(made);
            _gpu.Context.GenerateMips(view);
        }
        else
        {
            var bc7 = texture.Format == ClerkTextureFormat.Bc7;
            var format = bc7 ? texture.Srgb ? Format.BC7_UNorm_SRgb : Format.BC7_UNorm : Format.BC4_UNorm;
            var pitch = (texture.Width + 3) / 4 * (bc7 ? 16 : 8);
            var handle = GCHandle.Alloc(texture.Data, GCHandleType.Pinned);
            try
            {
                var description = new Texture2DDescription(format, (uint)((texture.Width + 3) / 4 * 4), (uint)((texture.Height + 3) / 4 * 4), 1, 1, BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
                made = device.CreateTexture2D(in description, new SubresourceData(handle.AddrOfPinnedObject(), (uint)pitch, 0));
            }
            finally
            {
                handle.Free();
            }
            view = device.CreateShaderResourceView(made);
        }
        _textures[texture.Name] = (made, view);
        return view;
    }

    public static Vector4[] Palette() => new Vector4[Matrices * 3];

    public static void Rest(BfresModel model, Matrix4x4 placement, Vector4[] palette)
    {
        var world = new Matrix4x4[model.Bones.Count];
        for (var i = 0; i < world.Length; i++)
        {
            var bone = model.Bones[i];
            var local = BfresModel.Local(bone.Scale, BfresModel.Euler(bone.Rotation), bone.Translation);
            world[i] = bone.Parent >= 0 ? local * world[bone.Parent] : local * placement;
        }
        for (var m = 0; m < model.MatrixBones.Length && (m + 1) * 3 <= palette.Length; m++)
        {
            var skin = m < model.Smooth ? model.InverseBinds[m] * world[model.MatrixBones[m]] : world[model.MatrixBones[m]];
            palette[m * 3] = new Vector4(skin.M11, skin.M21, skin.M31, skin.M41);
            palette[m * 3 + 1] = new Vector4(skin.M12, skin.M22, skin.M32, skin.M42);
            palette[m * 3 + 2] = new Vector4(skin.M13, skin.M23, skin.M33, skin.M43);
        }
    }

    public void Draw(ID3D11Buffer frame, Vector4[] palette, IReadOnlySet<int>? hidden = null)
    {
        var c = _gpu.Context;
        c.UpdateSubresource(palette, _palette, 0, 0, 0, null);
        c.IASetInputLayout(_layout);
        c.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        c.VSSetShader(_vertex);
        c.PSSetShader(_pixel);
        c.VSSetConstantBuffer(0, frame);
        c.VSSetConstantBuffer(1, _palette);
        c.PSSetConstantBuffer(0, frame);
        c.PSSetConstantBuffer(2, _material);
        c.PSSetSampler(0, _gpu.Linear);
        foreach (var part in _parts)
        {
            if (hidden is not null && hidden.Contains(part.Shape))
                continue;
            var tint = part.Tinted ? Tint : null;
            var material = new[]
            {
                part.Has, part.Kind with { W = tint is null ? 0 : 1 },
                tint is null ? Vector4.Zero : PlaygroundPalette.Colour(tint.Dark),
                tint is null ? Vector4.Zero : PlaygroundPalette.Colour(tint.Base),
                tint is null ? Vector4.Zero : PlaygroundPalette.Colour(tint.Light),
                part.Eye,
                part.Kind.X == 2 && IrisTint is { } iris ? new Vector4(PlaygroundPalette.Linear(iris), IrisBright) : Vector4.Zero
            };
            c.UpdateSubresource(material, _material, 0, 0, 0, null);
            for (var s = 0; s < part.Views.Length; s++)
                c.PSSetShaderResource((uint)s, part.Views[s]!);
            switch (part.Kind.X)
            {
                case 3:
                    c.OMSetBlendState(_gpu.Added);
                    c.OMSetDepthStencilState(_gpu.DepthRead, 0);
                    break;
                case 1:
                    c.OMSetBlendState(_covered);
                    c.OMSetDepthStencilState(_gpu.Depth, 0);
                    break;
                default:
                    c.OMSetBlendState(_gpu.Opaque);
                    c.OMSetDepthStencilState(_gpu.Depth, 0);
                    break;
            }
            c.IASetVertexBuffer(0, part.Vertices, Stride, 0);
            c.IASetIndexBuffer(part.Indices, Format.R32_UInt, 0);
            c.DrawIndexed((uint)part.Count, 0, 0);
        }
        for (var s = 0; s < 6; s++)
            c.PSSetShaderResource((uint)s, null!);
    }

    public void Dispose()
    {
        foreach (var part in _parts)
        {
            part.Vertices.Dispose();
            part.Indices.Dispose();
        }
        foreach (var (texture, view) in _textures.Values)
        {
            view.Dispose();
            texture.Dispose();
        }
        _vertex.Dispose();
        _pixel.Dispose();
        _layout.Dispose();
        _palette.Dispose();
        _material.Dispose();
        _covered.Dispose();
    }
}
