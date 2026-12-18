using System.Diagnostics;
using System.Globalization;

namespace OcarinaNotes;

public enum BgmNodeKind
{
    Start,
    Asset,
    Wait,
    Switch,
    Random,
    Fork,
    WriteProperty,
    IncrementProperty,
    Callback
}

public enum BgmCurve
{
    Linear,
    Square,
    Sin,
    Sqrt,
    None
}

public enum BgmSourceEnd
{
    Immediate,
    NextMeasure,
    NextMarker
}

public readonly record struct BgmFade(BgmCurve Curve, double Seconds)
{
    public static readonly BgmFade Cut = new(BgmCurve.Linear, 0);

    public static float Rise(BgmCurve curve, float progress)
    {
        var p = Math.Clamp(progress, 0f, 1f);
        return curve switch
        {
            BgmCurve.Square => p * p,
            BgmCurve.Sqrt => MathF.Sqrt(p),
            BgmCurve.Sin => MathF.Sin(p * MathF.PI / 2),
            BgmCurve.None => 1f,
            _ => p
        };
    }

    public static float Fall(BgmCurve curve, float progress) => curve == BgmCurve.None ? 1f : Rise(curve, 1f - progress);
}

public sealed record BgmParam(int Index, BgmSourceEnd SourceEnd, BgmFade SourceFade, BgmFade DestinationFade, double DestinationOffset, bool Continue, double Tempo);

public sealed record BgmTransition(int Destination, bool Playing, BgmCondition? Condition, double Weight, BgmParam? Param);

public sealed class BgmNode
{
    public BgmNodeKind Kind { get; init; }
    public string Name { get; init; } = "";
    public IReadOnlyList<BgmTransition> Transitions { get; set; } = Array.Empty<BgmTransition>();
    public string Key { get; init; } = "";
    public double Duration { get; init; }
    public bool DurationAuto { get; init; }
    public bool DurationInfinite { get; init; }
    public double StartOffset { get; init; }
    public BgmFade FadeIn { get; init; }
    public BgmFade FadeOut { get; init; }
    public float Volume { get; init; } = 1;
    public int VolumeLocal { get; init; } = -1;
    public double Wait { get; init; }
    public bool WaitForever { get; init; }
    public int Target { get; init; } = -1;
    public BgmValue Value { get; init; }
    public int History { get; init; }
}

public sealed record BgmLocal(uint NameHash, BgmKind Kind, BgmValue Initial);

public sealed class BgmPiece
{
    public string Name { get; init; } = "";
    public double Tempo { get; init; } = 120;
    public BgmFade StopFade { get; init; }
    public IReadOnlyList<BgmLocal> Locals { get; init; } = Array.Empty<BgmLocal>();
    public IReadOnlyList<BgmNode> Nodes { get; init; } = Array.Empty<BgmNode>();
    public int Start { get; init; } = -1;
    public BgmCondition? StartBin { get; init; }
    public BgmCondition? StopBin { get; init; }

    public bool ReadsClock => Reads(BgmPlayer.ClockGlobals);

    public bool GatedByClock => new[] { StartBin, StopBin }.Any(c => c is not null && BgmPlayer.ClockGlobals.Any(c.Globals.Contains));

    public bool Reads(IEnumerable<int> globals) => Nodes.Any(n => n.Transitions.Any(t => t.Condition is { } c && globals.Any(c.Globals.Contains)));

    public IEnumerable<string> Keys => Nodes.Where(n => n.Kind == BgmNodeKind.Asset).Select(n => n.Key).Distinct(StringComparer.Ordinal);
}

public sealed record BgmLayerFade(string Target, BgmFade Fade, bool AtPosition);

public sealed record BgmCrossfade(string From, string To, BgmFade Out, BgmFade In);

public sealed record BgmLayer(string Name, IReadOnlyList<BgmLayerFade> Suspend, IReadOnlyList<BgmLayerFade> Resume, IReadOnlyList<BgmCrossfade> Crossfades)
{
    public BgmLayerFade? SuspendBy(string layer) => Suspend.FirstOrDefault(s => s.Target == layer);

