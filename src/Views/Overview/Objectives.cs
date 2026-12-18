using System.Globalization;

namespace OcarinaNotes;

public enum ObjectiveKind
{
    Story,
    Sidequest,
    Gossip,
    Area,
    Deposit
}

public sealed record Objective(ObjectiveKind Kind, string Text, string Detail, int? Quest = null, int? Area = null)
{
    public bool Prompt => Kind == ObjectiveKind.Gossip && Quest is null;
}

public static class Objectives
{
    public const int PerKind = 3;
    const string Choose = "Choose a Gossip Quest";
    const string DepositText = "A deposit can be made";
    const string DepositDetail = "The bazaar's clerk sends Link's rupees to ZELDA NOTES Co.";

    public static IReadOnlyList<Objective> Build(GossipState gossip, int? offered, IReadOnlyList<QuestState>? story, MapCatalogData? catalog, ItemFlags? flags, int? linkArea,
        Func<MapArea, string> areaName)
    {
        var objectives = new List<Objective>();
        if (story is not null)
        {
            foreach (var thread in story.Where(q => q.Open && !q.Complete && !q.Side).Take(PerKind))
                objectives.Add(new Objective(ObjectiveKind.Story, thread.Title, StoryDetail(thread)));
            foreach (var thread in story.Where(q => q.Open && !q.Complete && q.Side).Take(PerKind))
                objectives.Add(new Objective(ObjectiveKind.Sidequest, thread.Title, StoryDetail(thread)));
        }

        if (gossip.Active is { } active && !gossip.Done.ContainsKey(active) && GossipQuests.Quest(active) is { } quest)
        {
            var detail = GossipDetail(quest);
            if (gossip.Hints.GetValueOrDefault(active) is > 0 and var hints)
                detail += $" · {hints} of {GossipQuests.HintCount} hints";
            objectives.Add(new Objective(ObjectiveKind.Gossip, quest.Title, detail, active));
        }
        else if (gossip.Done.Count < GossipTable.Quests.Length)
            objectives.Add(new Objective(ObjectiveKind.Gossip, Choose, $"{gossip.Done.Count.ToString(CultureInfo.CurrentCulture)} of {GossipTable.Quests.Length} completed"));
        if (offered is { } offer && offer != gossip.Active && !gossip.Done.ContainsKey(offer) && GossipQuests.Quest(offer) is { } next)
            objectives.Add(new Objective(ObjectiveKind.Gossip, next.Title, GossipDetail(next), offer));

        if (catalog is not null && flags is not null)
        {
            var none = new HashSet<int>();
            var areas = new List<(Objective Objective, double Share, int Missed, int Order)>();
            for (var i = 0; i < catalog.Areas.Count; i++)
            {
                var area = catalog.Areas[i];
                if (area.Index == linkArea || LinkWatch.Visited(area, flags) != true)
                    continue;
                var completion = LinkWatch.Completion(area, flags, none);
                if (completion.Missed <= 0)
                    continue;
                var share = completion.Done / (double)(completion.Done + completion.Missed);
                var percent = (int)Math.Floor(share * 100);
                areas.Add((new Objective(ObjectiveKind.Area, areaName(area), $"{percent}% complete · {Missing(completion)} remaining", null, area.Index), share, completion.Missed, i));
            }
            objectives.AddRange(areas.OrderByDescending(a => a.Share).ThenBy(a => a.Missed).ThenBy(a => a.Order).Take(PerKind).Select(a => a.Objective));
        }
        return objectives;
    }

    public static Objective? Deposit(Wallet? wallet, DateTime now) =>
        wallet is not null && (wallet.NextDeposit is not { } next || next <= now) ? new Objective(ObjectiveKind.Deposit, DepositText, DepositDetail) : null;

    public static string GossipKind(GossipQuest quest) => quest.IsStone ? $"Gossip Stone · {quest.Action}" : "Landmark";

    static string GossipDetail(GossipQuest quest) => $"{GossipKind(quest)} · {LinkWatch.Plural(quest.Points, "point", "points")}";

    public static string Summary(IReadOnlyList<Objective> objectives) =>
        $"{objectives.Count} objective{(objectives.Count == 1 ? "" : "s")} ({string.Join(", ", objectives.Select(o => o.Kind))})";

    static string StoryDetail(QuestState quest)
    {
        if (quest.Words.Count > 0)
            return quest.Words[^1];
        return quest.Steps == 0 ? "" : $"{quest.Reached} of {quest.Steps} steps reached";
    }

    static string Missing(PlaceCompletion completion) =>
        string.Join(" · ", LinkWatch.Counted
            .Where(kind => completion.MissedByKind.GetValueOrDefault(kind) > 0)
            .Select(kind => LinkWatch.Plural(completion.MissedByKind[kind], LinkWatch.KindOne(kind), LinkWatch.KindPlural(kind))));
}
