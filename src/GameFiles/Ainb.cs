using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace OcarinaNotes;

public sealed class AinbUnsupported : IOException
{
    public AinbUnsupported(string message) : base(message) { }
}

public enum AinbKind { Int, Bool, Float, String, Vec3f, Ptr }

public sealed class AinbValue
{
    public uint Raw { get; set; }
    public string? Text { get; set; }
    public byte[]? Vector { get; set; }

    public AinbValue Copy() => new() { Raw = Raw, Text = Text, Vector = Vector?.ToArray() };

    public static AinbValue Of(string text) => new() { Text = text };

    public static AinbValue Of(int value) => new() { Raw = unchecked((uint)value) };

    public static AinbValue Of(bool value) => new() { Raw = value ? 1u : 0u };
}

public sealed class AinbImmediate
{
    public string Name { get; set; } = "";
    public uint Flags { get; set; }
    public AinbValue Value { get; set; } = new();

    public AinbImmediate Copy() => new() { Name = Name, Flags = Flags, Value = Value.Copy() };
}

public sealed class AinbInput
{
    public string Name { get; set; } = "";
    public short Node { get; set; }
    public short Param { get; set; }
    public uint Flags { get; set; }
    public string? Class { get; set; }
    public AinbValue Value { get; set; } = new();

    public AinbInput Copy() => new() { Name = Name, Node = Node, Param = Param, Flags = Flags, Class = Class, Value = Value.Copy() };
}

public sealed class AinbOutput
{
    public string Name { get; set; } = "";
    public uint High { get; set; }
    public string? Class { get; set; }

    public AinbOutput Copy() => new() { Name = Name, High = High, Class = Class };
}

public sealed class AinbLink
{
    public int Kind { get; set; }
    public int To { get; set; }
    public string? Label { get; set; }
    public List<uint> Rest { get; set; } = new();

    public AinbLink Copy() => new() { Kind = Kind, To = To, Label = Label, Rest = Rest.ToList() };
}

public sealed class AinbNode
{
    public ushort Type { get; set; }
    public string Name { get; set; } = "";
    public uint? Hash { get; set; }
    public byte Flags { get; set; }
    public byte Pad { get; set; }
    public uint X10 { get; set; }
    public ushort Multi { get; set; }
    public ushort X1e { get; set; }
    public ushort X28 { get; set; }
    public ushort X2a { get; set; }
    public ushort ExbCount { get; set; }
    public ushort ExbSize { get; set; }
    public List<uint> Preconditions { get; set; } = new();
    public int? PreconditionAt { get; set; }
    public byte[]? Guid { get; set; }
    public Dictionary<AinbKind, List<AinbImmediate>> Immediates { get; } = new();
    public Dictionary<AinbKind, List<AinbInput>> Inputs { get; } = new();
    public Dictionary<AinbKind, List<AinbOutput>> Outputs { get; } = new();
    public List<AinbLink> Links { get; } = new();

    public bool IsQuery => (Flags & 1) != 0;
    public bool IsModule => (Flags & 2) != 0;

    public AinbNode Copy()
    {
        var copy = new AinbNode
        {
            Type = Type, Name = Name, Flags = Flags, Pad = Pad, X10 = X10, Multi = Multi, X1e = X1e, X28 = X28, X2a = X2a,
            ExbCount = ExbCount, ExbSize = ExbSize, Preconditions = Preconditions.ToList()
        };
        foreach (var (kind, rows) in Immediates)
            copy.Immediates[kind] = rows.Select(r => r.Copy()).ToList();
        foreach (var (kind, rows) in Inputs)
            copy.Inputs[kind] = rows.Select(r => r.Copy()).ToList();
        foreach (var (kind, rows) in Outputs)
            copy.Outputs[kind] = rows.Select(r => r.Copy()).ToList();
        copy.Links.AddRange(Links.Select(l => l.Copy()));
        return copy;
    }

    public IEnumerable<AinbInput> AllInputs => Inputs.Values.SelectMany(r => r);

    public IEnumerable<AinbImmediate> AllImmediates => Immediates.Values.SelectMany(r => r);
}

public sealed class AinbCommand
{
    public string Name { get; set; } = "";
    public byte[] Guid { get; set; } = new byte[16];
    public short Root { get; set; }
    public short Second { get; set; }
}

public sealed class AinbTransition
{
    public uint Word { get; set; }
    public string? Command { get; set; }
}

