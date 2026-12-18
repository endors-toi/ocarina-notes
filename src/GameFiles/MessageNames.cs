using System.Buffers.Binary;
using System.Text;

namespace OcarinaNotes;

public sealed class MessageNames
{
    public const char Highlight = '\u0002';
    const string Fallback = "USen";
    const string NameSuffix = "_Name";
    const string Places = "LocationMsg/Location.msbt";
    static readonly Dictionary<string, string> PlaceAliases = new(StringComparer.Ordinal)
    {
        ["EnemyMuseum"] = "DreamWorld"
    };
    const string MapMenu = "LayoutMsg/MapMenu_00.msbt";
    const string FloorPrefix = "Floor_";
    const int FloorOffset = 5;
    const string QuestPrefix = "ChallengeMsg/Info_";
    const string QuestSuffix = ".msbt";
    const string QuestMenu = "LayoutMsg/ChallengeMenu_01.msbt";
    const string OcarinaMenu = "LayoutMsg/Ocarina_00.msbt";
    const string OcarinaEvent = "EventFlowMsg/Dm_SY_Ocarina.msbt";
    const string PlayedLabel = "Talk_00";
    const string TitleLabel = "Name";
    const string CompleteLabel = "Complete";
    const string HintMarker = "_NextAction";
    const string ContentMarker = "_NextActionContent_";
    const ushort HighlightGroup = 0;
    const ushort HighlightType = 3;
    const ushort ValueGroup = 2;
    public const char Value = '\u0003';
    const string SongPrefix = "Title_";
    static readonly string[] Files = { "ActorMsg/Enemy.msbt", "ActorMsg/Npc.msbt", "ActorMsg/PouchContent.msbt" };
    const string NicknameFile = "ActorMsg/Nickname.msbt";
    static readonly Dictionary<string, string> NameAliases = new(StringComparer.Ordinal)
    {
        ["Npc_DekuTree"] = "Land_Kokiri_DekuTree_A_01",
        ["Npc_Hylia_Impa"] = "Npc_Hylia_Impa_Child",
        ["Npc_Hylia_Rauru"] = "Dm_Npc_Hylia_Rauru",
        ["Npc_Hylia_Shiek"] = "Npc_Hylia_Sheik_Adult"
    };
    static readonly Loaded Nothing = new(new Dictionary<string, string>(), new Dictionary<string, string>(), Array.Empty<(string, string)>(), new Dictionary<string, string>(), new Dictionary<string, string>(), new Dictionary<string, QuestWords>(), new Dictionary<string, string>(), Array.Empty<string>(), new Dictionary<string, string>(), null, new Dictionary<(string, string), string>());
    static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en-US"] = "USen",
        ["en-GB"] = "EUen",
        ["fr"] = "EUfr",
        ["fr-CA"] = "USfr",
        ["de"] = "EUde",
        ["it"] = "EUit",
        ["es"] = "EUes",
        ["es-419"] = "USes",
        ["pt-BR"] = "USpt",
        ["nl"] = "EUnl",
        ["pl"] = "EUpl",
        ["ru"] = "EUru",
        ["ja"] = "JPja",
        ["ko"] = "KRko",
        ["zh-Hans"] = "CNzh",
        ["zh-Hant"] = "TWzh"
    };

    sealed record Loaded(
        IReadOnlyDictionary<string, string> Names,
        IReadOnlyDictionary<string, string> Nicknames,
        IReadOnlyList<(string Label, string Text)> Places,
        IReadOnlyDictionary<string, string> Locations,
        IReadOnlyDictionary<string, string> Floors,
        IReadOnlyDictionary<string, QuestWords> Quests,
        IReadOnlyDictionary<string, string> QuestMenu,
        IReadOnlyList<string> Songs,
        IReadOnlyDictionary<string, string> Ocarina,
        string? Played,
        IReadOnlyDictionary<(string File, string Label), string> Clerks);

    readonly Logger _log;
    readonly IReadOnlyList<(string File, string Label)> _lines;
    readonly object _lock = new();
    string _folder;
    Lazy<Task<Loaded>> _names;
    string _code = Fallback;

    public MessageNames(Logger log, string folder, IEnumerable<(string File, string Label)> lines)
    {
        _log = log;
        _lines = lines.ToList();
        _folder = folder;
        _names = Start(folder);
    }

    public void SetFolder(string folder)
    {
        lock (_lock)
        {
            if (string.Equals(_folder, folder, StringComparison.OrdinalIgnoreCase))
                return;
            _folder = folder;
            _names = Start(folder);
        }
    }

    public string LanguageCode
    {
        get
        {
            Get();
            return _code;
        }
    }

    public string? Find(string targetId)
    {
        if (string.IsNullOrEmpty(targetId) || Get() is not { } loaded)
            return null;
        if (loaded.Names.GetValueOrDefault(targetId) is { } own)
            return own;
        return NameAliases.TryGetValue(targetId, out var alias) ? loaded.Names.GetValueOrDefault(alias) : null;
    }

    public string? Nickname(string actorId)
    {
        if (string.IsNullOrEmpty(actorId))
            return null;
        return Get()?.Nicknames.GetValueOrDefault(actorId);
    }

    public string? Place(string stageId)
    {
        if (string.IsNullOrEmpty(stageId) || Get() is not { } loaded)
            return null;
        foreach (var (stage, label) in PlaceAliases)
            if (stageId.StartsWith(stage, StringComparison.Ordinal) && loaded.Places.FirstOrDefault(p => p.Label == label).Text is { } aliased)
                return aliased;
        return loaded.Places
            .Where(p => stageId.StartsWith(p.Label, StringComparison.Ordinal))
            .OrderByDescending(p => p.Label.Length)
            .Select(p => p.Text)
            .FirstOrDefault();
    }

    public string? Location(string label)
    {
        if (string.IsNullOrEmpty(label))
            return null;
        return Get()?.Locations.GetValueOrDefault(label);
    }

    public string? LocationLabel(uint hash) =>
        Get()?.Locations.Keys.FirstOrDefault(label => Murmur3.Hash(label) == hash);

    public string? VisitedPlace(uint flag) =>
        Get()?.Locations.FirstOrDefault(p => Murmur3.Hash(MapCatalog.VisitPrefix + p.Key) == flag).Value;

    public string? Floor(long floorNum) =>
        Get()?.Floors.GetValueOrDefault($"{FloorPrefix}{floorNum + FloorOffset:00}");

    public QuestWords? Quest(string id) => Get()?.Quests.GetValueOrDefault(id);

    public string? QuestMenuText(string label) => Get()?.QuestMenu.GetValueOrDefault(label);

    public IReadOnlyList<string> SongTitles => Get()?.Songs ?? Array.Empty<string>();

    public string? OcarinaText(string label) => Get()?.Ocarina.GetValueOrDefault(label) is { Length: > 0 } text ? text : null;

    public string? PlayedLine => Get()?.Played;

    public string? ClerkLine(string file, string label) => Get()?.Clerks.GetValueOrDefault((file, label));

    Loaded? Get()
    {
        Lazy<Task<Loaded>> names;
        lock (_lock)
            names = _names;
        return names.Value.GetAwaiter().GetResult();
    }

    Lazy<Task<Loaded>> Start(string folder) => new(() => Task.Run(() => Load(folder)));

    Loaded Load(string folder)
    {
        _code = Fallback;
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return Fail($"the game folder {Quote(folder)} does not exist");
            var romfs = Path.Combine(folder, "romfs");
            if (!Directory.Exists(romfs))
                return Fail($"{romfs} does not exist");
            var code = Language(folder);
            _code = code;
            var mals = Path.Combine(romfs, "Mals", $"{code}.Product.110.sarc.zs");
            if (!File.Exists(mals))
                return Fail($"{mals} does not exist");
            var pack = Zs.Pack(folder);
            if (!pack.TryGetValue(Zs.Common, out var dictionary))
                return Fail($"ZsDic.pack.zs holds no {Zs.Common}");
            using var decompressor = Zs.With(dictionary);
            var messages = Sarc.Map(decompressor.Unwrap(File.ReadAllBytes(mals)).ToArray());
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in Files)
            {
                if (!messages.TryGetValue(file, out var msbt))
                    return Fail($"{Path.GetFileName(mals)} holds no {file}");
                foreach (var (label, text) in Msbt(msbt))
                    if (label.EndsWith(NameSuffix, StringComparison.Ordinal))
                        names.TryAdd(label[..^NameSuffix.Length], text);
            }
            var nicknames = new Dictionary<string, string>(StringComparer.Ordinal);
            if (messages.TryGetValue(NicknameFile, out var nicknamed))
                foreach (var (label, text) in Msbt(nicknamed))
                    if (label.Length > 0 && text.Length > 0)
                        nicknames.TryAdd(label, text);
            else
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {NicknameFile}; actors without a name show their id");
            var places = new List<(string, string)>();
            if (messages.TryGetValue(Places, out var located))
                places.AddRange(Msbt(located).Where(p => p.label.Length > 0 && p.text.Length > 0));
            else
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {Places}; places show raw ids");
            var floors = new Dictionary<string, string>(StringComparer.Ordinal);
            if (messages.TryGetValue(MapMenu, out var menu))
            {
                foreach (var (label, text) in Msbt(menu))
                    if (label.StartsWith(FloorPrefix, StringComparison.Ordinal) && text.Length > 0)
                        floors.TryAdd(label, text);
            }
            else
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {MapMenu}; floors show raw numbers");
            var locations = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (label, text) in places)
                locations.TryAdd(label, text);
            var quests = new Dictionary<string, QuestWords>(StringComparer.Ordinal);
            foreach (var (file, msbt) in messages)
                if (file.StartsWith(QuestPrefix, StringComparison.Ordinal) && file.EndsWith(QuestSuffix, StringComparison.Ordinal))
                    quests[file[QuestPrefix.Length..^QuestSuffix.Length]] = Quest(msbt);
            if (quests.Count == 0)
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {QuestPrefix}*{QuestSuffix}; quests show raw ids");
            var questMenu = new Dictionary<string, string>(StringComparer.Ordinal);
            if (messages.TryGetValue(QuestMenu, out var challenge))
                foreach (var (label, text) in Msbt(challenge))
                    questMenu.TryAdd(label, text);
            else
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {QuestMenu}; the quest menu's words are the companion's own");
            var songs = new List<string>();
            var ocarinaWords = new Dictionary<string, string>(StringComparer.Ordinal);
            if (messages.TryGetValue(OcarinaMenu, out var ocarina))
            {
                foreach (var (label, text) in Msbt(ocarina))
                    ocarinaWords.TryAdd(label, text);
                for (var i = 0; ocarinaWords.TryGetValue($"{SongPrefix}{i:00}", out var title); i++)
                    songs.Add(title);
            }
            else
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {OcarinaMenu}; songs keep the score book's order unpaired");
            string? played = null;
            if (messages.TryGetValue(OcarinaEvent, out var ocarinaEvent))
                played = Msbt(ocarinaEvent, true).Where(p => p.label == PlayedLabel).Select(p => p.text).FirstOrDefault(t => t.Contains(Value));
            if (played is null)
                _log.Write($"Names: {Path.GetFileName(mals)} holds no {OcarinaEvent} {PlayedLabel} naming a song; a recognized song is announced in the companion's words");
            var clerks = new Dictionary<(string, string), string>();
            var events = new Dictionary<string, IReadOnlyList<(string label, string text)>>(StringComparer.Ordinal);
            foreach (var (file, label) in _lines)
            {
                if (!events.TryGetValue(file, out var lines))
                    events[file] = lines = messages.TryGetValue(file, out var msbt) ? Msbt(msbt).ToList() : Array.Empty<(string, string)>();
                var text = lines.Where(p => p.label == label).Select(p => System.Text.RegularExpressions.Regex.Replace(string.Join(' ', p.text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), @"(?<=[.!?…])(?=[A-Za-z])", " ")).FirstOrDefault(t => t.Length > 0);
                if (text is null)
                    _log.Write($"Names: {Path.GetFileName(mals)} holds no {file} {label}; the clerk says it in the companion's words");
                else
                    clerks[(file, label)] = text;
            }
            _log.Write($"Names: {names.Count} display names, {places.Count} place names, {floors.Count} floor names, {quests.Count} quests and {songs.Count} song titles read from {Path.GetFileName(mals)}");
            return new Loaded(names, nicknames, places, locations, floors, quests, questMenu, songs, ocarinaWords, played, clerks);
        }
        catch (Exception e)
        {
            return Fail($"{e.GetType().Name}: {e.Message}");
        }
    }

    string Language(string folder)
    {
        var path = Path.Combine(folder, "language.txt");
        string? line = null;
        try
        {
            line = File.ReadLines(path).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
        }
        catch (Exception e)
        {
            _log.Write($"Names: could not read language.txt ({e.Message}); using {Fallback}");
            return Fallback;
        }
        if (line is not null && Languages.TryGetValue(line, out var code))
            return code;
        _log.Write($"Names: language {Quote(line)} in language.txt is not one the game lists; using {Fallback}");
        return Fallback;
    }

    Loaded Fail(string why)
    {
        _log.Write($"Names: no display names, showing raw ids: {why}");
        return Nothing;
    }

    static QuestWords Quest(byte[] msbt)
    {
        string? title = null;
        string? complete = null;
        var steps = new List<(string, string)>();
        foreach (var (label, text) in Msbt(msbt))
        {
            if (label.Contains(HintMarker, StringComparison.Ordinal))
                continue;
            if (label == TitleLabel)
                title = text;
            else if (label == CompleteLabel)
                complete = Paragraphs(text);
            else
                steps.Add((label, Paragraphs(text)));
        }
        var actions = new Dictionary<string, string>(StringComparer.Ordinal);
        var items = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (label, text) in Msbt(msbt, true))
        {
            if (label.IndexOf(ContentMarker, StringComparison.Ordinal) is > 0 and var item)
            {
                var row = NextText(text);
                if (row.Length == 0)
                    continue;
                if (!items.TryGetValue(label[..item], out var list))
                    items[label[..item]] = list = new List<string>();
                list.Add(row);
            }
            else if (label.EndsWith(HintMarker, StringComparison.Ordinal) && NextText(text) is { Length: > 0 } action)
                actions[label[..^HintMarker.Length]] = action;
        }
        var next = actions.ToDictionary(a => a.Key, a => new QuestNext(a.Value, items.GetValueOrDefault(a.Key) ?? new List<string>()), StringComparer.Ordinal);
        return new QuestWords(title, steps, complete, next);
    }

    static string NextText(string text) =>
        string.Join(" ", text.Replace("\r", "").Split('\n').Where(l => !l.Contains(Value)).Select(l => l.Trim()).Where(l => l.Trim(Highlight).Length > 0)).Trim();

    static string Paragraphs(string text) =>
        string.Join("\n\n", text.Replace("\r", "").Split("\n\n").Select(p => string.Join(" ", p.Split('\n').Select(l => l.Trim()))));

    static IEnumerable<(string label, string text)> Msbt(byte[] data, bool marked = false)
    {
        if (data.Length < 0x20 || Encoding.ASCII.GetString(data, 0, 8) != "MsgStdBn")
            throw new InvalidDataException("not an MSBT");
        if (data[8] != 0xFF || data[9] != 0xFE || data[0xC] != 0)
            throw new InvalidDataException("an MSBT that is not little-endian UTF-8");
        var sections = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0xE));
        var labels = new List<(string, int)>();
        var texts = new List<string>();
        var offset = 0x20;
        for (var s = 0; s < sections && offset + 16 <= data.Length; s++)
        {
            var magic = Encoding.ASCII.GetString(data, offset, 4);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
            var body = data.AsSpan(offset + 16, size);
            if (magic == "LBL1")
                Labels(body, labels);
            else if (magic == "TXT2")
                Texts(body, texts, marked);
            offset += 16 + (size + 15) / 16 * 16;
        }
        foreach (var (label, index) in labels.OrderBy(l => l.Item2))
            if (index >= 0 && index < texts.Count)
                yield return (label, texts[index]);
    }

    static void Labels(ReadOnlySpan<byte> body, List<(string, int)> labels)
    {
        var groups = (int)BinaryPrimitives.ReadUInt32LittleEndian(body);
        for (var g = 0; g < groups; g++)
        {
            var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(4 + g * 8)..]);
            var at = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(8 + g * 8)..]);
            for (var i = 0; i < count; i++)
            {
                var length = body[at];
                var name = Encoding.UTF8.GetString(body.Slice(at + 1, length));
                var index = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(at + 1 + length)..]);
                labels.Add((name, index));
                at += 1 + length + 4;
            }
        }
    }

    static void Texts(ReadOnlySpan<byte> body, List<string> texts, bool marked)
    {
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(body);
        for (var i = 0; i < count; i++)
        {
            var from = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(4 + i * 4)..]);
            var to = i + 1 < count ? (int)BinaryPrimitives.ReadUInt32LittleEndian(body[(8 + i * 4)..]) : body.Length;
            texts.Add(Strip(body[from..to], marked));
        }
    }

    static string Strip(ReadOnlySpan<byte> text, bool marked)
    {
        var clean = new List<byte>(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var b = text[i];
            if (b == 0)
                break;
            if (b == 0x0E && i + 7 <= text.Length)
            {
                var group = BinaryPrimitives.ReadUInt16LittleEndian(text[(i + 1)..]);
                if (marked && group == HighlightGroup && BinaryPrimitives.ReadUInt16LittleEndian(text[(i + 3)..]) == HighlightType)
                    clean.Add((byte)Highlight);
                else if (marked && group == ValueGroup)
                    clean.Add((byte)Value);
                i += 7 + BinaryPrimitives.ReadUInt16LittleEndian(text[(i + 5)..]);
                continue;
            }
            if (b == 0x0F)
            {
                i += 5;
                continue;
            }
            clean.Add(b);
            i++;
        }
        return Encoding.UTF8.GetString(clean.ToArray()).Trim();
    }

    static string Quote(string? value) => value is null ? "(none)" : $"\"{value}\"";
}
