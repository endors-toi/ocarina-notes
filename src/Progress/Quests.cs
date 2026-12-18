namespace OcarinaNotes;

public sealed record QuestNext(string Text, IReadOnlyList<string> Items);

public sealed record QuestWords(string? Title, IReadOnlyList<(string Label, string Text)> Steps, string? Complete, IReadOnlyDictionary<string, QuestNext> Next);

public sealed record QuestState(string Id, string Title, bool Open, bool Complete, int Reached, int Steps, IReadOnlyList<string> Words, string? Ending, bool Side, QuestNext? Next);

public sealed record SongState(string Id, string Name, int Icon, bool Learned);

public static class Quests
{
    public const string List = "episode";
    public const string SongList = "ocarina_score";
    public const string Unopened = "???";
    public const string Finished = "Complete";
    const string After = "_IsAfter_";
    const string Expression = "_Exp";
    const string Completed = "_IsCompleted_Exp";
    const string Ready = "Ready";
    const string UnopenedLabel = "Title_Unopen";
    const string FinishedLabel = "Info_Complete";
    const string SidePrefix = "SubEvent_";
    static readonly HashSet<string> Sides = new(StringComparer.Ordinal) { "Get_Epona", "Meet_GreatFairy" };

    sealed record Quest(string Id, int? Ready, int? Complete, IReadOnlyList<(int Bit, string Step)> Steps);

    static readonly IReadOnlyList<Quest> All = Build();
    static readonly HashSet<string> Raw = new(StringComparer.Ordinal);

    public static int CompletionCount => All.Count(q => q.Complete is not null);

    public static IEnumerable<(string Id, int Bit)> Completions => All.Where(q => q.Complete is not null).Select(q => (q.Id, q.Complete!.Value));

    static IReadOnlyList<Quest> Build()
    {
        var order = new List<string>();
        var ready = new Dictionary<string, int>(StringComparer.Ordinal);
        var complete = new Dictionary<string, int>(StringComparer.Ordinal);
        var steps = new Dictionary<string, List<(int, string)>>(StringComparer.Ordinal);
        foreach (var (bit, name) in ProgressNames.Episode)
        {
            string quest;
            if (name.EndsWith(Completed, StringComparison.Ordinal))
            {
                quest = name[..^Completed.Length];
                complete[quest] = bit;
            }
            else if (name.IndexOf(After, StringComparison.Ordinal) is > 0 and var at && name.EndsWith(Expression, StringComparison.Ordinal))
            {
                quest = name[..at];
                var step = name[(at + After.Length)..^Expression.Length];
                if (step == Ready)
                    ready[quest] = bit;
                else
                {
                    if (!steps.TryGetValue(quest, out var list))
                        steps[quest] = list = new List<(int, string)>();
                    list.Add((bit, step));
                }
            }
            else
                continue;
            if (!order.Contains(quest))
                order.Add(quest);
        }
        return order.Select(id => new Quest(
            id,
            ready.TryGetValue(id, out var r) ? r : null,
            complete.TryGetValue(id, out var c) ? c : null,
            steps.GetValueOrDefault(id) ?? new List<(int, string)>())).ToList();
    }

    public static string? Check()
    {
        foreach (var (name, table) in new[] { (List, ProgressNames.Episode), (SongList, ProgressNames.OcarinaScore) })
        {
            if (table.GroupBy(e => e.Bit).FirstOrDefault(g => g.Count() > 1) is { } repeated)
                return $"the {name} table names bit {repeated.Key} more than once";
            if (table.Any(e => string.IsNullOrWhiteSpace(e.Name)))
                return $"the {name} table has an empty name at bit {table.First(e => string.IsNullOrWhiteSpace(e.Name)).Bit}";
            if (table.Any(e => e.Bit < 0 || e.Bit >= (MapSync.ListBytes(name) ?? 0) * 8))
                return $"the {name} table names a bit past the list's {MapSync.ListBytes(name)} bytes";
        }
        return null;
    }

    public static string UnopenedTitle(MessageNames names) => names.QuestMenuText(UnopenedLabel) is { Length: > 0 } text ? text : Unopened;

    public static string FinishedText(MessageNames names) => names.QuestMenuText(FinishedLabel) is { Length: > 0 } text ? text : Finished;

    public static IReadOnlyList<QuestState> Read(byte[] episode, MessageNames names, Logger log)
    {
        var states = new List<QuestState>();
        foreach (var quest in All)
        {
            var words = names.Quest(quest.Id);
            var complete = quest.Complete is { } c && GameProgress.Bit(episode, c);
            var reached = quest.Steps.Where(s => GameProgress.Bit(episode, s.Bit)).ToList();
            var open = complete || reached.Count > 0 || (quest.Ready is { } r && GameProgress.Bit(episode, r));
            var title = words?.Title;
            if (open && string.IsNullOrEmpty(title))
            {
                lock (Raw)
                    if (Raw.Add(quest.Id))
                        log.Write($"Threads of Time: quest {quest.Id} has no title in the game's messages; shown by its id");
                title = quest.Id;
            }
            var shown = new List<string>();
            string? latest = null;
            if (words is not null)
                foreach (var (label, text) in words.Steps)
                    if (text.Length > 0 && reached.Any(s => s.Step == label))
                    {
                        shown.Add(text);
                        latest = label;
                    }
            var next = !complete && latest is not null ? words!.Next.GetValueOrDefault(latest) : null;
            states.Add(new QuestState(quest.Id, title ?? quest.Id, open, complete, reached.Count, quest.Steps.Count, shown, complete ? words?.Complete : null,
                quest.Id.StartsWith(SidePrefix, StringComparison.Ordinal) || Sides.Contains(quest.Id), next));
        }
        return states;
    }

    public static IReadOnlyList<SongState> Songs(byte[] score, MessageNames names)
    {
        var titles = names.SongTitles;
        var songs = ProgressNames.OcarinaScore.Select(e =>
        {
            var name = names.Find(e.Name);
            var icon = name is null ? -1 : IndexOf(titles, name);
            return new SongState(e.Name, name ?? e.Name, icon, GameProgress.Bit(score, e.Bit));
        }).ToList();
        return songs.OrderBy(s => s.Icon < 0 ? int.MaxValue : s.Icon).ThenBy(s => ProgressNames.OcarinaScore.First(e => e.Name == s.Id).Bit).ToList();
    }

    public static int IndexOf(IReadOnlyList<string> titles, string name)
    {
        for (var i = 0; i < titles.Count; i++)
            if (string.Equals(titles[i], name, StringComparison.Ordinal))
                return i;
        return -1;
    }
}