public sealed class AinbModule
{
    public string Path { get; set; } = "";
    public string Category { get; set; } = "";
    public uint Count { get; set; }
}

public sealed class AinbGraph
{
    public uint Version { get; set; }
    public string Filename { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public uint Category { get; set; }
    public uint Outputs { get; set; }
    public List<AinbCommand> Commands { get; } = new();
    public byte[] Blackboard { get; set; } = Array.Empty<byte>();
    public List<(short A, short B, uint C)> Multi { get; } = new();
    public List<AinbTransition> Transitions { get; } = new();
    public byte[]? Expressions { get; set; }
    public List<AinbModule> Modules { get; } = new();
    public byte[] BlackboardId { get; set; } = Array.Empty<byte>();
    public byte[] Replacement { get; set; } = Array.Empty<byte>();
    public List<string> Strings { get; } = new();
    public List<AinbNode> Nodes { get; } = new();

    public int Add(AinbNode node)
    {
        Nodes.Add(node);
        return Nodes.Count - 1;
    }

    public int Transition(string? command)
    {
        Transitions.Add(new AinbTransition { Word = command is null ? 0x80000001u : 0x80000000u, Command = command });
        return Transitions.Count - 1;
    }

    public int QueryIndex(int node)
    {
        var count = 0;
        for (var i = 0; i < node; i++)
            if (Nodes[i].IsQuery)
                count++;
        return Nodes[node].IsQuery ? count : -1;
    }
}

public static class Ainb
{
    public const int NoNode = 0x7FFF;
    public const int LinkInput = 0, LinkChild = 2, LinkTransition = 3, LinkStringInput = 4, LinkIntInput = 5;
    const int KindCount = 6;
    const int LinkKinds = 10;
    static readonly AinbKind[] Kinds = { AinbKind.Int, AinbKind.Bool, AinbKind.Float, AinbKind.String, AinbKind.Vec3f, AinbKind.Ptr };
    static readonly HashSet<ushort> KnownTypes = new() { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 100, 101, 102, 103, 104, 105, 200, 201, 202, 203, 204, 205, 300, 400, 500 };

    static int ImmSize(AinbKind kind) => kind == AinbKind.Vec3f ? 20 : 12;
    static int InSize(AinbKind kind) => kind switch { AinbKind.Vec3f => 24, AinbKind.Ptr => 20, _ => 16 };
    static int OutSize(AinbKind kind) => kind == AinbKind.Ptr ? 8 : 4;

    public static AinbGraph Read(byte[] data) => new Reader(data).Read();

    sealed class Reader
    {
        readonly byte[] _d;
        readonly uint[] _h = new uint[28];
        readonly int _pool;
        readonly Dictionary<string, int> _first = new(StringComparer.Ordinal);

        const int Version = 0, FileName = 1, NCommands = 2, NNodes = 3, NAttachments = 5, NOutputs = 6, Blackboard = 7, StringPool = 8,
            Resolve = 9, Immediates = 10, Resident = 11, Io = 12, MultiTable = 13, Attachments = 14, AttachmentIndex = 15, ExpressionsAt = 16,
            ReplacementAt = 17, Queries = 18, TransitionsAt = 19, X54 = 20, X58 = 21, ModulesAt = 22, CategoryNameAt = 23, CategoryAt = 24,
            Actions = 25, X6c = 26, BlackboardIdAt = 27;

        public Reader(byte[] data)
        {
            if (data.Length < 0x74 || Encoding.ASCII.GetString(data, 0, 4) != "AIB ")
                throw new InvalidDataException("not an AINB file");
            _d = data;
            for (var i = 0; i < 28; i++)
                _h[i] = U32(4 + i * 4);
            _pool = (int)_h[StringPool];
            if (_d[^1] != 0)
                throw new AinbUnsupported("the string pool does not end with a terminator");
            var at = 0;
            foreach (var s in PoolStrings())
            {
                _first.TryAdd(s, at);
                at += Encoding.UTF8.GetByteCount(s) + 1;
            }
        }

        public List<string> PoolStrings()
        {
            var list = new List<string>();
            var at = _pool;
            while (at < _d.Length)
            {
                var end = Array.IndexOf(_d, (byte)0, at);
                list.Add(Encoding.UTF8.GetString(_d, at, end - at));
                at = end + 1;
            }
            return list;
        }

        uint U32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan(at));
        ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(at));
        short S16(int at) => BinaryPrimitives.ReadInt16LittleEndian(_d.AsSpan(at));

