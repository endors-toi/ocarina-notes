using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public enum BgmKind
{
    Int,
    Float,
    String
}

public readonly record struct BgmValue(BgmKind Kind, double Number, string Text)
{
    public static BgmValue Of(int value) => new(BgmKind.Int, value, "");

    public static BgmValue Of(float value) => new(BgmKind.Float, value, "");

    public static BgmValue Of(double value) => new(BgmKind.Float, value, "");

    public static BgmValue Of(string value) => new(BgmKind.String, 0, value);

    public bool IsText => Kind == BgmKind.String;

    public bool Truthy => IsText ? Text.Length > 0 : Number != 0;

    public BgmValue As(BgmKind kind) => kind switch
    {
        BgmKind.String => IsText ? this : Of(Number.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        BgmKind.Int => IsText ? Of(int.TryParse(Text, out var i) ? i : 0) : Of((int)Math.Truncate(Number)),
        _ => IsText ? Of(double.TryParse(Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0) : new BgmValue(BgmKind.Float, Number, "")
    };

    public override string ToString() => IsText ? $"\"{Text}\"" : Number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record BgmSet(string Key, BgmValue Value);

public sealed class BgmCondition
{
    enum Op : byte
    {
        And = 0,
        Or = 1,
        AtMost = 2,
        Below = 3,
        AtLeast = 4,
        Above = 5,
        Equal = 6,
        NotEqual = 7,
        Local = 8,
        Global = 9,
        Text = 10,
        Float = 11
    }

    sealed record Node(Op Op, Node? Left, Node? Right, int Index, BgmValue Constant);

    const int MaxDepth = 64;

    readonly Node _root;

    BgmCondition(Node root, IReadOnlySet<int> locals, IReadOnlySet<int> globals)
    {
        _root = root;
        Locals = locals;
        Globals = globals;
    }

    public IReadOnlySet<int> Locals { get; }

    public IReadOnlySet<int> Globals { get; }

    public static BgmCondition Parse(byte[] raw)
    {
        if (raw.Length < 8 || raw[0] != (byte)'C' || raw[1] != (byte)'1')
            throw new InvalidDataException("not a C1 condition");
        var locals = new HashSet<int>();
        var globals = new HashSet<int>();
        var root = Read(raw, raw[4], 0, 0, locals, globals);
        return new BgmCondition(root, locals, globals);
    }

    static Node Read(byte[] raw, int nodes, int index, int depth, HashSet<int> locals, HashSet<int> globals)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException("the condition nests too deep");
        var at = nodes + index * 4;
        if (at + 4 > raw.Length)
            throw new InvalidDataException($"node {index} runs past the condition");
        var op = raw[at];
        var a = raw[at + 1];
        var b = raw[at + 2];
        var c = raw[at + 3];
        switch ((Op)op)
        {
            case <= Op.NotEqual:
                return new Node((Op)op, Read(raw, nodes, a, depth + 1, locals, globals), Read(raw, nodes, b, depth + 1, locals, globals), 0, default);
            case Op.Local:
                locals.Add(b);
                return new Node(Op.Local, null, null, b, default);
            case Op.Global:
                globals.Add(b);
                return new Node(Op.Global, null, null, b, default);
            case Op.Text:
            {
                var from = at + (b | c << 8);
                var end = from < raw.Length ? Array.IndexOf(raw, (byte)0, from) : -1;
                if (end < 0)
                    throw new InvalidDataException($"node {index}'s string runs past the condition");
                return new Node(Op.Text, null, null, 0, BgmValue.Of(Encoding.UTF8.GetString(raw, from, end - from)));
            }
            case Op.Float:
            {
                var from = at + (b | c << 8);
                if (from + 4 > raw.Length)
                    throw new InvalidDataException($"node {index}'s number runs past the condition");
                return new Node(Op.Float, null, null, 0, BgmValue.Of(BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(from))));
            }
            default:
                throw new InvalidDataException($"opcode 0x{op:X2}");
        }
    }

    public bool Holds(IReadOnlyList<BgmValue> locals, IReadOnlyList<BgmValue> globals) => Value(_root, locals, globals) is { } v && v.Truthy;

    static BgmValue? Value(Node node, IReadOnlyList<BgmValue> locals, IReadOnlyList<BgmValue> globals)
    {
        switch (node.Op)
        {
            case Op.Local:
                return node.Index < locals.Count ? locals[node.Index] : null;
            case Op.Global:
                return node.Index < globals.Count ? globals[node.Index] : null;
            case Op.Text:
            case Op.Float:
                return node.Constant;
            case Op.And:
                return Truth(Value(node.Left!, locals, globals) is { Truthy: true } && Value(node.Right!, locals, globals) is { Truthy: true });
            case Op.Or:
                return Truth(Value(node.Left!, locals, globals) is { Truthy: true } || Value(node.Right!, locals, globals) is { Truthy: true });
        }
        if (Value(node.Left!, locals, globals) is not { } a || Value(node.Right!, locals, globals) is not { } b || a.IsText != b.IsText)
            return Truth(false);
        var order = a.IsText ? string.CompareOrdinal(a.Text, b.Text) : a.Number.CompareTo(b.Number);
        return Truth(node.Op switch
        {
            Op.AtMost => order <= 0,
            Op.Below => order < 0,
            Op.AtLeast => order >= 0,
            Op.Above => order > 0,
            Op.Equal => order == 0,
            _ => order != 0
        });
    }

    static BgmValue Truth(bool value) => BgmValue.Of(value ? 1 : 0);

    public string Describe() => Describe(_root);

    static string Describe(Node node) => node.Op switch
    {
        Op.Local => $"%{node.Index}",
        Op.Global => $"G{node.Index}",
        Op.Text or Op.Float => node.Constant.ToString(),
        _ => $"({Describe(node.Left!)} {Symbol(node.Op)} {Describe(node.Right!)})"
    };

    static string Symbol(Op op) => op switch
    {
        Op.And => "&&",
        Op.Or => "||",
        Op.AtMost => "<=",
        Op.Below => "<",
        Op.AtLeast => ">=",
        Op.Above => ">",
        Op.Equal => "==",
        _ => "!="
    };
}
