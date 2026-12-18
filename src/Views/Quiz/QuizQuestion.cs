using System.Drawing.Drawing2D;

namespace OcarinaNotes;

public enum QuizLevel
{
    Egg,
    Cucco,
    Master
}

public enum QuizShape
{
    FourText,
    FourPictures,
    TwoText,
    Statement
}

public enum QuizArtKind
{
    Icon,
    Song,
    Boss,
    Map,
    Photo
}

public sealed record QuizArt(QuizArtKind Kind, string Key, string? Floor = null, double Zoom = 0, int Seed = 0)
{
    public QuizArt Part(double zoom) => this with { Zoom = zoom, Seed = Random.Shared.Next() };
}

public sealed record QuizAnswer(string Text, QuizArt? Art = null, string Needs = QuizNeeds.None);

public sealed record QuizQuestion(string Id, string Source, QuizLevel Level, QuizShape Shape, string Prompt, QuizArt? Picture, IReadOnlyList<QuizAnswer> Answers, int Right, string Needs);

public sealed record QuizEntry(int N, QuizLevel Level, QuizShape Shape, string Prompt, QuizArt? Picture, string[] Answers, int Right, string Needs, string?[]? AnswerNeeds);

public sealed record QuizAsking(QuizQuestion Question, IReadOnlyList<QuizAnswer> Answers, int Right, int Number)
{
    public static QuizAsking Of(QuizQuestion question, int number)
    {
        if (question.Shape == QuizShape.Statement)
            return new QuizAsking(question, question.Answers, question.Right, number);
        var order = Enumerable.Range(0, question.Answers.Count).OrderBy(_ => Random.Shared.Next()).ToArray();
        return new QuizAsking(question, order.Select(i => question.Answers[i]).ToList(), Array.IndexOf(order, question.Right), number);
    }
}

public static class QuizNeeds
{
    public const string None = "none";
    public const string Unknown = "unknown";
    public const string Area = "area:";
    public const string Step = "step:";
    public const string Song = "song:";
    public const string Quest = "quest:";
}

public sealed class QuizGate
{
    const string After = "_IsAfter_";
    const string Expression = "_Exp";
    const string Ready = "Ready";
    const string Completed = "_IsCompleted_Exp";

    readonly bool _open;
    readonly MapCatalogData? _maps;
    readonly ItemFlags? _flags;
    readonly byte[]? _episode;
    readonly byte[]? _score;

    QuizGate(bool open, MapCatalogData? maps, ItemFlags? flags, byte[]? episode, byte[]? score)
    {
        _open = open;
        _maps = maps;
        _flags = flags;
        _episode = episode;
        _score = score;
    }

    public static QuizGate Everything { get; } = new(true, null, null, null, null);

    public static QuizGate Reached(MapSync sync, MapCatalogData? maps)
    {
        var lists = GameProgress.Lists(sync);
        return new QuizGate(false, maps, sync.Game.Flags(), lists?.List(Quests.List), lists?.List(Quests.SongList));
    }

    public bool Met(string needs)
    {
        if (_open || needs == QuizNeeds.None)
            return true;
        if (needs.StartsWith(QuizNeeds.Area, StringComparison.Ordinal))
        {
            var label = needs[QuizNeeds.Area.Length..];
            return _maps?.Areas.FirstOrDefault(a => a.Label == label) is { } area && LinkWatch.Visited(area, _flags) == true;
        }
        if (needs.StartsWith(QuizNeeds.Step, StringComparison.Ordinal))
            return Bit(_episode, ProgressNames.Episode, needs[QuizNeeds.Step.Length..]);
        if (needs.StartsWith(QuizNeeds.Song, StringComparison.Ordinal))
            return Bit(_score, ProgressNames.OcarinaScore, needs[QuizNeeds.Song.Length..]);
        if (needs.StartsWith(QuizNeeds.Quest, StringComparison.Ordinal))
        {
            var quest = needs[QuizNeeds.Quest.Length..];
            return ProgressNames.Episode.Any(e => Opens(quest, e.Name) && _episode is not null && GameProgress.Bit(_episode, e.Bit));
        }
        return false;
    }

    public bool Met(QuizQuestion question) => Met(question.Needs) && question.Answers.All(a => Met(a.Needs));

    static bool Opens(string quest, string name) =>
        name.StartsWith(quest + After, StringComparison.Ordinal) && name.EndsWith(Expression, StringComparison.Ordinal) || name == quest + Completed;

    public static bool IsStep(string name) =>
        name.IndexOf(After, StringComparison.Ordinal) > 0 && name.EndsWith(Expression, StringComparison.Ordinal) && !name.EndsWith(After + Ready + Expression, StringComparison.Ordinal);

    static bool Bit(byte[]? list, (int Bit, string Name)[] table, string name) =>
        list is not null && table.Any(e => e.Name == name && GameProgress.Bit(list, e.Bit));
}