        string S(uint offset)
        {
            var from = _pool + (int)offset;
            var end = Array.IndexOf(_d, (byte)0, from);
            if (end < 0)
                throw new AinbUnsupported($"string reference {offset:x} runs off the pool");
            var text = Encoding.UTF8.GetString(_d, from, end - from);
            if (!_first.TryGetValue(text, out var first) || first != offset)
                throw new AinbUnsupported($"string reference {offset:x} is not its string's first entry");
            return text;
        }

        AinbValue Value(AinbKind kind, int at) => kind switch
        {
            AinbKind.String => new AinbValue { Text = S(U32(at)) },
            AinbKind.Vec3f => new AinbValue { Vector = _d.AsSpan(at, 12).ToArray() },
            _ => new AinbValue { Raw = U32(at) }
        };

        byte[] Slice(uint from, uint to) => _d.AsSpan((int)from, (int)(to - from)).ToArray();

        public AinbGraph Read()
        {
            if (_h[NAttachments] != 0 || _h[X54] != 0 || _h[X58] != 0)
                throw new AinbUnsupported("header carries attachments or unknown counts");
            if (!(_h[Attachments] == _h[AttachmentIndex] && _h[AttachmentIndex] == _h[Immediates]))
                throw new AinbUnsupported("attachments");
            if (_h[Resident] != _h[TransitionsAt])
                throw new AinbUnsupported("resident updates");
            foreach (var (from, to) in new[] { (Actions, BlackboardIdAt), (X6c, Resolve), (Resolve, StringPool) })
                if (_h[to] - _h[from] != 4 || U32((int)_h[from]) != 0)
                    throw new AinbUnsupported("actions or enum resolves");
            var g = new AinbGraph
            {
                Version = _h[Version], Filename = S(_h[FileName]), CategoryName = S(_h[CategoryNameAt]), Category = _h[CategoryAt],
                Outputs = _h[NOutputs]
            };
            var o = 0x74;
            for (var i = 0; i < _h[NCommands]; i++)
            {
                g.Commands.Add(new AinbCommand { Name = S(U32(o)), Guid = _d.AsSpan(o + 4, 16).ToArray(), Root = S16(o + 20), Second = S16(o + 22) });
                o += 24;
            }
            var immStarts = new int[KindCount];
            for (var k = 0; k < KindCount; k++)
                immStarts[k] = (int)U32((int)_h[Immediates] + 4 * k);
            var immEnds = immStarts.Skip(1).Append((int)_h[Io]).ToArray();
            var ioStarts = new int[12];
            for (var k = 0; k < 12; k++)
                ioStarts[k] = (int)U32((int)_h[Io] + 4 * k);
            var queriesEnd = _h[ExpressionsAt] != 0 ? _h[ExpressionsAt] : _h[ModulesAt];
            var queries = new List<uint>();
            for (var x = _h[Queries]; x < queriesEnd; x += 4)
                queries.Add(U32((int)x));
            var bodies = new List<int>();
            for (var i = 0; i < _h[NNodes]; i++)
            {
                var e = o + i * 0x3C;
                var index = U16(e + 2);
                if (index != i || U16(e + 4) != 0 || U32(e + 0x20) != 0)
                    throw new AinbUnsupported($"node {i}'s index or attachments");
                var n = new AinbNode
                {
                    Type = U16(e), Flags = _d[e + 6], Pad = _d[e + 7], Name = S(U32(e + 8)), Hash = U32(e + 12), X10 = U32(e + 16),
                    ExbCount = U16(e + 0x18), ExbSize = U16(e + 0x1A), Multi = U16(e + 0x1C), X1e = U16(e + 0x1E),
                    X28 = U16(e + 0x28), X2a = U16(e + 0x2A), Guid = _d.AsSpan(e + 0x2C, 16).ToArray()
                };
                var preAt = U16(e + 0x24);
                var preCount = U16(e + 0x26);
                if (preCount > 0)
                {
                    n.Preconditions = queries.Skip(preAt).Take(preCount).ToList();
                    n.PreconditionAt = preAt;
                }
                else if (preAt != 0)
                    throw new AinbUnsupported($"node {i} places no preconditions at {preAt}");
                bodies.Add((int)U32(e + 20));
                g.Nodes.Add(n);
            }
            var nodesEnd = o + (int)_h[NNodes] * 0x3C;
            if (_h[Blackboard] != nodesEnd)
                throw new AinbUnsupported("the blackboard does not follow the nodes");
            var firstBody = bodies.Count > 0 ? bodies[0] : (int)_h[Attachments];
            g.Blackboard = Slice(_h[Blackboard], (uint)firstBody);
            var at = firstBody;
            for (var i = 0; i < g.Nodes.Count; i++)
            {
                var end = i + 1 < bodies.Count ? bodies[i + 1] : (int)_h[Attachments];
                if (bodies[i] != at)
                    throw new AinbUnsupported("node bodies are not contiguous");
                Body(g.Nodes[i], bodies[i], end, immStarts, immEnds, ioStarts);
                at = end;
            }
            if ((_h[Resident] - _h[MultiTable]) % 8 != 0)
                throw new AinbUnsupported("a multi table does not divide into rows");
            for (var x = _h[MultiTable]; x < _h[Resident]; x += 8)
                g.Multi.Add((S16((int)x), S16((int)x + 2), U32((int)x + 4)));
            ReadTransitions(g, _h[TransitionsAt], _h[Queries]);
            g.Expressions = _h[ExpressionsAt] != 0 ? Slice(_h[ExpressionsAt], _h[ModulesAt]) : null;
            var count = U32((int)_h[ModulesAt]);
            for (var k = 0; k < count; k++)
            {
                var m = (int)_h[ModulesAt] + 4 + 12 * k;
                g.Modules.Add(new AinbModule { Path = S(U32(m)), Category = S(U32(m + 4)), Count = U32(m + 8) });
            }
            if (_h[ModulesAt] + 4 + 12 * count != _h[Actions])
                throw new AinbUnsupported("modules");
            g.BlackboardId = Slice(_h[BlackboardIdAt], _h[ReplacementAt]);
            g.Replacement = Slice(_h[ReplacementAt], _h[X6c]);
            g.Strings.AddRange(PoolStrings());
            var placed = new bool[queries.Count];
            foreach (var n in g.Nodes)
                if (n.PreconditionAt is { } p)
                    for (var k = p; k < p + n.Preconditions.Count; k++)
                        placed[k] = true;
            if (placed.Any(x => !x))
                throw new AinbUnsupported("a precondition entry belongs to no node");
            return g;
        }