    public BgmLayerFade? ResumeAfter(string layer) => Resume.FirstOrDefault(s => s.Target == layer);
}

public sealed record BgmScore(IReadOnlyDictionary<string, BgmPiece> Pieces, IReadOnlyList<BgmLocal> Globals, string Folder,
    IReadOnlyDictionary<string, BwavInfo?> Headers, IReadOnlyDictionary<string, BgmLayer> Layers, IReadOnlyDictionary<string, string> LayerOf)
{
    public BwavInfo? Header(string key) => Headers.TryGetValue(key, out var info) ? info : null;
}

public sealed class BgmGraph
{
    public const string Path = "Sound/Bgm/bgm.Product.111.byml.zs";
    public const string Streams = "Sound/Resource/Stream";

    readonly Logger _log;
    readonly InstallLoad<BgmScore> _score;

    public event Action? Ready
    {
        add => _score.Ready += value;
        remove => _score.Ready -= value;
    }

    public BgmGraph(Logger log, string folder)
    {
        _log = log;
        _score = new(folder, Load, e => _log.Write($"Jukebox: showing the score failed: {e.GetType().Name}: {e.Message}"));
    }

    public BgmScore? Current => _score.Current;

    public void SetFolder(string folder) => _score.SetFolder(folder);

    BgmScore? Load(string folder)
    {
        try
        {
            var watch = Stopwatch.StartNew();
            var file = System.IO.Path.Combine(folder, "romfs", Path);
            if (string.IsNullOrEmpty(folder) || !File.Exists(file))
            {
                _log.Write($"Jukebox: {file} does not exist; the Jukebox has no score");
                return null;
            }
            using var decompressor = Zs.Reader(folder, Zs.Common);
            var root = Byml.Map(Byml.Read(decompressor.Unwrap(File.ReadAllBytes(file)).ToArray())) ?? throw new InvalidDataException("the score is not a map");
            var globals = (Byml.List(root.GetValueOrDefault("GlobalProperty")) ?? Array.Empty<object?>()).Select(Property).ToList();
            var pieces = new Dictionary<string, BgmPiece>(StringComparer.Ordinal);
            var failed = 0;
            foreach (var (name, raw) in Byml.Map(root.GetValueOrDefault("BGM")) ?? new Dictionary<string, object?>())
            {
                try
                {
                    pieces[name] = Piece(name, Byml.Map(raw) ?? throw new InvalidDataException("not a map"));
                }
                catch (Exception e)
                {
                    failed++;
                    _log.Write($"Jukebox: the piece {name} could not be read ({e.GetType().Name}: {e.Message}); it is left out");
                }
            }
            var layers = new Dictionary<string, BgmLayer>(StringComparer.Ordinal);
            foreach (var (name, raw) in Byml.Map(root.GetValueOrDefault("Layer")) ?? new Dictionary<string, object?>())
                if (Byml.Map(raw) is { } layer)
                    layers[name] = Layer(name, layer);
            var layerOf = new Dictionary<string, string>(StringComparer.Ordinal);
            Hierarchy(Byml.List(root.GetValueOrDefault("Hierarchy")), null, layerOf);
            var headers = Headers(folder);
            _log.Write($"Jukebox: the score holds {pieces.Count} piece(s){(failed > 0 ? $", {failed} left out" : "")}, {layers.Count} layer rule(s) and {headers.Count(h => h.Value is not null)} stream header(s), read in {watch.ElapsedMilliseconds} ms");
            MemoryTrim.Soon();
            return new BgmScore(pieces, globals, folder, headers, layers, layerOf);
        }
        catch (Exception e)
        {
            _log.Write($"Jukebox: the score could not be read: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    Dictionary<string, BwavInfo?> Headers(string folder)
    {
        var headers = new Dictionary<string, BwavInfo?>(StringComparer.Ordinal);
        var directory = System.IO.Path.Combine(folder, "romfs", Streams);
        if (!Directory.Exists(directory))
            return headers;
        var head = new byte[Bwav.HeadBytes];
        foreach (var file in Directory.EnumerateFiles(directory, "BGM_*.bwav"))
        {
            var key = System.IO.Path.GetFileNameWithoutExtension(file);
            try
            {
                using var stream = File.OpenRead(file);
                stream.ReadExactly(head);
                headers[key] = Bwav.Info(head);
            }
            catch (Exception e)
            {
                headers[key] = null;
                _log.Write($"Jukebox: the header of the stream {key} could not be read ({e.GetType().Name}: {e.Message}); its parts run silent");
            }
        }
        return headers;
    }

    static BgmLayer Layer(string name, IReadOnlyDictionary<string, object?> map)
    {
        static IReadOnlyList<BgmLayerFade> Fades(object? raw) => (Byml.List(raw) ?? Array.Empty<object?>())
            .Select(Byml.Map).OfType<IReadOnlyDictionary<string, object?>>()
            .Select(f => new BgmLayerFade(f.GetValueOrDefault("TargetLayer") as string ?? "", Plain(f.GetValueOrDefault("Fade")), f.GetValueOrDefault("IsResumeSuspendPosition") is true))
            .ToList();
        var crossfades = (Byml.List(map.GetValueOrDefault("BgmTransitionSettings")) ?? Array.Empty<object?>())
            .Select(Byml.Map).OfType<IReadOnlyDictionary<string, object?>>()
            .Select(t => new BgmCrossfade(t.GetValueOrDefault("From") as string ?? "", t.GetValueOrDefault("To") as string ?? "", Plain(t.GetValueOrDefault("SourceFadeOut")), Plain(t.GetValueOrDefault("DestinationFadeIn"))))
            .ToList();
        return new BgmLayer(name, Fades(map.GetValueOrDefault("SuspendSettings")), Fades(map.GetValueOrDefault("ResumeSettings")), crossfades);
    }

    static BgmFade Plain(object? raw)
    {
        var map = Byml.Map(raw);
        return new BgmFade(Curve(map?.GetValueOrDefault("CurveType")), Byml.Number(map?.GetValueOrDefault("Time")) ?? 0);
    }

    static void Hierarchy(IReadOnlyList<object?>? nodes, string? layer, Dictionary<string, string> layerOf)
    {
        foreach (var raw in nodes ?? Array.Empty<object?>())
        {
            if (Byml.Map(raw) is not { } node)
                continue;
            var kind = node.GetValueOrDefault("Type") as string;
            var name = node.GetValueOrDefault("Name") as string ?? "";
            var here = kind == "Layer" ? name : layer;
            if (kind == "Player" && here is not null)
                layerOf[name] = here;
            Hierarchy(Byml.List(node.GetValueOrDefault("Underlayer")), here, layerOf);
        }
    }

    static BgmLocal Property(object? raw)
    {
        var map = Byml.Map(raw);
        var kind = (map?.GetValueOrDefault("Type") as string) switch
        {
            "Float" => BgmKind.Float,
            "String" => BgmKind.String,
            _ => BgmKind.Int
        };
        var hash = Byml.Number(map?.GetValueOrDefault("NameHash")) is { } h ? unchecked((uint)(long)h) : 0;
        var init = map?.GetValueOrDefault("InitializeValue");
        return new BgmLocal(hash, kind, Value(init, kind));
    }

    static BgmValue Value(object? raw, BgmKind kind)
    {
        var value = raw switch
        {
            string s => BgmValue.Of(s),
            bool b => BgmValue.Of(b ? 1 : 0),
            int i => BgmValue.Of(i),
            uint u => BgmValue.Of((int)u),
            float f => BgmValue.Of(f),
            double d => BgmValue.Of(d),
            _ => kind == BgmKind.String ? BgmValue.Of("") : kind == BgmKind.Float ? BgmValue.Of(0.0) : BgmValue.Of(0)
        };
        return value.As(kind);
    }

    static double Seconds(object? raw, double tempo)
    {
        var map = Byml.Map(raw);
        if (map is null)
            return 0;
        var value = Byml.Number(map.GetValueOrDefault("Value")) ?? 0;
        if (map.GetValueOrDefault("Type") as string == "Beat")
            return value * 60 / (Byml.Number(map.GetValueOrDefault("Tempo")) ?? tempo);
        return value;
    }

    static double? OwnTempo(object? raw) => Byml.Map(raw) is { } map && map.GetValueOrDefault("Type") as string == "Beat" ? Byml.Number(map.GetValueOrDefault("Tempo")) : null;

    static BgmCurve Curve(object? raw) => (raw as string) switch
    {
        "Square" => BgmCurve.Square,
        "Sin" => BgmCurve.Sin,
        "Sqrt" => BgmCurve.Sqrt,
        "None" => BgmCurve.None,
        _ => BgmCurve.Linear
    };

    static BgmFade Fade(object? raw, double tempo)
    {
        var map = Byml.Map(raw);
        return new BgmFade(Curve(map?.GetValueOrDefault("FadeCurveType")), Seconds(map?.GetValueOrDefault("FadeTime"), tempo));
    }

    static BgmCondition? Condition(object? raw) => raw switch
    {
        byte[] { Length: > 0 } bytes => BgmCondition.Parse(bytes),
        string { Length: > 0 } hex => BgmCondition.Parse(Convert.FromHexString(hex)),
        null => null,
        _ => throw new InvalidDataException($"a condition stored as {raw.GetType().Name}")
    };

    static BgmPiece Piece(string name, IReadOnlyDictionary<string, object?> map)
    {
        var tempo = Byml.Number(map.GetValueOrDefault("BgmDefaultTempo")) ?? 120;
        var locals = (Byml.List(map.GetValueOrDefault("Property")) ?? Array.Empty<object?>()).Select(Property).ToList();
        var parameters = new Dictionary<int, BgmParam>();
        foreach (var raw in Byml.List(map.GetValueOrDefault("TransitionParam")) ?? Array.Empty<object?>())
        {
            if (Byml.Map(raw) is not { } p || Byml.Number(p.GetValueOrDefault("Index")) is not { } number)
                continue;
            var own = OwnTempo(p.GetValueOrDefault("SourceEndOffset"))
                ?? OwnTempo(Byml.Map(p.GetValueOrDefault("SourceFadeOut"))?.GetValueOrDefault("FadeTime"))
                ?? OwnTempo(Byml.Map(p.GetValueOrDefault("DestinationFadeIn"))?.GetValueOrDefault("FadeTime"))
                ?? tempo;
            var end = (p.GetValueOrDefault("SourceEndType") as string) switch
            {
                "NextMeasure" => BgmSourceEnd.NextMeasure,
                "NextMarker" => BgmSourceEnd.NextMarker,
                _ => BgmSourceEnd.Immediate
            };
            parameters[(int)number] = new BgmParam((int)number, end, Fade(p.GetValueOrDefault("SourceFadeOut"), tempo), Fade(p.GetValueOrDefault("DestinationFadeIn"), tempo),
                Seconds(p.GetValueOrDefault("DestinationStartOffset"), tempo), p.GetValueOrDefault("DestinationStartPositionType") as string == "Continue", own);
        }
        var rawNodes = Byml.List(map.GetValueOrDefault("Node")) ?? Array.Empty<object?>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rawNodes.Count; i++)
            if (Byml.Map(rawNodes[i])?.GetValueOrDefault("Name") is string n)
                index[n] = i;
        var nodes = new List<BgmNode>(rawNodes.Count);
        var start = -1;
        foreach (var raw in rawNodes)
        {
            var n = Byml.Map(raw) ?? throw new InvalidDataException("a node that is not a map");
            var kind = Enum.TryParse<BgmNodeKind>(n.GetValueOrDefault("Type") as string, out var k) ? k : throw new InvalidDataException($"node type {n.GetValueOrDefault("Type")}");
            var volume = n.GetValueOrDefault("NodeVolume");
            var target = n.GetValueOrDefault("TargetProperty") as string;
            var targetIndex = target is { Length: > 1 } && target[0] == '%' && int.TryParse(target.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : -1;
            var node = new BgmNode
            {
                Kind = kind,
                Name = n.GetValueOrDefault("Name") as string ?? "",
                Key = n.GetValueOrDefault("Key") as string ?? "",
                Duration = Seconds(n.GetValueOrDefault("Duration"), tempo),
                DurationAuto = n.GetValueOrDefault("IsDurationAuto") is true,
                DurationInfinite = n.GetValueOrDefault("IsDurationInfinity") is true,
                StartOffset = Seconds(n.GetValueOrDefault("StartOffset"), tempo),
                FadeIn = new BgmFade(Curve(n.GetValueOrDefault("FadeInType")), Seconds(n.GetValueOrDefault("FadeInTime"), tempo)),
                FadeOut = new BgmFade(Curve(n.GetValueOrDefault("FadeOutType")), Seconds(n.GetValueOrDefault("FadeOutTime"), tempo)),
                Volume = volume is string ? 1 : (float)(Byml.Number(volume) ?? 1),
                VolumeLocal = volume is string v && v.Length > 1 && v[0] == '%' && int.TryParse(v.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vl) ? vl : -1,
                Wait = Seconds(n.GetValueOrDefault("WaitTime"), tempo),
                WaitForever = n.GetValueOrDefault("IsInfinity") is true,
                Target = targetIndex,
                Value = targetIndex >= 0 && targetIndex < locals.Count ? Value(n.GetValueOrDefault("Value"), locals[targetIndex].Kind) : Value(n.GetValueOrDefault("Value"), BgmKind.Int),
                History = (int)(Byml.Number(n.GetValueOrDefault("NumHistory")) ?? 0)
            };
            if (kind == BgmNodeKind.Start && start < 0)
                start = nodes.Count;
            nodes.Add(node);
        }
        for (var i = 0; i < rawNodes.Count; i++)
        {
            var transitions = new List<BgmTransition>();
            foreach (var raw in Byml.List(Byml.Map(rawNodes[i])!.GetValueOrDefault("Transition")) ?? Array.Empty<object?>())
            {
                var tr = Byml.Map(raw) ?? throw new InvalidDataException("a transition that is not a map");
                var dest = tr.GetValueOrDefault("DestinationNode") as string ?? "";
                if (!index.TryGetValue(dest, out var to))
                    throw new InvalidDataException($"a transition to the missing node {dest}");
                BgmParam? param = null;
                if (Byml.Number(tr.GetValueOrDefault("TransitionParamIndex")) is { } pi && !parameters.TryGetValue((int)pi, out param))
                    throw new InvalidDataException($"a transition naming the missing parameter {pi}");
                transitions.Add(new BgmTransition(to, tr.GetValueOrDefault("Type") as string == "Playing", Condition(tr.GetValueOrDefault("ConditionBin")),
                    Byml.Number(tr.GetValueOrDefault("RandomWeight")) ?? 1, param));
            }
            nodes[i].Transitions = transitions;
        }
        if (start < 0)
            throw new InvalidDataException("no Start node");
        var stopTime = map.GetValueOrDefault("StopFadeTime");
        return new BgmPiece
        {
            Name = name,
            Tempo = tempo,
            StopFade = new BgmFade(Curve(map.GetValueOrDefault("StopFadeCurveType")), stopTime is null ? 0 : Seconds(stopTime, tempo)),
            Locals = locals,
            Nodes = nodes,
            Start = start,
            StartBin = Condition(map.GetValueOrDefault("StartConditionBin")),
            StopBin = Condition(map.GetValueOrDefault("StopConditionBin"))
        };
    }

    public static BgmPiece Single(string key) => new()
    {
        Name = key,
        Tempo = 120,
        StopFade = new BgmFade(BgmCurve.Linear, 1),
        Nodes = new[]
        {
            new BgmNode { Kind = BgmNodeKind.Start, Name = "start", Transitions = new[] { new BgmTransition(1, true, null, 1, null) } },
            new BgmNode { Kind = BgmNodeKind.Asset, Name = key, Key = key, DurationAuto = true }
        },
        Start = 0
    };
}
