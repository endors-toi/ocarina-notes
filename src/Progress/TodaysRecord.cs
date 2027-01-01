using OcarinaNotes.Npln.Common;

namespace OcarinaNotes;

public enum EntryKind
{
    Photo,
    Milestone,
    Screenshot,
    Song,
    Quest,
    Day
}

public sealed record RecordEntry(string Key, DateTime Time, string Text, EntryKind Kind, string? Upload, string Ids)
{
    public DayRecord? Record { get; init; }
    public string Type { get; init; } = "";
    public string Target { get; init; } = "";
    public bool FromSave { get; init; }
}

public sealed record ScarecrowSong(string Scarecrow, KeptUpload Upload, byte[] Notes, DateTime Since, bool Taught);

public static class TodaysRecord
{
    const string DocumentsRoot = "tenants/current/documents/";
    const string Screenshot = "Screenshot";
    const string DayText = "Day's record";
    const string Began = "Adventure began";
    const string LoadSaveData = "load_save_data";
    const long BeginningPlaytime = 15 * 60;
    static readonly TimeSpan BeginningWindow = TimeSpan.FromMinutes(5);
    const string Bonooru = "bonooru";
    const string Pierre = "pierre";
    const long BonooruSize = 376;
    static readonly HashSet<string> LeftOut = new(StringComparer.Ordinal);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]?> Notes = new(StringComparer.Ordinal);

    static readonly Dictionary<string, string> PhotoTexts = new(StringComparer.Ordinal)
    {
        ["get_item"] = "Got {name}",
        ["defeat_enemy"] = "Defeated {name}",
        ["appear_boss"] = "{name} appeared",
        ["discover_location"] = "Discovered {name}",
        ["discover_npc"] = "Met {name}",
        ["game_over"] = "Game over",
        ["restart"] = "Adventure resumed",
        ["load_save_data"] = "Adventure resumed",
        ["regular"] = "Along the way"
    };

    static readonly HashSet<string> PocketRupees = new(StringComparer.Ordinal) { "Obj_Rupee_Green", "Obj_Rupee_Blue", "Obj_Rupee_Red" };

    static readonly Dictionary<string, string> MilestoneLabels = new(StringComparer.Ordinal)
    {
        ["playtime_total"] = "Play time",
        ["defeat_total"] = "Enemies defeated",
        ["used_item_total"] = "Items used",
        ["used_special_item_total"] = "Special items used",
        ["used_magic_power_total"] = "Magic used",
        ["death_times"] = "Times fallen",
        ["rupee_total"] = "Rupees collected",
        ["travel_distance_total"] = "Distance travelled",
        ["treasure_box_count"] = "Treasure chests opened",
        ["gold_skulltula_count"] = "Gold Skulltulas",
        ["npc_talked_count"] = "People talked to",
        ["virtual_amiibo_used_total"] = "cards read",
        ["pandemonium_play_total"] = "Pandemonium played",
        ["fishing_total"] = "Fishing",
        ["mini_game_play_total"] = "Minigames played",
        ["ocarina_play_total"] = "Ocarina songs played",
        ["grass_cut_count_total"] = "Grass cut",
        ["pots_broken_total"] = "Pots broken",
        ["cucco_flight_distance_total"] = "Cucco flight distance",
        ["z_targeting_total"] = "Z-targets",
        ["jump_count_total"] = "Jumps",
        ["roll_count_total"] = "Rolls",
        ["gossip_stone_access_total"] = "Gossip Stones visited",
        ["underwater_time_total"] = "Time underwater",
        ["stones_lifted_total"] = "Rocks lifted",
        ["sword_swing_count_total"] = "Sword swings",
        ["navi_talk_count_total"] = "Talks with Navi"
    };

    public static IReadOnlyList<RecordEntry> Build(DocumentStore store, Uploads uploads, MessageNames names, HistoryNames history, GossipState quests, IReadOnlyList<TotalsReading> totals, PlayEvents played, Logger log)
    {
        var entries = Events(store, uploads, names, quests, totals, played, log);
        foreach (var day in DailyHistory.Days())
        {
            DayRecord? record = null;
            try
            {
                record = DayRecord.Load(day, history, names, log);
            }
            catch (Exception e)
            {
                log.Write($"History: {day:yyyy-MM-dd}'s record could not be built: {e.GetType().Name}: {e.Message}");
            }
            if (record is not null)
                entries.Add(new RecordEntry($"day:{day:yyyy-MM-dd}", day, DayText, EntryKind.Day, null, $"{record.Entries} entr{(record.Entries == 1 ? "y" : "ies")} the game recorded") { Record = record });
        }
        return entries;
    }

    public static List<RecordEntry> Events(DocumentStore store, Uploads uploads, MessageNames names, GossipState quests, IReadOnlyList<TotalsReading> totals, PlayEvents played, Logger log)
    {
        var entries = new List<RecordEntry>();
        var paired = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (number, time) in quests.Done)
        {
            if (GossipQuests.Quest(number) is not { } quest)
                continue;
            string? upload = null;
            if (quests.Photos.TryGetValue(number, out var photo))
            {
                paired.Add(photo);
                upload = store.Recorded(photo)?.Upload;
            }
            entries.Add(new RecordEntry($"quest:{number}", time, $"{quest.Title} · {quest.Points} points", EntryKind.Quest, upload, $"Gossip Quest #{number}") { Type = QuestType, Target = number.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
        var named = new HashSet<string>(StringComparer.Ordinal);
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        var first = FirstPhoto(store);
        foreach (var document in store.List(DocumentsRoot))
        {
            if (document.Upload is { } upload)
            {
                named.Add(upload);
                if (Scarecrow(document) is { } owner)
                    owners[upload] = owner;
            }
            if (!paired.Contains(document.Name) && Entry(document, names, totals, first) is { } entry && !Pocket(entry))
                entries.Add(entry);
        }
        var songs = new List<KeptUpload>();
        foreach (var upload in uploads.List())
        {
            if (upload.Scarecrow is not null || owners.ContainsKey(upload.Id))
            {
                songs.Add(upload);
                continue;
            }
            if (named.Contains(upload.Id))
                continue;
            switch (UploadKind.Of(upload))
            {
                case UploadType.Image:
                    entries.Add(new RecordEntry(upload.Id, upload.Completed, PhotoPlaces.Text(upload.Id) ?? Screenshot, EntryKind.Screenshot, upload.Id, upload.Id));
                    break;
                case UploadType.Song:
                    songs.Add(upload);
                    break;
                default:
                    lock (LeftOut)
                        if (LeftOut.Add(upload.Id))
                            log.Write($"Today's Record: upload {upload.Id} is neither a picture nor a song; left out");
                    break;
            }
        }
        entries.AddRange(SongChanges(songs, owners));
        entries.AddRange(played.Build(names, totals, PlayFigures.Written(entries)));
        return entries;
    }

    public static IReadOnlyList<ScarecrowSong> LatestSongs(DocumentStore store, Uploads uploads)
    {
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var document in store.List(DocumentsRoot))
            if (document.Upload is { } upload && Scarecrow(document) is { } owner)
                owners[upload] = owner;
        var latest = new List<ScarecrowSong>();
        var songs = uploads.List().Where(u => u.Scarecrow is not null || owners.ContainsKey(u.Id) || UploadKind.Of(u) == UploadType.Song);
        foreach (var scarecrow in songs.GroupBy(song => Owner(song, owners)))
        {
            byte[]? notes = null;
            KeptUpload? since = null;
            KeptUpload? newest = null;
            var changed = false;
            foreach (var song in scarecrow.OrderBy(s => s.Completed).ThenBy(s => s.Id, StringComparer.Ordinal))
            {
                if (Trimmed(song) is not { Length: > 0 } heard)
                    continue;
                if (notes is null || !notes.AsSpan().SequenceEqual(heard))
                {
                    changed = notes is not null;
                    notes = heard;
                    since = song;
                }
                newest = song;
            }
            if (newest is not null && since is not null && notes is not null)
                latest.Add(new ScarecrowSong(Display(scarecrow.Key), newest, notes, since.Completed, changed));
        }
        return latest;
    }

    public static void OwnSongs(IEnumerable<StoredDocument> documents, Uploads uploads)
    {
        foreach (var document in documents)
            if (document.Upload is { } upload && Scarecrow(document) is { } owner)
                uploads.Own(upload, owner);
    }

    static string Owner(KeptUpload song, Dictionary<string, string> owners) =>
        song.Scarecrow ?? owners.GetValueOrDefault(song.Id) ?? (song.Size == BonooruSize ? Bonooru : Pierre);

    static bool Pocket(RecordEntry entry) => entry is { Kind: EntryKind.Photo, Type: "get_item" } && PocketRupees.Contains(entry.Target);

    static IEnumerable<RecordEntry> SongChanges(List<KeptUpload> songs, Dictionary<string, string> owners)
    {
        var changes = new List<RecordEntry>();
        foreach (var scarecrow in songs.GroupBy(song => Owner(song, owners)))
        {
            byte[]? previous = null;
            foreach (var song in scarecrow.OrderBy(s => s.Completed).ThenBy(s => s.Id, StringComparer.Ordinal))
            {
                if (Trimmed(song) is not { Length: > 0 } notes)
                    continue;
                if (previous is not null && !previous.AsSpan().SequenceEqual(notes))
                    changes.Add(new RecordEntry($"song:{song.Id}", song.Completed, $"Taught {Display(scarecrow.Key)} a new song", EntryKind.Song, null, song.Id));
                previous = notes;
            }
        }
        return changes;
    }

    static byte[]? Trimmed(KeptUpload song) => Notes.GetOrAdd(song.Id, _ =>
    {
        try
        {
            var bytes = File.ReadAllBytes(song.File);
            var length = bytes.Length;
            while (length > 0 && bytes[length - 1] == 0)
                length--;
            return bytes[..length];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    static string? Scarecrow(StoredDocument document)
    {
        var segments = document.Name.Split('/');
        if (segments.Length < 3 || !segments.Contains("ocarina") || segments[^2] != "scarecrow")
            return null;
        return segments[^1] switch
        {
            Bonooru => Bonooru,
            Pierre => Pierre,
            _ => null
        };
    }

    static string Display(string scarecrow) => scarecrow == Bonooru ? "Bonooru" : "Pierre";

    public static RecordEntry? Entry(StoredDocument document, MessageNames names, IReadOnlyList<TotalsReading>? totals = null, string? first = null)
    {
        var segments = document.Name.Split('/');
        if (segments.Length < 3)
            return null;
        var collection = segments[^2];
        var id = segments[^1];
        if (collection == "photos" && segments.Contains("dailyReport"))
        {
            var type = Text(document, "type_id");
            var target = Text(document, "target_id");
            var ids = target.Length == 0 ? type : $"{type} · {target}";
            var time = Time(document);
            var text = type == "regular" && document.Upload is { } shot && PhotoPlaces.Text(shot) is { } placed ? placed
                : type == LoadSaveData && document.Name == first && Beginning(time, totals) ? Began
                : PhotoText(type, target, names);
            return new RecordEntry(document.Name, time, text, EntryKind.Photo, document.Upload, ids) { Type = type, Target = target };
        }
        if (collection == "milestones" && segments.Contains("album"))
            return new RecordEntry(document.Name, Time(document), MilestoneText(id), EntryKind.Milestone, document.Upload, id) { Type = MilestoneType, Target = id };
        return null;
    }

    public static string? FirstPhoto(DocumentStore store) =>
        store.List(DocumentsRoot).Where(IsPhoto).MinBy(Time)?.Name;

    static bool IsPhoto(StoredDocument document)
    {
        var segments = document.Name.Split('/');
        return segments.Length >= 3 && segments[^2] == "photos" && segments.Contains("dailyReport");
    }

    static bool Beginning(DateTime captured, IReadOnlyList<TotalsReading>? totals)
    {
        if (totals is not { Count: > 0 } || totals[0] is not { Parent: null } first)
            return false;
        if (!first.Values.TryGetValue("playtime_total", out var played) || played > BeginningPlaytime)
            return false;
        return captured >= first.Saved - BeginningWindow && captured <= first.Saved + BeginningWindow;
    }

    public const string MilestoneType = "milestone";
    public const string QuestType = "gossip_quest";

    public static (string Counter, string Threshold)? Milestone(string id)
    {
        var digits = id.Length - id.Reverse().TakeWhile(char.IsAsciiDigit).Count();
        if (digits < id.Length && digits > 1 && id[digits - 1] == '_')
            return (id[..(digits - 1)], id[digits..]);
        return null;
    }

    internal static string PhotoText(string type, string target, MessageNames names)
    {
        var name = target.Length == 0 ? "" : Subject(type, target, names);
        if (!PhotoTexts.TryGetValue(type, out var template))
            return name.Length == 0 ? type : $"{type} · {name}";
        if (template.Contains("{name}"))
            return name.Length == 0 ? type : template.Replace("{name}", name);
        return name.Length == 0 ? template : $"{template} · {name}";
    }

    static string Subject(string type, string target, MessageNames names) =>
        type == "discover_location" && names.Place(target) is { } place ? place : HistoryWords.Named(target, names);

    public static string? CounterLabel(string counter) => MilestoneLabels.GetValueOrDefault(counter);

    public static string MilestoneText(string id)
    {
        if (Milestone(id) is { } milestone && MilestoneLabels.TryGetValue(milestone.Counter, out var label))
            return $"Milestone: {label} — {milestone.Threshold}";
        return $"Milestone: {id}";
    }

    static string Text(StoredDocument document, string field) =>
        document.Document.Fields?.Fields.TryGetValue(field, out var value) == true && value.ValueTypeCase == Value.ValueTypeOneofCase.StringValue
            ? value.StringValue
            : "";

    static DateTime Time(StoredDocument document)
    {
        foreach (var field in new[] { "captured_at", "uploaded_at" })
            if (document.Document.Fields?.Fields.TryGetValue(field, out var value) == true && value.ValueTypeCase == Value.ValueTypeOneofCase.TimestampValue)
                return value.TimestampValue.ToDateTime().ToLocalTime();
        return (document.Document.UpdateTime ?? document.Document.CreateTime)?.ToDateTime().ToLocalTime() ?? DateTime.MinValue;
    }
}