        void Body(AinbNode n, int body, int end, int[] immStarts, int[] immEnds, int[] ioStarts)
        {
            for (var k = 0; k < KindCount; k++)
            {
                var kind = Kinds[k];
                var b = (int)U32(body + 8 * k);
                var count = (int)U32(body + 8 * k + 4);
                if (count > 0)
                {
                    var size = ImmSize(kind);
                    var rows = new List<AinbImmediate>();
                    for (var x = immStarts[k] + b * size; x < immStarts[k] + (b + count) * size; x += size)
                    {
                        var value = kind == AinbKind.Ptr ? new AinbValue { Text = S(U32(x + 8)) } : Value(kind, x + 8);
                        rows.Add(new AinbImmediate { Name = S(U32(x)), Flags = U32(x + 4), Value = value });
                    }
                    if (immStarts[k] + (b + count) * size > immEnds[k])
                        throw new AinbUnsupported("an immediate range runs past its table");
                    n.Immediates[kind] = rows;
                }
                var row = body + 0x30 + 16 * k;
                var ib = (int)U32(row);
                var ic = (int)U32(row + 4);
                var ob = (int)U32(row + 8);
                var oc = (int)U32(row + 12);
                if (ic > 0)
                {
                    var size = InSize(kind);
                    var rows = new List<AinbInput>();
                    for (var x = ioStarts[2 * k] + ib * size; x < ioStarts[2 * k] + (ib + ic) * size; x += size)
                    {
                        if (kind == AinbKind.Ptr)
                            rows.Add(new AinbInput { Name = S(U32(x)), Class = S(U32(x + 4)), Node = S16(x + 8), Param = S16(x + 10), Flags = U32(x + 12), Value = new AinbValue { Raw = U32(x + 16) } });
                        else
                            rows.Add(new AinbInput { Name = S(U32(x)), Node = S16(x + 4), Param = S16(x + 6), Flags = U32(x + 8), Value = Value(kind, x + 12) });
                    }
                    n.Inputs[kind] = rows;
                }
                if (oc > 0)
                {
                    var size = OutSize(kind);
                    var rows = new List<AinbOutput>();
                    for (var x = ioStarts[2 * k + 1] + ob * size; x < ioStarts[2 * k + 1] + (ob + oc) * size; x += size)
                    {
                        var name = U32(x);
                        if ((name & 0x7FFFFFFF) != (name & 0x3FFFFFFF))
                            throw new AinbUnsupported("an output name carries bit 30");
                        rows.Add(new AinbOutput { Name = S(name & 0x3FFFFFFF), High = name >> 31, Class = kind == AinbKind.Ptr ? S(U32(x + 4)) : null });
                    }
                    n.Outputs[kind] = rows;
                }
            }
            var lo = body + 0x90;
            var counts = new (int Count, int Index)[LinkKinds];
            var total = 0;
            for (var t = 0; t < LinkKinds; t++)
            {
                counts[t] = (_d[lo + 2 * t], _d[lo + 2 * t + 1]);
                total += counts[t].Count;
            }
            var offsets = new int[total];
            for (var i = 0; i < total; i++)
                offsets[i] = (int)U32(lo + 20 + 4 * i);
            var first = total > 0 ? offsets[0] : end;
            if (first != lo + 20 + 4 * total)
                throw new AinbUnsupported("links do not follow their offsets");
            var running = 0;
            for (var t = 0; t < LinkKinds; t++)
            {
                if (counts[t].Index != running)
                    throw new AinbUnsupported("link counts are not running");
                running += counts[t].Count;
            }
            var k2 = 0;
            for (var t = 0; t < LinkKinds; t++)
                for (var c = 0; c < counts[t].Count; c++)
                {
                    var a = offsets[k2];
                    var bnd = k2 + 1 < total ? offsets[k2 + 1] : end;
                    k2++;
                    if (bnd <= a || (bnd - a) % 4 != 0 || bnd - a < 4)
                        throw new AinbUnsupported("a link is not whole words or out of order");
                    var words = new List<uint>();
                    for (var x = a; x < bnd; x += 4)
                        words.Add(U32(x));
                    var link = new AinbLink { Kind = t, To = unchecked((int)words[0]) };
                    var rest = words.Skip(1).ToList();
                    if (t == LinkChild && rest.Count > 0)
                    {
                        link.Label = S(rest[0]);
                        rest = rest.Skip(1).ToList();
                    }
                    link.Rest = rest;
                    n.Links.Add(link);
                }
        }

