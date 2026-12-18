namespace OcarinaNotes;

public static class MelodyBook
{
    public const string ItemPrefix = "Item_Melody_";
    public const string ScarecrowItem = "Item_Melody_ScarecrowSong";
    public const int ScarecrowIcon = 12;
    public const double ScarecrowUnitMs = 1000.0 / 60;
    public const string PierreTitle = "Pierre's song";
    const string BookPath = "GameParameter/MelodyScoreBook/Default.game__ocarina__MelodyScoreBook.bgyml";
    const string FirstSong = "ZeldaLullaby";
    static readonly Dictionary<uint, OcarinaNote> NoteHashes = new()
    {
        [1673550086] = OcarinaNote.L,
        [2552959238] = OcarinaNote.R,
        [1423767502] = OcarinaNote.A,
        [3433458314] = OcarinaNote.Y,
        [825411668] = OcarinaNote.X
    };

    static readonly Dictionary<uint, string> SongHashes = ProgressNames.OcarinaScore
        .Select(e => e.Name[ItemPrefix.Length..])
        .ToDictionary(n => Murmur3.Hash(n), n => n);

    static readonly uint FairyOcarina = Murmur3.Hash("IsGet.Item_Ocarina_Fairy");
    static readonly uint TimeOcarina = Murmur3.Hash("IsGet.Item_Ocarina_Time");

    public static IReadOnlyList<uint> OcarinaFlags { get; } = new[] { FairyOcarina, TimeOcarina };

    public static bool? Obtained(CurrentGame game)
    {
        var live = game.Flags();
        bool? Check(uint hash)
        {
            var saved = game.Flag(hash);
            return saved != true && live is not null && live.Bools.TryGetValue(hash, out var value) ? value : saved;
        }
        var fairy = Check(FairyOcarina);
        var time = Check(TimeOcarina);
        if (fairy == true || time == true)
            return true;
        return fairy is null && time is null ? null : false;
    }

    public static IReadOnlyList<Melody> Read(string folder, MessageNames names, Logger log)
    {
        var path = Path.Combine(folder ?? "", "romfs", BookPath);
        object? root;
        try
        {
            root = Byml.Read(File.ReadAllBytes(path));
        }
        catch (Exception e)
        {
            log.Write($"Play Ocarina: the score book {path} is unreadable ({e.GetType().Name}: {e.Message}); no score book songs are shown");
            return Array.Empty<Melody>();
        }
        if (Byml.List(Byml.Map(root)?.GetValueOrDefault("MelodyScores")) is not { } scores)
        {
            log.Write("Play Ocarina: the score book holds no MelodyScores list; no score book songs are shown");
            return Array.Empty<Melody>();
        }
        var titles = names.SongTitles;
        var melodies = new List<Melody>();
        for (var i = 0; i < scores.Count; i++)
        {
            var entry = Byml.Map(scores[i]);
            string song;
            if (entry?.GetValueOrDefault("MelodyType") is { } type)
            {
                if (Byml.Number(type) is not { } hash || !SongHashes.TryGetValue((uint)hash, out var named))
                {
                    log.Write($"Play Ocarina: score book entry {i} names an unknown song {type}; it is left out");
                    continue;
                }
                song = named;
            }
            else if (i == 0)
                song = FirstSong;
            else
            {
                log.Write($"Play Ocarina: score book entry {i} names no song; it is left out");
                continue;
            }
            var notes = new List<MelodyNote>();
            var readable = Byml.List(entry?.GetValueOrDefault("MelodyScore")) is { Count: > 0 } list;
            if (readable)
                foreach (var value in Byml.List(entry!["MelodyScore"])!)
                {
                    if (Byml.Number(value) is { } hash && NoteHashes.TryGetValue((uint)hash, out var note))
                        notes.Add(new MelodyNote(note));
                    else
                    {
                        readable = false;
                        break;
                    }
                }
            if (!readable)
            {
                log.Write($"Play Ocarina: score book entry {i} ({song}) holds a note the companion does not know; it is left out");
                continue;
            }
            var title = i < titles.Count ? Clean(titles[i]) : names.Find(ItemPrefix + song) ?? song;
            var caption = names.OcarinaText($"Caption_{i:00}");
            melodies.Add(new Melody($"book:{song}", title, caption, i, MelodyKind.ScoreBook, notes) { Song = song });
        }
        return melodies;
    }

    public static Melody Scarecrow(string scarecrow, IReadOnlyList<SongNote> notes, MessageNames names)
    {
        var bonooru = scarecrow == "Bonooru";
        var title = bonooru
            ? (names.SongTitles.Count > ScarecrowIcon ? Clean(names.SongTitles[ScarecrowIcon]) : names.Find(ScarecrowItem) ?? "Scarecrow Song")
            : PierreTitle;
        var caption = bonooru ? names.OcarinaText($"Caption_{ScarecrowIcon:00}") : null;
        return new Melody($"scarecrow:{scarecrow}", title, caption, ScarecrowIcon, bonooru ? MelodyKind.Bonooru : MelodyKind.Pierre, FromScarecrow(notes));
    }

    public static IReadOnlyList<MelodyNote> FromScarecrow(IReadOnlyList<SongNote> notes)
    {
        var result = new List<MelodyNote>();
        foreach (var note in notes)
        {
            var ms = (int)Math.Round(note.Length * ScarecrowUnitMs);
            if (note.Rest)
            {
                if (result.Count > 0)
                    result[^1] = result[^1] with { Rest = result[^1].Rest + ms };
                continue;
            }
            if (NoteTable.FromMask(note.Button) is not { } button)
                continue;
            result.Add(new MelodyNote(button, Math.Max(1, ms)));
        }
        return result;
    }

    public static Melody? Recognize(IReadOnlyList<OcarinaNote> played, IEnumerable<Melody> melodies)
    {
        Melody? best = null;
        foreach (var melody in melodies)
        {
            var notes = melody.Notes;
            if (notes.Count == 0 || notes.Count > played.Count)
                continue;
            var match = true;
            for (var i = 0; i < notes.Count && match; i++)
                match = played[played.Count - notes.Count + i] == notes[i].Note;
            if (match && (best is null || notes.Count > best.Notes.Count))
                best = melody;
        }
        return best;
    }

    public static string Clean(string text) => text.Trim();
}
