namespace OcarinaNotes;

public sealed record SaveCaption(bool? Auto, string? Place, int? Life, int? MaxLife, int? Rupees, int? Tokens, DateTime? Saved);

public sealed class SaveSlot
{
    public const string ProgressFile = "progress.sav";
    public const string CaptionFile = "caption.sav";
    const uint AutoSave = 0x25F03CAA;
    const uint LocationName = 0xF74E0E8E;
    const uint Life = 0x1E55ECC5;
    const uint MaxLife = 0x74BD05D0;
    const uint CurrentRupee = 0xA9557547;
    const uint GoldToken = 0xDC941483;
    const uint ScreenShot = 0x63696A32;
    const uint PlayDataUniqueId = 0xE3C3CC6E;
    static readonly uint[] SavedAt = { 0x9811A3F7, 0xDFD840D3, 0xBD46F485, 0x23F3D75E, 0x27853BF7, 0x5EE50BED };

    string? _hash;

    SaveSlot(string name, SaveFile progress, SaveFile? caption, DateTime? written = null)
    {
        Name = name;
        Progress = progress;
        CaptionData = caption;
        Caption = caption is null ? new SaveCaption(null, null, null, null, null, null, written) : ReadCaption(caption);
    }

    public string Name { get; }

    public int Index => int.TryParse(Name.AsSpan(Name.Length - 2), out var index) ? index : -1;

    public SaveFile Progress { get; }

    public SaveFile? CaptionData { get; }

    public SaveCaption Caption { get; }

    public DateTime? Saved => Caption.Saved;

    public bool Manual => Caption.Auto == false;

    public string Hash => _hash ??= Progress.Sha256();

    public uint? PlayId => Progress.UInt(PlayDataUniqueId) is { } id and not 0 ? id : null;

    public static SaveSlot Read(string folder, GameDataTable? table)
    {
        var progress = SaveFile.Read(Path.Combine(folder, ProgressFile), table);
        var captionPath = Path.Combine(folder, CaptionFile);
        var caption = File.Exists(captionPath) ? SaveFile.Read(captionPath, table) : null;
        return new SaveSlot(Path.GetFileName(folder), progress, caption);
    }

    public static DateTime? SavedIn(string folder)
    {
        var path = Path.Combine(folder, CaptionFile);
        return File.Exists(path) ? ReadCaption(SaveFile.Read(path, null)).Saved : null;
    }

    public static SaveSlot ReadTemporary(string path, GameDataTable? table) =>
        new(SaveTouch.Temporary, SaveFile.Read(path, table), null, File.GetLastWriteTime(path));

    public byte[]? Picture() => CaptionData?.Binary(ScreenShot);

    public IReadOnlyDictionary<string, long>? Totals()
    {
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var counter in PlayTotals.All)
        {
            if (Progress.Int64(counter.Leaf) is not { } value)
                return null;
            values[counter.Id] = value;
        }
        return values;
    }

    public string? MissingTotal() => PlayTotals.All.FirstOrDefault(c => Progress.Int64(c.Leaf) is null)?.Id;

    public bool Flag(uint hash) => Progress.Bool(hash) ?? (Progress.Table?.Default(hash) ?? 0) != 0;

    public bool Key(ulong key) => Progress.Key(key);

    static SaveCaption ReadCaption(SaveFile file)
    {
        DateTime? saved = null;
        var fields = SavedAt.Select(file.Int).ToArray();
        if (fields.All(f => f is not null) && fields[0] > 0)
        {
            try
            {
                saved = new DateTime(fields[0]!.Value, fields[1]!.Value, fields[2]!.Value, fields[3]!.Value, fields[4]!.Value, fields[5]!.Value, DateTimeKind.Local);
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }
        var place = file.Text(LocationName, 64);
        return new SaveCaption(file.Bool(AutoSave), string.IsNullOrEmpty(place) ? null : place, file.Int(Life), file.Int(MaxLife), file.Int(CurrentRupee), file.Int(GoldToken), saved);
    }
}
