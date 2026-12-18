using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace OcarinaNotes;

public sealed class BuilLayout
{
    const int Tables = 0x118;
    const int NameAt = 0x110;
    public const int PaneSize = 0x44;
    const ulong K0 = 0xC3A5C85C97CB3127, K1 = 0xB492B66FBE98F273, K2 = 0x9AE16A3B2F90404F;

    readonly List<byte> _data;
    readonly List<byte> _pool;
    readonly Dictionary<int, (bool Pool, long Value)> _slots = new();
    readonly int _d0;
    readonly int _defaultHeader;
    readonly int _poolHeader;

    public BuilLayout(byte[] data)
    {
        if (data.Length < 0x20 || Encoding.ASCII.GetString(data, 0, 4) != "BFFH")
            throw new BuilUnsupported("not a BFFH layout");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) != data.Length)
            throw new BuilUnsupported("the size field is not the file's size");
        var at = (int)BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(0x10));
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x18));
        var sections = new Dictionary<string, (int Header, int Offset, int Size)>(StringComparer.Ordinal);
        for (var i = 0; i < count; i++)
        {
            var o = at + 0x28 * i;
            if (Encoding.ASCII.GetString(data, o, 4) != "BFSI")
                throw new BuilUnsupported("a section header is not BFSI");
            var off = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o + 4));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(o + 8));
            var end = Array.IndexOf(data, (byte)0, o + 0x18);
            sections[Encoding.ASCII.GetString(data, o + 0x18, end - o - 0x18)] = (o, off, size);
        }
        if (sections.Count != 2 || !sections.ContainsKey("Default") || !sections.ContainsKey("StringPool"))
            throw new BuilUnsupported($"sections {string.Join(", ", sections.Keys.Order(StringComparer.Ordinal))}");
        var (dh, d0, dsize) = sections["Default"];
        var (ph, p0, psize) = sections["StringPool"];
        if (d0 + dsize != p0 || p0 + psize != data.Length || d0 % 8 != 0)
            throw new BuilUnsupported("the sections do not follow each other");
        _d0 = d0;
        _defaultHeader = dh;
        _poolHeader = ph;
        _data = new List<byte>(data[..p0]);
        _pool = new List<byte>(data[p0..]);
        for (var o = d0; o + 8 <= p0; o += 8)
        {
            var v = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(o));
            if (v >= (ulong)p0 && v < (ulong)data.Length && (v == (ulong)p0 || data[v - 1] == 0))
                _slots[o] = (true, (long)v - p0);
            else if (v >= (ulong)d0 && v < (ulong)p0)
                _slots[o] = (false, (long)v);
        }
    }

    Span<byte> Data => CollectionsMarshal.AsSpan(_data);

    public int Length => _data.Count;

    public uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(Data[o..]);

    public float F32(int o) => BinaryPrimitives.ReadSingleLittleEndian(Data[o..]);

    void PutU32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Data[o..], v);

    void PutF32(int o, float v) => BinaryPrimitives.WriteSingleLittleEndian(Data[o..], v);

    string Text(long rel)
    {
        var pool = CollectionsMarshal.AsSpan(_pool);
        var end = pool[(int)rel..].IndexOf((byte)0);
        return Encoding.UTF8.GetString(pool.Slice((int)rel, end));
    }

    public string? StringAt(int o) => _slots.TryGetValue(o, out var t) && t.Pool ? Text(t.Value) : null;

    public int? DataAt(int o) => _slots.TryGetValue(o, out var t) && !t.Pool ? (int)t.Value : null;

    (int At, int? Names, int? Elems, int? Hashes, int Count) Table(int i)
    {
        var o = Tables + 32 * i;
        return (o, DataAt(o), DataAt(o + 8), DataAt(o + 16), (int)U32(o + 24));
    }

    public List<string> Names(int i)
    {
        var t = Table(i);
        return t.Names is { } n ? Enumerable.Range(0, t.Count).Select(k => StringAt(n + 8 * k) ?? throw new BuilUnsupported($"table {i}: a name is not a string")).ToList() : new();
    }

    public List<int> Elems(int i)
    {
        var t = Table(i);
        return t.Elems is { } e ? Enumerable.Range(0, t.Count).Select(k => DataAt(e + 8 * k) ?? throw new BuilUnsupported($"table {i}: an element is not a pointer")).ToList() : new();
    }

    List<ulong> Hashes(int i)
    {
        var t = Table(i);
        if (t.Hashes is not { } h || t.Names is null)
            return new();
        return Enumerable.Range(0, t.Count).Select(k => BinaryPrimitives.ReadUInt64LittleEndian(Data[(h + 8 * k)..])).ToList();
    }

    public string? Name => StringAt(NameAt);

    List<int> Targets() => _slots.Values.Where(t => !t.Pool).Select(t => (int)t.Value).Append(_data.Count).Distinct().Order().ToList();

    static (int, int) Block(int start, List<int> targets)
    {
        var i = targets.BinarySearch(start);
        i = i < 0 ? ~i : i + 1;
        return (start, i < targets.Count ? targets[i] : int.MaxValue);
    }

    SortedDictionary<int, (int A, int B)> Reach(int start)
    {
        var targets = Targets();
        var seen = new SortedDictionary<int, (int, int)>();
        var todo = new Stack<int>();
        Walk(start);
        return seen;

        void Walk(int at)
        {
            if (seen.ContainsKey(at))
                return;
            var (a, b) = Block(at, targets);
            if (b == int.MaxValue)
                b = _data.Count;
            seen[at] = (a, b);
            for (var o = (a + 7) & ~7; o < b; o += 8)
                if (_slots.TryGetValue(o, out var t) && !t.Pool)
                    Walk((int)t.Value);
        }
    }

    List<(int Offset, string Text)> StringsFrom(int start)
    {
        var found = new List<(int, string)>();
        foreach (var (a, b) in Reach(start).Values.OrderBy(v => v.A).ThenBy(v => v.B))
            for (var o = (a + 7) & ~7; o < b; o += 8)
                if (_slots.TryGetValue(o, out var t) && t.Pool)
                    found.Add((o, Text(t.Value)));
        return found;
    }

    public int AddBlock(ReadOnlySpan<byte> raw, IEnumerable<KeyValuePair<int, (bool, long)>>? slots = null)
    {
        while (_data.Count % 8 != 0)
            _data.Add(0);
        var at = _data.Count;
        _data.AddRange(raw.ToArray());
        while (_data.Count % 8 != 0)
            _data.Add(0);
        foreach (var (rel, target) in slots ?? Enumerable.Empty<KeyValuePair<int, (bool, long)>>())
            _slots[at + rel] = target;
        return at;
    }

    public (bool, long) AddString(string s)
    {
        var key = Encoding.UTF8.GetBytes(s + "\0");
        var pool = CollectionsMarshal.AsSpan(_pool);
        var i = pool.IndexOf(key);
        while (i > 0 && pool[i - 1] != 0)
        {
            var next = pool[(i + 1)..].IndexOf(key);
            i = next < 0 ? -1 : i + 1 + next;
        }
        if (i >= 0)
            return (true, i);
        var at = _pool.Count;
        _pool.AddRange(key);
        return (true, at);
    }

    void SetSlot(int o, (bool, long) target) => _slots[o] = target;

    public byte[] Write()
    {
        var o = _data.ToArray();
        var p0 = o.Length;
        foreach (var (at, (pool, v)) in _slots)
            BinaryPrimitives.WriteUInt64LittleEndian(o.AsSpan(at), (ulong)(pool ? p0 + v : v));
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(_defaultHeader + 8), (uint)(p0 - _d0));
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(_poolHeader + 4), (uint)p0);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(_poolHeader + 8), (uint)_pool.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(o.AsSpan(_poolHeader + 0x10), (ulong)p0);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(8), (uint)(p0 + _pool.Count));
        return o.Concat(_pool).ToArray();
    }

    public BuilPaneFields Pane(int elem, string name)
    {
        var w = new uint[17];
        var f = new float[17];
        for (var k = 0; k < 17; k++)
        {
            w[k] = U32(elem + 4 * k);
            f[k] = F32(elem + 4 * k);
        }
        return new(name, w[10] == 0xFFFFFFFF ? -1 : (int)w[10], (int)w[13], w[14], (w[14] & 1) != 0, f[7], f[8], f[6], f[4], f[5], f[11], f[12]);
    }

    public List<BuilPaneFields> Panes() => Names(0).Zip(Elems(0), (n, e) => Pane(e, n)).ToList();

    public Dictionary<string, string> Kinds()
    {
        string[] kinds = { "pane", "material", "picture", "text", "alignment", "part", "capture", "t7", "t8", "animation", "window", "t11" };
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < 12; i++)
        {
            if (i is 1 or 8 or 9)
                continue;
            foreach (var n in Names(i))
                found.TryAdd(n, kinds[i]);
        }
        return found;
    }

    public string Kind(string pane) => Kinds().GetValueOrDefault(pane, "null");

    public (string? Layout, List<KeyValuePair<string, float>> States) Part(int elem)
    {
        var states = new List<KeyValuePair<string, float>>();
        var arr = DataAt(elem + 0x28);
        var count = arr is null ? 0 : (int)U32(elem + 0x30);
        for (var k = 0; k < count; k++)
        {
            var entry = DataAt(arr!.Value + 8 * k) ?? throw new BuilUnsupported("a part state is not a pointer");
            states.Add(new(StringAt(entry) ?? "", F32(entry + 8)));
        }
        return (StringAt(elem), states);
    }

    public List<string> PartLayouts() => Elems(5).Select(e => StringAt(e)).OfType<string>().ToList();

    List<(int Offset, string Text)> TextureRefs(string material)
    {
        var mats = Names(1);
        var i = mats.IndexOf(material);
        if (i < 0)
            throw new BuilUnsupported($"no material {material}");
        var starts = new List<int> { Elems(1)[i] };
        var t8 = Table(8);
        if (t8.Count == mats.Count && t8.Hashes is { } h && DataAt(h + 8 * i) is { } shader)
            starts.Add(shader);
        return starts.SelectMany(StringsFrom).ToList();
    }

    int CopyGraph(BuilLayout src, int start)
    {
        var blocks = src.Reach(start).Values.OrderBy(v => v.A).ThenBy(v => v.B).ToList();
        var where = new Dictionary<int, int>();
        var copied = new List<(int A, int B, List<(int Rel, bool Ref, (bool, long) Target)> Slots)>();
        foreach (var (a, b) in blocks)
        {
            var rel = new List<(int, bool, (bool, long))>();
            for (var o = (a + 7) & ~7; o < b; o += 8)
            {
                if (!src._slots.TryGetValue(o, out var t))
                    continue;
                rel.Add(t.Pool ? (o - a, false, AddString(src.Text(t.Value))) : (o - a, true, (false, t.Value)));
            }
            if (a % 8 != 0)
                throw new BuilUnsupported($"a block at {a:x} is not aligned");
            where[a] = AddBlock(src.Data[a..b]);
            copied.Add((a, b, rel));
        }
        foreach (var (a, _, rel) in copied)
            foreach (var (o, isRef, t) in rel)
            {
                if (!isRef)
                {
                    SetSlot(where[a] + o, t);
                    continue;
                }
                var target = (int)t.Item2;
                var inner = blocks.FirstOrDefault(x => x.A <= target && target < x.B);
                if (inner == default)
                    throw new BuilUnsupported("a pointer leaves the copied graph");
                SetSlot(where[a] + o, (false, where[inner.A] + target - inner.A));
            }
        return where[start];
    }

    int Grow(int i, string name, int elem)
    {
        var t = Table(i);
        var names = new List<(bool, long)>();
        var elems = new List<(bool, long)>();
        var hashes = new List<byte>();
        for (var k = 0; k < t.Count; k++)
        {
            if (t.Names is { } n)
                names.Add(_slots.TryGetValue(n + 8 * k, out var s) ? s : throw new BuilUnsupported($"table {i}: a name is not a pointer"));
            if (t.Elems is { } e)
                elems.Add(_slots.TryGetValue(e + 8 * k, out var s) ? s : throw new BuilUnsupported($"table {i}: an element is not a pointer"));
            if (t.Hashes is { } h)
                hashes.AddRange(Data.Slice(h + 8 * k, 8).ToArray());
        }
        names.Add(AddString(name));
        elems.Add((false, elem));
        var hash = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(hash, City64(name));
        hashes.AddRange(hash);
        var na = AddBlock(new byte[8 * names.Count], names.Select((s, k) => new KeyValuePair<int, (bool, long)>(8 * k, s)));
        var ea = AddBlock(new byte[8 * elems.Count], elems.Select((s, k) => new KeyValuePair<int, (bool, long)>(8 * k, s)));
        var ha = AddBlock(hashes.ToArray());
        SetSlot(t.At, (false, na));
        SetSlot(t.At + 8, (false, ea));
        SetSlot(t.At + 16, (false, ha));
        PutU32(t.At + 24, (uint)(t.Count + 1));
        return t.Count;
    }

    void Apply(int elem, BuilPane p)
    {
        if (p.Translate is { } tr)
        {
            PutF32(elem + 28, tr.X);
            PutF32(elem + 32, tr.Y);
        }
        if (p.Size is { } sz)
        {
            PutF32(elem + 44, sz.W);
            PutF32(elem + 48, sz.H);
        }
        if (p.Scale is { } sc)
        {
            PutF32(elem + 16, sc.X);
            PutF32(elem + 20, sc.Y);
        }
        if (p.Rotate is { } r)
            PutF32(elem + 24, r);
        if (p.Visible is { } v)
            PutU32(elem + 56, v ? U32(elem + 56) | 1 : U32(elem + 56) & ~1u);
    }

    void SetStates(int pe, IReadOnlyList<KeyValuePair<string, float>> states)
    {
        var current = Part(pe).States;
        var arr = DataAt(pe + 0x28);
        var count = arr is null ? 0 : (int)U32(pe + 0x30);
        for (var k = 0; k < count; k++)
        {
            var entry = DataAt(arr!.Value + 8 * k)!.Value;
            var st = StringAt(entry);
            var want = states.LastOrDefault(s => s.Key == st);
            var have = current.FirstOrDefault(s => s.Key == st);
            if (want.Key is not null && (have.Key is null || want.Value != have.Value))
                PutF32(entry + 8, want.Value);
        }
        var added = states.Where(s => current.All(c => c.Key != s.Key)).ToList();
        if (added.Count == 0)
            return;
        var slots = new List<(bool, long)>();
        for (var k = 0; k < count; k++)
            slots.Add(_slots[arr!.Value + 8 * k]);
        foreach (var (name, value) in added)
        {
            var raw = new byte[16];
            BinaryPrimitives.WriteSingleLittleEndian(raw.AsSpan(8), value);
            var text = AddString(name);
            slots.Add((false, AddBlock(raw, new[] { new KeyValuePair<int, (bool, long)>(0, text) })));
        }
        var table = AddBlock(new byte[8 * slots.Count], slots.Select((s, k) => new KeyValuePair<int, (bool, long)>(8 * k, s)));
        SetSlot(pe + 0x28, (false, table));
        PutU32(pe + 0x30, (uint)slots.Count);
        PutU32(pe + 0x34, 8);
    }

    void AddPane(Func<string, BuilLayout> source, BuilPane p, int index)
    {
        if (p.Clone is null)
            throw new BuilUnsupported($"{p.Name}: a new pane names the pane it clones");
        var parts = p.Clone.Split('/');
        if (parts.Length != 3)
            throw new BuilUnsupported($"{p.Clone}: a clone is Category/Layout/Pane");
        var src = source($"{parts[0]}/{parts[1]}");
        var snames = src.Names(0);
        var si = snames.IndexOf(parts[2]);
        if (si < 0)
            throw new BuilUnsupported($"{p.Clone}: no such pane");
        var selem = src.Elems(0)[si];
        var kind = src.Kind(parts[2]);
        var parent = p.Parent;
        var count = Table(0).Count;
        if (parent >= count || index != count)
            throw new BuilUnsupported($"{p.Name}: a new pane follows the panes before it");
        var chain = new List<int>();
        var elems = Elems(0);
        for (var at = parent; at >= 0;)
        {
            if (U32(elems[at] + 4 * 13) != count)
                throw new BuilUnsupported($"{p.Name}: its parent's subtree does not end the pane list");
            chain.Add(elems[at]);
            var up = U32(elems[at] + 4 * 10);
            at = up == 0xFFFFFFFF ? -1 : (int)up;
        }
        var raw = src.Data.Slice(selem, PaneSize).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 10), (uint)parent);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 13), (uint)(count + 1));
        if (kind == "part")
        {
            var k = src.Names(5).IndexOf(parts[2]);
            var pe = CopyGraph(src, src.Elems(5)[k]);
            var slot = Grow(5, p.Name, pe);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 15), 0xFFFFFFFF);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 16), ((uint)slot << 16) | 0xFFFF);
            if (p.States is { } states)
                SetStates(pe, states);
        }
        else if (kind == "null")
        {
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 15), 0xFFFFFFFF);
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4 * 16), 0xFFFF);
        }
        else
            throw new BuilUnsupported($"{p.Name}: a new {kind} pane is not written yet");
        var elem = AddBlock(raw);
        var template = src.Pane(selem, parts[2]);
        Apply(elem, new BuilPane
        {
            Name = p.Name,
            Translate = p.Translate ?? (template.X, template.Y),
            Size = p.Size ?? (template.Width, template.Height),
            Scale = p.Scale ?? (template.ScaleX, template.ScaleY),
            Rotate = p.Rotate ?? template.Rotate,
            Visible = p.Visible ?? template.Visible
        });
        Grow(0, p.Name, elem);
        foreach (var e in chain)
            PutU32(e + 4 * 13, (uint)(count + 1));
    }

    public static byte[] Build(BuilDocument doc, Func<string, BuilLayout> source)
    {
        var lay = source(doc.Base);
        var original = lay.Panes();
        if (doc.Name is { } name && name != lay.Name)
            lay.SetSlot(NameAt, lay.AddString(name));
        var n0 = original.Count;
        var elems = lay.Elems(0);
        foreach (var edit in doc.Edits)
            if (original.FindIndex(o => o.Name == edit.Name) < 0)
                throw new BuilUnsupported($"{edit.Name}: the base has no such pane");
        for (var k = 0; k < n0; k++)
            foreach (var edit in doc.Edits.Where(e => e.Name == original[k].Name))
                lay.Apply(elems[k], edit);
        var baseParts = lay.Names(5);
        foreach (var (part, states) in doc.PartStates)
        {
            var i = baseParts.IndexOf(part);
            if (i < 0)
                throw new BuilUnsupported($"{part}: the base has no such part");
            lay.SetStates(lay.Elems(5)[i], states);
        }
        foreach (var (material, textures) in doc.Materials)
        {
            var refs = lay.TextureRefs(material).Where(r => r.Text != "ui").ToList();
            if (refs.Count != textures.Length)
                throw new BuilUnsupported($"{material} names {refs.Count} textures, the document {textures.Length}");
            for (var i = 0; i < refs.Count; i++)
                if (textures[i] != refs[i].Text)
                    lay.SetSlot(refs[i].Offset, lay.AddString(textures[i]));
        }
        for (var k = 0; k < doc.Added.Count; k++)
            lay.AddPane(source, doc.Added[k], n0 + k);
        var data = lay.Write();
        var again = new BuilLayout(data);
        again.Verify();
        again.ReadsBack(doc, n0);
        return data;
    }

    public void Verify()
    {
        for (var i = 0; i < 12; i++)
        {
            var hashes = Hashes(i);
            if (hashes.Count > 0 && !Names(i).Select(City64).SequenceEqual(hashes))
                throw new BuilUnsupported($"table {i}: a name's hash is not its CityHash64");
        }
        var panes = Panes();
        for (var k = 0; k < panes.Count; k++)
        {
            var p = panes[k];
            if (!(k < p.End && p.End <= panes.Count))
                throw new BuilUnsupported($"{p.Name}: its subtree end {p.End} is out of order");
            if (k > 0 && !(p.Parent >= 0 && p.Parent < k && panes[p.Parent].End >= p.End))
                throw new BuilUnsupported($"{p.Name}: its parent does not hold it");
        }
    }

    void ReadsBack(BuilDocument doc, int n0)
    {
        var panes = Panes();
        if (panes.Count != n0 + doc.Added.Count)
            throw new BuilUnsupported("the pane count does not read back");
        if (doc.Name is { } name && Name != name)
            throw new BuilUnsupported("the layout's name does not read back");
        foreach (var want in doc.Edits.Concat(doc.Added))
        {
            var have = panes.LastOrDefault(p => p.Name == want.Name) ?? throw new BuilUnsupported($"{want.Name} does not read back");
            if (want.Clone is not null && have.Parent != want.Parent)
                throw new BuilUnsupported($"{want.Name}: its parent reads back as {have.Parent}");
            if (want.Translate is { } t && (have.X, have.Y) != t)
                throw new BuilUnsupported($"{want.Name}: its place reads back as {have.X}, {have.Y}");
            if (want.Size is { } s && (have.Width, have.Height) != s)
                throw new BuilUnsupported($"{want.Name}: its size reads back as {have.Width} × {have.Height}");
            if (want.Scale is { } c && (have.ScaleX, have.ScaleY) != c)
                throw new BuilUnsupported($"{want.Name}: its scale reads back as {have.ScaleX}, {have.ScaleY}");
            if (want.Rotate is { } r && have.Rotate != r)
                throw new BuilUnsupported($"{want.Name}: its rotation reads back as {have.Rotate}");
            if (want.Visible is { } v && have.Visible != v)
                throw new BuilUnsupported($"{want.Name}: its visibility reads back as {have.Visible}");
        }
    }

    public static string Json(BuilDocument doc, BuilLayout original, string install)
    {
        static object? Pair<T>((T, T)? v) => v is { } x ? new object?[] { x.Item1, x.Item2 } : null;
        static Dictionary<string, object?> PaneJson(BuilPane p, bool added)
        {
            var o = new Dictionary<string, object?> { ["name"] = p.Name };
            if (added)
            {
                o["clone"] = p.Clone;
                o["parent"] = p.Parent;
            }
            if (Pair(p.Translate) is { } t) o["translate"] = t;
            if (Pair(p.Size) is { } s) o["size"] = s;
            if (Pair(p.Scale) is { } c) o["scale"] = c;
            if (p.Rotate is { } r) o["rotate"] = r;
            if (p.Visible is { } v) o["visible"] = v;
            return o;
        }
        var panes = original.Panes().Select(p =>
        {
            var edits = doc.Edits.Where(e => e.Name == p.Name).ToList();
            var o = new Dictionary<string, object?> { ["name"] = p.Name };
            foreach (var e in edits)
                foreach (var (k, v) in PaneJson(e, false))
                    o[k] = v;
            return o;
        }).Concat(doc.Added.Select(p => PaneJson(p, true))).ToList();
        var parts = new Dictionary<string, object?>();
        foreach (var (part, states) in doc.PartStates)
            parts[part] = new Dictionary<string, object?> { ["states"] = States(states) };
        foreach (var p in doc.Added.Where(p => p.States is not null))
            parts[p.Name] = new Dictionary<string, object?> { ["states"] = States(p.States!) };
        var json = new Dictionary<string, object?>
        {
            ["install"] = install,
            ["base"] = doc.Base,
            ["name"] = doc.Name ?? original.Name,
            ["panes"] = panes,
            ["parts"] = parts,
            ["materials"] = doc.Materials.ToDictionary(m => m.Key, m => (object?)m.Value)
        };
        return JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true });

        static Dictionary<string, object?> States(List<KeyValuePair<string, float>> states)
        {
            var o = new Dictionary<string, object?>();
            foreach (var (k, v) in states)
                o[k] = v;
            return o;
        }
    }

    static ulong Rot(ulong v, int s) => s == 0 ? v : (v >> s) | (v << (64 - s));

    static ulong Smix(ulong v) => v ^ (v >> 47);

    static ulong H16(ulong u, ulong v, ulong mul)
    {
        unchecked
        {
            var a = (u ^ v) * mul;
            a ^= a >> 47;
            var b = (v ^ a) * mul;
            b ^= b >> 47;
            return b * mul;
        }
    }

    public static ulong City64(string text)
    {
        var s = Encoding.UTF8.GetBytes(text);
        var n = s.Length;
        ulong F64(int o) => BinaryPrimitives.ReadUInt64LittleEndian(s.AsSpan(o));
        ulong F32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(s.AsSpan(o));
        unchecked
        {
            var mul = K2 + (ulong)n * 2;
            if (n > 64)
                throw new BuilUnsupported("a name longer than 64 bytes");
            if (n > 32)
            {
                ulong a = F64(0) * K2, b = F64(8), c = F64(n - 24), d = F64(n - 32);
                ulong e = F64(16) * K2, f = F64(24) * 9, g = F64(n - 8), h = F64(n - 16) * mul;
                var u = Rot(a + g, 43) + (Rot(b, 30) + c) * 9;
                var v = ((a + g) ^ d) + f + 1;
                var w = BinaryPrimitives.ReverseEndianness((u + v) * mul) + h;
                var x = Rot(e + f, 42) + c;
                var y = (BinaryPrimitives.ReverseEndianness((v + w) * mul) + g) * mul;
                var z = e + f + c;
                a = BinaryPrimitives.ReverseEndianness((x + z) * mul + y) + b;
                b = Smix((z + a) * mul + d + h) * mul;
                return b + x;
            }
            if (n > 16)
            {
                ulong a = F64(0) * K1, b = F64(8), c = F64(n - 8) * mul, d = F64(n - 16) * K2;
                return H16(Rot(a + b, 43) + Rot(c, 30) + d, a + Rot(b + K2, 18) + c, mul);
            }
            if (n >= 8)
            {
                ulong a = F64(0) + K2, b = F64(n - 8);
                return H16(Rot(b, 37) * mul + a, (Rot(a, 25) + b) * mul, mul);
            }
            if (n >= 4)
                return H16((ulong)n + (F32(0) << 3), F32(n - 4), mul);
            if (n > 0)
            {
                ulong y = s[0] + ((ulong)s[n >> 1] << 8);
                ulong z = (ulong)n + ((ulong)s[n - 1] << 2);
                return Smix((y * K2) ^ (z * K0)) * K2;
            }
            return K2;
        }
    }
}
