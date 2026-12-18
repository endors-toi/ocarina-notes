using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Color = System.Drawing.Color;

namespace OcarinaNotes;

public sealed class PlaygroundGpu : IDisposable
{
    const Format Target = Format.B8G8R8A8_UNorm_SRgb;
    const int Samples = 4;
    static readonly FeatureLevel[] Levels = { FeatureLevel.Level_11_0 };

    readonly ID3D11Texture2D?[] _staging = new ID3D11Texture2D?[2];
    readonly bool[] _written = new bool[2];
    ID3D11Texture2D? _colour;
    ID3D11Texture2D? _depth;
    ID3D11Texture2D? _resolved;
    ID3D11RenderTargetView? _target;
    ID3D11DepthStencilView? _depthView;
    int _next;

    PlaygroundGpu(ID3D11Device device, ID3D11DeviceContext context, string adapter, FeatureLevel level)
    {
        Device = device;
        Context = context;
        Adapter = adapter;
        Level = level;
        Linear = device.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, TextureAddressMode.Wrap, TextureAddressMode.Wrap, 0, 8, ComparisonFunction.Never, 0, float.MaxValue));
        Opaque = device.CreateBlendState(BlendDescription.Opaque);
        Blended = device.CreateBlendState(Blend(Vortice.Direct3D11.Blend.SourceAlpha, Vortice.Direct3D11.Blend.InverseSourceAlpha));
        Added = device.CreateBlendState(Blend(Vortice.Direct3D11.Blend.SourceAlpha, Vortice.Direct3D11.Blend.One));
        Depth = device.CreateDepthStencilState(DepthStencilDescription.Default);
        DepthRead = device.CreateDepthStencilState(DepthStencilDescription.DepthRead);
        Solid = device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { MultisampleEnable = true, DepthClipEnable = true });
    }

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public string Adapter { get; }
    public FeatureLevel Level { get; }
    public ID3D11SamplerState Linear { get; }
    public ID3D11BlendState Opaque { get; }
    public ID3D11BlendState Blended { get; }
    public ID3D11BlendState Added { get; }
    public ID3D11DepthStencilState Depth { get; }
    public ID3D11DepthStencilState DepthRead { get; }
    public ID3D11RasterizerState Solid { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    static BlendDescription Blend(Blend source, Blend destination)
    {
        var description = new BlendDescription();
        description.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = source,
            DestinationBlend = destination,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Vortice.Direct3D11.Blend.Zero,
            DestinationBlendAlpha = Vortice.Direct3D11.Blend.One,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        return description;
    }

    public static PlaygroundGpu Create(Logger log)
    {
        string? reason = null;
        foreach (var driver in new[] { DriverType.Hardware, DriverType.Warp })
        {
            try
            {
                D3D11.D3D11CreateDevice(IntPtr.Zero, driver, DeviceCreationFlags.BgraSupport, Levels, out var device, out var level, out var context).CheckError();
                if (device is null || context is null)
                    throw new InvalidOperationException("no device was returned");
                if (device.CheckMultisampleQualityLevels(Target, Samples) == 0)
                {
                    context.Dispose();
                    device.Dispose();
                    throw new InvalidOperationException($"{Samples}× multisampling is not offered");
                }
                if (reason is not null)
                    log.Write($"Playground: no hardware device ({reason}); drawing with WARP");
                var adapter = "an unnamed adapter";
                try
                {
                    using var dxgi = device.QueryInterface<IDXGIDevice>();
                    using var card = dxgi.GetAdapter();
                    adapter = card.Description.Description.TrimEnd('\0');
                }
                catch (SharpGen.Runtime.SharpGenException)
                {
                }
                log.Write($"Playground: Direct3D 11 on {adapter}, feature level {LevelText(level)}");
                return new PlaygroundGpu(device, context, adapter, level);
            }
            catch (Exception e)
            {
                reason ??= $"{e.GetType().Name}: {e.Message}";
                if (driver == DriverType.Warp)
                    throw new InvalidOperationException($"{reason}; WARP: {e.Message}");
            }
        }
        throw new InvalidOperationException(reason ?? "no device");
    }

    static string LevelText(FeatureLevel level) => level switch
    {
        FeatureLevel.Level_11_0 => "11_0",
        FeatureLevel.Level_11_1 => "11_1",
        _ => level.ToString()
    };

    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height && _target is not null)
            return;
        Release();
        Width = width;
        Height = height;
        _colour = Device.CreateTexture2D(new Texture2DDescription(Target, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, Samples, 0, ResourceOptionFlags.None));
        _depth = Device.CreateTexture2D(new Texture2DDescription(Format.D32_Float, (uint)width, (uint)height, 1, 1, BindFlags.DepthStencil, ResourceUsage.Default, CpuAccessFlags.None, Samples, 0, ResourceOptionFlags.None));
        _resolved = Device.CreateTexture2D(new Texture2DDescription(Target, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None));
        for (var i = 0; i < _staging.Length; i++)
        {
            _staging[i] = Device.CreateTexture2D(new Texture2DDescription(Target, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0, ResourceOptionFlags.None));
            _written[i] = false;
        }
        _target = Device.CreateRenderTargetView(_colour);
        _depthView = Device.CreateDepthStencilView(_depth);
    }

    public void Begin(Color clear)
    {
        var c = PlaygroundPalette.Linear(clear);
        Context.OMSetRenderTargets(_target!, _depthView);
        Context.ClearRenderTargetView(_target!, new Color4(c.X, c.Y, c.Z, 1));
        Context.ClearDepthStencilView(_depthView!, DepthStencilClearFlags.Depth, 1, 0);
        Context.RSSetState(Solid);
    }

    public void Viewport(Rectangle area)
    {
        Context.RSSetViewport(new Viewport(area.X, area.Y, Math.Max(1, area.Width), Math.Max(1, area.Height), 0, 1));
        Context.ClearDepthStencilView(_depthView!, DepthStencilClearFlags.Depth, 1, 0);
    }

    public unsafe bool End(Bitmap bitmap)
    {
        Context.ResolveSubresource(_resolved!, 0, _colour!, 0, Target);
        var write = _next;
        Context.CopyResource(_staging[write]!, _resolved!);
        _written[write] = true;
        _next = 1 - _next;
        var read = _next;
        if (!_written[read] || bitmap.Width != Width || bitmap.Height != Height)
            return false;
        var mapped = Context.Map(_staging[read]!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        var data = bitmap.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var row = Width * 4;
            for (var y = 0; y < Height; y++)
                Buffer.MemoryCopy((byte*)mapped.DataPointer + (long)y * mapped.RowPitch, (byte*)data.Scan0 + (long)y * data.Stride, row, row);
        }
        finally
        {
            bitmap.UnlockBits(data);
            Context.Unmap(_staging[read]!, 0);
        }
        return true;
    }

    public byte[] Compile(string source, string entry, string profile)
    {
        var result = Compiler.Compile(source, entry, "playground", profile, out var blob, out var errors);
        try
        {
            if (result.Failure || blob is null)
                throw new InvalidOperationException($"{entry} did not compile: {errors?.AsString() ?? result.ToString()}");
            return blob.AsBytes();
        }
        finally
        {
            blob?.Dispose();
            errors?.Dispose();
        }
    }

    public ID3D11Buffer Constants(int bytes) =>
        Device.CreateBuffer(new BufferDescription((uint)((bytes + 15) / 16 * 16), BindFlags.ConstantBuffer, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.None, 0));

    public ID3D11Buffer Dynamic(int bytes, BindFlags bind) =>
        Device.CreateBuffer(new BufferDescription((uint)bytes, bind, ResourceUsage.Dynamic, CpuAccessFlags.Write, ResourceOptionFlags.None, 0));

    public unsafe void Upload<T>(ID3D11Buffer buffer, ReadOnlySpan<T> items) where T : unmanaged
    {
        var mapped = Context.Map(buffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var bytes = MemoryMarshal.AsBytes(items);
            fixed (byte* source = bytes)
                Buffer.MemoryCopy(source, (void*)mapped.DataPointer, bytes.Length, bytes.Length);
        }
        finally
        {
            Context.Unmap(buffer, 0);
        }
    }

    void Release()
    {
        _target?.Dispose();
        _depthView?.Dispose();
        _colour?.Dispose();
        _depth?.Dispose();
        _resolved?.Dispose();
        for (var i = 0; i < _staging.Length; i++)
        {
            _staging[i]?.Dispose();
            _staging[i] = null;
            _written[i] = false;
        }
        _target = null;
        _depthView = null;
        _colour = _depth = _resolved = null;
    }

    public void Dispose()
    {
        Release();
        Linear.Dispose();
        Opaque.Dispose();
        Blended.Dispose();
        Added.Dispose();
        Depth.Dispose();
        DepthRead.Dispose();
        Solid.Dispose();
        Context.ClearState();
        Context.Flush();
        Context.Dispose();
        Device.Dispose();
    }
}
