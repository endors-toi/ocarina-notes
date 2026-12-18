using System.Buffers.Binary;

namespace OcarinaNotes;

public sealed record SongNote(int Button, long Length, bool Rest);

public static class SongReader
{
    public static readonly (int Mask, string Name)[] Buttons = { (1, "L"), (2, "R"), (4, "A"), (8, "Y"), (16, "X") };
    const int AllButtons = 31;

    public static IReadOnlyList<SongNote>? Read(byte[] data)
    {
        if (data.Length % 4 != 0)
        {
            var whole = new byte[(data.Length + 3) / 4 * 4];
            data.CopyTo(whole, 0);
            data = whole;
        }
        var notes = new List<SongNote>();
        var held = 0;
        var events = 0;
        var current = -1;
        for (var i = 0; i + 4 <= data.Length; i += 4)
        {
            var word = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i));
            if (word == 0)
                break;
            if ((word & 1) == 1)
            {
                var mask = (int)((word >> 1) & 0x7F);
                if (mask > AllButtons)
                    return null;
                events++;
                if (mask == 0)
                {
                    notes.Add(new SongNote(0, 0, true));
                    current = notes.Count - 1;
                }
                else
                {
                    foreach (var (button, _) in Buttons)
                        if ((mask & button) != 0 && (held & button) == 0)
                        {
                            notes.Add(new SongNote(button, 0, false));
                            current = notes.Count - 1;
                        }
                    if (current >= 0 && (notes[current].Rest || (mask & notes[current].Button) == 0))
                        current = -1;
                }
                held = mask;
                continue;
            }
            if (current < 0)
            {
                if (events == 0)
                    return null;
                continue;
            }
            notes[current] = notes[current] with { Length = notes[current].Length + (word >> 1) };
        }
        if (events == 0)
            return null;
        var trimmed = notes.SkipWhile(n => n.Rest).ToList();
        while (trimmed.Count > 0 && trimmed[^1].Rest)
            trimmed.RemoveAt(trimmed.Count - 1);
        return trimmed.Where(n => !n.Rest || n.Length > 0).ToList();
    }

    public static string Name(int button) => Buttons.FirstOrDefault(b => b.Mask == button).Name ?? "?";
}