        void ReadTransitions(AinbGraph g, uint start, uint end)
        {
            if (start == end)
                return;
            var first = U32((int)start);
            var at = first;
            for (var k = 0; k < (first - start) / 4; k++)
            {
                var e = U32((int)start + 4 * k);
                if (e != at)
                    throw new AinbUnsupported("transitions are not contiguous");
                var w = U32((int)e);
                if ((w & 0xFF) == 0)
                {
                    g.Transitions.Add(new AinbTransition { Word = w, Command = S(U32((int)e + 4)) });
                    at = e + 8;
                }
                else
                {
                    g.Transitions.Add(new AinbTransition { Word = w });
                    at = e + 4;
                }
            }
            if (at != end)
                throw new AinbUnsupported("transitions leave trailing bytes");
        }
    }

    sealed class Pool
    {
        readonly MemoryStream _buf = new();
        readonly Dictionary<string, uint> _at = new(StringComparer.Ordinal);

        public Pool(IEnumerable<string> strings)
        {
            foreach (var s in strings)
            {
                var raw = Encoding.UTF8.GetBytes(s);
                _at.TryAdd(s, (uint)_buf.Length);
                _buf.Write(raw);
                _buf.WriteByte(0);
            }
        }

        public uint this[string s]
        {
            get
            {
                if (_at.TryGetValue(s, out var at))
                    return at;
                at = (uint)_buf.Length;
                _at[s] = at;
                _buf.Write(Encoding.UTF8.GetBytes(s));
                _buf.WriteByte(0);
                return at;
            }
        }

        public byte[] Bytes => _buf.ToArray();
    }

    sealed class Out
    {
        readonly List<byte> _b = new();
        public int Length => _b.Count;
        public void U32(uint v) { Span<byte> s = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(s, v); _b.AddRange(s.ToArray()); }
        public void S16(short v) { Span<byte> s = stackalloc byte[2]; BinaryPrimitives.WriteInt16LittleEndian(s, v); _b.AddRange(s.ToArray()); }
        public void U8(byte v) => _b.Add(v);
        public void Bytes(byte[] v) => _b.AddRange(v);
        public void Zeros(int n) => _b.AddRange(new byte[n]);
        public void Append(Out other) => _b.AddRange(other._b);
        public void Put32(int at, uint v) { var s = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(s, v); for (var i = 0; i < 4; i++) _b[at + i] = s[i]; }
        public void Put16(int at, ushort v) { _b[at] = (byte)v; _b[at + 1] = (byte)(v >> 8); }
        public void Put(int at, byte[] v) { for (var i = 0; i < v.Length; i++) _b[at + i] = v[i]; }
        public byte[] ToArray() => _b.ToArray();
    }

    static void Value(Out o, AinbKind kind, AinbValue v, Pool pool)
    {
        switch (kind)
        {
            case AinbKind.String:
                o.U32(pool[v.Text ?? ""]);
                break;
            case AinbKind.Vec3f:
                o.Bytes(v.Vector ?? new byte[12]);
                break;
            default:
                o.U32(v.Raw);
                break;
        }
    }

    public static void Validate(AinbGraph g)
    {
        var count = g.Nodes.Count;
        var queries = g.Nodes.Count(n => n.IsQuery);
        foreach (var c in g.Commands)
            if (c.Root < 0 || c.Root >= count || c.Second >= count)
                throw new InvalidDataException($"command '{c.Name}' roots outside the graph");
        var listed = g.Modules.Select(m => m.Path.EndsWith(".ainb", StringComparison.Ordinal) ? m.Path[..^5] : m.Path).ToHashSet(StringComparer.Ordinal);
        var used = g.Nodes.Where(n => n.IsModule).Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        if (!used.SetEquals(listed))
            throw new InvalidDataException("modules listed and module nodes differ: " + string.Join(", ", used.Except(listed).Concat(listed.Except(used))));
        for (var i = 0; i < count; i++)
        {
            var n = g.Nodes[i];
            if (!KnownTypes.Contains(n.Type))
                throw new InvalidDataException($"node [{i}] '{n.Name}' has an unknown type");
            foreach (var input in n.AllInputs)
                if (input.Node >= count)
                    throw new InvalidDataException($"node [{i}] '{n.Name}' input '{input.Name}' reads node {input.Node}, past the graph");
            foreach (var link in n.Links)
            {
                if (link.Kind < 0 || link.Kind >= LinkKinds)
                    throw new InvalidDataException($"node [{i}] '{n.Name}' has a link of unknown kind");
                if (!(link.To >= -1 && link.To < count || link.To == NoNode))
                    throw new InvalidDataException($"node [{i}] '{n.Name}' links to node {link.To}, past the graph");
                if (link.Kind == LinkTransition && (link.Rest.Count == 0 || link.Rest[0] >= g.Transitions.Count))
                    throw new InvalidDataException($"node [{i}] '{n.Name}' names a transition the graph does not have");
            }
            foreach (var q in n.Preconditions)
                if (q >= queries)
                    throw new InvalidDataException($"node [{i}] '{n.Name}' has precondition {q}, past the graph's {queries} queries");
        }
    }

    public static byte[] Write(AinbGraph g)
    {
        Validate(g);
        var pool = new Pool(g.Strings);
        var nodes = g.Nodes;
        var o = new Out();
        o.Zeros(0x74);
        foreach (var c in g.Commands)
        {
            o.U32(pool[c.Name]);
            o.Bytes(c.Guid);
            o.S16(c.Root);
            o.S16(c.Second);
        }
        var nodesAt = o.Length;
        o.Zeros(0x3C * nodes.Count);
        var blackboard = o.Length;
        o.Bytes(g.Blackboard);
        var imm = Kinds.ToDictionary(k => k, _ => new Out());
        var ins = Kinds.ToDictionary(k => k, _ => new Out());
        var outs = Kinds.ToDictionary(k => k, _ => new Out());
        var queries = new List<uint?>();
        foreach (var n in nodes)
        {
            if (n.Preconditions.Count == 0 || n.PreconditionAt is not { } at)
                continue;
            while (queries.Count < at + n.Preconditions.Count)
                queries.Add(null);
            for (var k = 0; k < n.Preconditions.Count; k++)
            {
                if (queries[at + k] is { } existing && existing != n.Preconditions[k])
                    throw new InvalidDataException($"preconditions overlap at {at + k}");
                queries[at + k] = n.Preconditions[k];
            }
        }
        if (queries.Any(q => q is null))
            throw new InvalidDataException("a precondition entry belongs to no node");
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var body = o.Length;
            var head = new Out();
            foreach (var kind in Kinds)
            {
                var rows = n.Immediates.GetValueOrDefault(kind) ?? new List<AinbImmediate>();
                head.U32((uint)(imm[kind].Length / ImmSize(kind)));
                head.U32((uint)rows.Count);
                foreach (var r in rows)
                {
                    imm[kind].U32(pool[r.Name]);
                    imm[kind].U32(r.Flags);
                    if (kind == AinbKind.Ptr)
                        imm[kind].U32(pool[r.Value.Text ?? ""]);
                    else
                        Value(imm[kind], kind, r.Value, pool);
                }
            }
            foreach (var kind in Kinds)
            {
                var rows = n.Inputs.GetValueOrDefault(kind) ?? new List<AinbInput>();
                head.U32((uint)(ins[kind].Length / InSize(kind)));
                head.U32((uint)rows.Count);
                foreach (var r in rows)
                {
                    if (kind == AinbKind.Ptr)
                    {
                        ins[kind].U32(pool[r.Name]);
                        ins[kind].U32(pool[r.Class ?? ""]);
                        ins[kind].S16(r.Node);
                        ins[kind].S16(r.Param);
                        ins[kind].U32(r.Flags);
                        ins[kind].U32(r.Value.Raw);
                    }
                    else
                    {
                        ins[kind].U32(pool[r.Name]);
                        ins[kind].S16(r.Node);
                        ins[kind].S16(r.Param);
                        ins[kind].U32(r.Flags);
                        Value(ins[kind], kind, r.Value, pool);
                    }
                }
                var orows = n.Outputs.GetValueOrDefault(kind) ?? new List<AinbOutput>();
                head.U32((uint)(outs[kind].Length / OutSize(kind)));
                head.U32((uint)orows.Count);
                foreach (var r in orows)
                {
                    outs[kind].U32(pool[r.Name] | r.High << 31);
                    if (kind == AinbKind.Ptr)
                        outs[kind].U32(pool[r.Class ?? ""]);
                }
            }
            var links = Enumerable.Range(0, LinkKinds).Select(_ => new List<List<uint>>()).ToArray();
            foreach (var link in n.Links)
            {
                var words = new List<uint> { unchecked((uint)link.To) };
                if (link.Label is not null)
                    words.Add(pool[link.Label]);
                words.AddRange(link.Rest);
                links[link.Kind].Add(words);
            }
            var index = 0;
            for (var t = 0; t < LinkKinds; t++)
            {
                head.U8((byte)links[t].Count);
                head.U8((byte)index);
                index += links[t].Count;
            }
            var entriesAt = body + head.Length + 4 * index;
            var offsets = new Out();
            var entries = new Out();
            for (var t = 0; t < LinkKinds; t++)
                foreach (var words in links[t])
                {
                    offsets.U32((uint)(entriesAt + entries.Length));
                    foreach (var w in words)
                        entries.U32(w);
                }
            o.Append(head);
            o.Append(offsets);
            o.Append(entries);
            var pre = n.Preconditions;
            var preAt = 0;
            if (pre.Count > 0)
            {
                if (n.PreconditionAt is { } at)
                    preAt = at;
                else
                {
                    preAt = queries.Count;
                    queries.AddRange(pre.Select(q => (uint?)q));
                }
            }
            var e = nodesAt + 0x3C * i;
            var hash = n.Hash ?? (n.Name.Length > 0 ? Murmur3.Hash(n.Name) : 0);
            var guid = n.Guid ?? NewGuid($"{g.Filename}/{i}/{n.Name}");
            o.Put16(e, n.Type);
            o.Put16(e + 2, (ushort)i);
            o.Put16(e + 4, 0);
            o.Put(e + 6, new[] { n.Flags, n.Pad });
            o.Put32(e + 8, pool[n.Name]);
            o.Put32(e + 12, hash);
            o.Put32(e + 16, n.X10);
            o.Put32(e + 20, (uint)body);
            o.Put16(e + 0x18, n.ExbCount);
            o.Put16(e + 0x1A, n.ExbSize);
            o.Put16(e + 0x1C, n.Multi);
            o.Put16(e + 0x1E, n.X1e);
            o.Put32(e + 0x20, 0);
            o.Put16(e + 0x24, (ushort)preAt);
            o.Put16(e + 0x26, (ushort)pre.Count);
            o.Put16(e + 0x28, n.X28);
            o.Put16(e + 0x2A, n.X2a);
            o.Put(e + 0x2C, guid);
        }
        var attachments = o.Length;
        var immediates = o.Length;
        var start = immediates + 24;
        foreach (var kind in Kinds)
        {
            o.U32((uint)start);
            start += imm[kind].Length;
        }
        foreach (var kind in Kinds)
            o.Append(imm[kind]);
        var io = o.Length;
        start = io + 48;
        foreach (var kind in Kinds)
        {
            o.U32((uint)start);
            start += ins[kind].Length;
            o.U32((uint)start);
            start += outs[kind].Length;
        }
        foreach (var kind in Kinds)
        {
            o.Append(ins[kind]);
            o.Append(outs[kind]);
        }
        var multi = o.Length;
        foreach (var (a, b, c) in g.Multi)
        {
            o.S16(a);
            o.S16(b);
            o.U32(c);
        }
        var transitions = o.Length;
        var tableAt = transitions + 4 * g.Transitions.Count;
        var tentries = new Out();
        foreach (var t in g.Transitions)
        {
            o.U32((uint)(tableAt + tentries.Length));
            tentries.U32(t.Word);
            if ((t.Word & 0xFF) == 0)
                tentries.U32(pool[t.Command ?? ""]);
        }
        o.Append(tentries);
        var queriesAt = o.Length;
        foreach (var q in queries)
            o.U32(q!.Value);
        var expressions = 0;
        if (g.Expressions is not null)
        {
            expressions = o.Length;
            o.Bytes(g.Expressions);
        }
        var modules = o.Length;
        o.U32((uint)g.Modules.Count);
        foreach (var m in g.Modules)
        {
            o.U32(pool[m.Path]);
            o.U32(pool[m.Category]);
            o.U32(m.Count);
        }
        var actions = o.Length;
        o.Zeros(4);
        var blackboardId = o.Length;
        o.Bytes(g.BlackboardId);
        var replacement = o.Length;
        var table = g.Replacement.ToArray();
        if (table.Length >= 8 && BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(2)) is var replaced and > 0)
            BinaryPrimitives.WriteInt16LittleEndian(table.AsSpan(4), (short)(nodes.Count - replaced));
        o.Bytes(table);
        var x6c = o.Length;
        o.Zeros(4);
        var resolve = o.Length;
        o.Zeros(4);
        var filename = pool[g.Filename];
        var categoryName = pool[g.CategoryName];
        var strings = o.Length;
        o.Bytes(pool.Bytes);
        var header = new uint[]
        {
            g.Version, filename, (uint)g.Commands.Count, (uint)nodes.Count, (uint)nodes.Count(n => n.IsQuery), 0, g.Outputs,
            (uint)blackboard, (uint)strings, (uint)resolve, (uint)immediates, (uint)transitions, (uint)io, (uint)multi,
            (uint)attachments, (uint)attachments, (uint)expressions, (uint)replacement, (uint)queriesAt, (uint)transitions, 0, 0,
            (uint)modules, categoryName, g.Category, (uint)actions, (uint)x6c, (uint)blackboardId
        };
        o.Put(0, Encoding.ASCII.GetBytes("AIB "));
        for (var i = 0; i < header.Length; i++)
            o.Put32(4 + 4 * i, header[i]);
        return o.ToArray();
    }

    static byte[] NewGuid(string name)
    {
        var space = new byte[] { 0x6b, 0xa7, 0xb8, 0x11, 0x9d, 0xad, 0x11, 0xd1, 0x80, 0xb4, 0x00, 0xc0, 0x4f, 0xd4, 0x30, 0xc8 };
        var hash = SHA1.HashData(space.Concat(Encoding.UTF8.GetBytes(name)).ToArray());
        var guid = hash.AsSpan(0, 16).ToArray();
        guid[6] = (byte)((guid[6] & 0x0F) | 0x50);
        guid[8] = (byte)((guid[8] & 0x3F) | 0x80);
        return guid;
    }

    public static int FirstDifference(byte[] a, byte[] b)
    {
        var n = Math.Min(a.Length, b.Length);
        for (var i = 0; i < n; i++)
            if (a[i] != b[i])
                return i;
        return a.Length == b.Length ? -1 : n;
    }
}
