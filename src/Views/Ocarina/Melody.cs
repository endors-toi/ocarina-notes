namespace OcarinaNotes;

public enum OcarinaNote
{
    L,
    R,
    A,
    Y,
    X
}

public enum MelodyKind
{
    ScoreBook,
    Bonooru,
    Pierre,
    Composition
}

public readonly record struct BendPoint(int At, float By);

public sealed record MelodyNote(OcarinaNote Note, int Length = 0, int Rest = 0, IReadOnlyList<BendPoint>? Bend = null)
{
    public float BendAt(double at)
    {
        if (Bend is not { Count: > 0 } points)
            return 0;
        if (at <= points[0].At)
            return points[0].By;
        for (var i = 1; i < points.Count; i++)
        {
            if (at > points[i].At)
                continue;
            var from = points[i - 1];
            var span = points[i].At - from.At;
            return span <= 0 ? points[i].By : from.By + (points[i].By - from.By) * (float)((at - from.At) / span);
        }
        return points[^1].By;
    }

    public float Peak => Bend is { Count: > 0 } points ? points.MaxBy(p => Math.Abs(p.By)).By : 0;
}

public sealed record Melody(string Key, string Title, string? Caption, int Icon, MelodyKind Kind, IReadOnlyList<MelodyNote> Notes)
{
    public string? Song { get; init; }

    public string? Id { get; init; }

    public DateTime? Made { get; init; }

    public string? ItemId => Song is null ? null : MelodyBook.ItemPrefix + Song;

    public IReadOnlyList<OcarinaNote> Sequence => Notes.Select(n => n.Note).ToList();

    public IReadOnlyList<float>? Bends => Notes.Any(n => n.Bend is not null) ? Notes.Select(n => n.Peak).ToList() : null;
}

public static class NoteTable
{
    public static readonly OcarinaNote[] All = { OcarinaNote.L, OcarinaNote.R, OcarinaNote.A, OcarinaNote.X, OcarinaNote.Y };

    public static string Letter(OcarinaNote note) => note.ToString();

    public static string Sample(OcarinaNote note) => note switch
    {
        OcarinaNote.L => "Ocarina_D",
        OcarinaNote.R => "Ocarina_F",
        OcarinaNote.A => "Ocarina_A",
        OcarinaNote.Y => "Ocarina_B",
        _ => "Ocarina_HighD"
    };

    public static int Mask(OcarinaNote note) => 1 << (int)note;

    public static OcarinaNote? FromMask(int mask) => mask switch
    {
        1 => OcarinaNote.L,
        2 => OcarinaNote.R,
        4 => OcarinaNote.A,
        8 => OcarinaNote.Y,
        16 => OcarinaNote.X,
        _ => null
    };

    public static OcarinaNote? FromLetter(string? letter) => Enum.TryParse<OcarinaNote>(letter, false, out var note) && Enum.IsDefined(note) ? note : null;

    public static int StaffY(OcarinaNote note) => note switch
    {
        OcarinaNote.X => -42,
        OcarinaNote.Y => 18,
        OcarinaNote.A => 48,
        OcarinaNote.R => 108,
        _ => 168
    };
}
