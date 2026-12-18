using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace OcarinaNotes;

public sealed class BuilUnsupported : IOException
{
    public BuilUnsupported(string message) : base(message) { }
}

public sealed record BuilPaneFields(string Name, int Parent, int End, uint Flags, bool Visible, float X, float Y, float Rotate, float ScaleX, float ScaleY, float Width, float Height);

public sealed class BuilPane
{
    public required string Name { get; init; }
    public string? Clone { get; init; }
    public int Parent { get; init; }
    public (float X, float Y)? Translate { get; set; }
    public (float W, float H)? Size { get; set; }
    public (float X, float Y)? Scale { get; set; }
    public float? Rotate { get; set; }
    public bool? Visible { get; set; }
    public List<KeyValuePair<string, float>>? States { get; set; }
}

public sealed class BuilDocument
{
    public required string Base { get; init; }
    public string? Name { get; set; }
    public List<BuilPane> Edits { get; } = new();
    public List<BuilPane> Added { get; } = new();
    public List<KeyValuePair<string, List<KeyValuePair<string, float>>>> PartStates { get; } = new();
    public List<KeyValuePair<string, string[]>> Materials { get; } = new();

    public int Add(BuilPane pane, int count)
    {
        Added.Add(pane);
        return count + Added.Count - 1;
    }
}
