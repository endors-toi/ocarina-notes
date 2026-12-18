namespace OcarinaNotes;

public sealed class QuizBank
{
    public const string Hand = "hand";
    public const string ItemName = "item-name";
    public const string ItemPick = "item-pick";
    public const string ItemSay = "item-say";
    public const string MapPlace = "map";
    public const string PhotoPlace = "photo";
    public const string StoryStep = "step";
    public const string ClosePick = "close-pick";
    public const string CloseName = "close-name";
    public const string CloseSay = "close-say";
    public const string MapPart = "map-part";
    public const string FloorOf = "floor";
    public const string PhotoPart = "photo-part";
    public static readonly string[] Sources = { Hand, ItemName, ItemPick, ItemSay, MapPlace, PhotoPlace, StoryStep, ClosePick, CloseName, CloseSay, MapPart, FloorOf, PhotoPart };
    const int Wrong = 3;
    const int LongestStep = 280;
    const string After = "_IsAfter_";
    const double IconZoom = 0.45;
    const double MapZoom = 0.4;
    const double PhotoZoom = 0.35;

    readonly MessageNames _names;
    readonly MapCatalog _maps;
    readonly Uploads _uploads;
    readonly MapSync _sync;

    public QuizBank(MessageNames names, MapCatalog maps, Uploads uploads, MapSync sync)
    {
        _names = names;
        _maps = maps;
        _uploads = uploads;
        _sync = sync;
    }

    public static double HandShare(QuizLevel level) => level == QuizLevel.Master ? 0.5 : 0;

    public IReadOnlyList<QuizQuestion> Eligible(QuizLevel level, StudioAssets? studio, bool reachedOnly)
    {
        var maps = _maps.Current;
        var gate = reachedOnly ? QuizGate.Reached(_sync, maps) : QuizGate.Everything;
        var looks = QuizLooks.Of(studio);
        var questions = new List<QuizQuestion>();
        questions.AddRange(Written(level, studio, looks));
        switch (level)
        {
            case QuizLevel.Egg:
                questions.AddRange(Items(studio, looks, gate));
                questions.AddRange(Photos(maps, gate, QuizLevel.Egg, PhotoPlace, 0, "Where was this photo taken?"));
                break;
            case QuizLevel.Cucco:
                questions.AddRange(MapsOf(maps, gate, QuizLevel.Cucco, MapPlace, 0, "Which place is this map of?"));
                questions.AddRange(Steps(gate));
                break;
            default:
                questions.AddRange(Close(studio, looks, gate));
                questions.AddRange(MapsOf(maps, gate, QuizLevel.Master, MapPart, MapZoom, "Which place is this part of a map from?"));
                questions.AddRange(Floors(maps));
                questions.AddRange(Photos(maps, gate, QuizLevel.Master, PhotoPart, PhotoZoom, "A close-up of one of your photos. Where was it taken?"));
                break;
        }
        return questions.Where(q => gate.Met(q) && (q.Picture is null || QuizPictures.Available(q.Picture, studio, maps, _uploads))
            && q.Answers.All(a => a.Art is null || QuizPictures.Available(a.Art, studio, maps, _uploads))).ToList();
    }

    public static IReadOnlyDictionary<string, int> Count(IEnumerable<QuizQuestion> questions)
    {
        var counts = Sources.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
        foreach (var question in questions)
            counts[question.Source]++;
        return counts;
    }

    IEnumerable<QuizQuestion> Written(QuizLevel level, StudioAssets? studio, QuizLooks? looks)
    {
        foreach (var entry in QuizWords.Questions)
        {
            if (entry.Level != level)
                continue;
            if (entry.Shape == QuizShape.FourPictures && (looks is null || !looks.Apart(entry.Answers)))
                continue;
            var answers = new List<QuizAnswer>();
            for (var i = 0; i < entry.Answers.Length; i++)
            {
                var needs = entry.AnswerNeeds is { } all && i < all.Length && all[i] is { } own ? own : QuizNeeds.None;
                if (entry.Shape == QuizShape.FourPictures)
                {
                    var art = new QuizArt(QuizArtKind.Icon, entry.Answers[i]);
                    answers.Add(new QuizAnswer(QuizPictures.Stamp(art, studio)?.Display ?? entry.Answers[i], art, needs));
                }
                else
                    answers.Add(new QuizAnswer(entry.Answers[i], null, needs));
            }
            yield return new QuizQuestion($"{Hand}:{entry.N}", Hand, entry.Level, entry.Shape, entry.Prompt, entry.Picture, answers, entry.Right, entry.Needs);
        }
    }

    static List<StudioStamp> Named(StudioAssets? studio) =>
        studio?.Family(StudioArt.ItemFamily)?.Stamps
            .Where(s => s.Display != s.Name && s.Display.Length > 0)
            .GroupBy(s => s.Display, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => g.First())
            .ToList() ?? new List<StudioStamp>();

    static List<StudioStamp> Unlike(StudioStamp item, IReadOnlyList<StudioStamp> pool, int count, QuizLooks looks)
    {
        var chosen = new List<StudioStamp>();
        foreach (var other in Pick(pool, pool.Count))
        {
            if (chosen.Count == count)
                break;
            if (!looks.Same(item.Name, other.Name) && chosen.All(c => !looks.Same(c.Name, other.Name)))
                chosen.Add(other);
        }
        return chosen;
    }

    IEnumerable<QuizQuestion> Items(StudioAssets? studio, QuizLooks? looks, QuizGate gate)
    {
        var items = Named(studio);
        if (looks is null || items.Count <= Wrong || !gate.Met(QuizNeeds.Unknown))
            yield break;
        foreach (var item in items)
        {
            var others = Unlike(item, items, Wrong, looks);
            if (others.Count < Wrong)
                continue;
            var art = new QuizArt(QuizArtKind.Icon, item.Name);
            yield return new QuizQuestion($"{ItemName}:{item.Name}", ItemName, QuizLevel.Egg, QuizShape.FourText, "What is this item?", art,
                others.Prepend(item).Select(s => new QuizAnswer(s.Display, null, QuizNeeds.Unknown)).ToList(), 0, QuizNeeds.Unknown);
            yield return new QuizQuestion($"{ItemPick}:{item.Name}", ItemPick, QuizLevel.Egg, QuizShape.FourPictures, $"Which of these items is called {item.Display}?", null,
                others.Prepend(item).Select(s => new QuizAnswer(s.Display, new QuizArt(QuizArtKind.Icon, s.Name), QuizNeeds.Unknown)).ToList(), 0, QuizNeeds.Unknown);
            var shown = Random.Shared.Next(2) == 0 ? item : others[0];
            yield return new QuizQuestion($"{ItemSay}:{item.Name}:{shown.Name}", ItemSay, QuizLevel.Egg, QuizShape.Statement, $"This item is called {shown.Display}.", art,
                Statement(), shown == item ? 0 : 1, QuizNeeds.Unknown);
        }
    }

    IEnumerable<QuizQuestion> Close(StudioAssets? studio, QuizLooks? looks, QuizGate gate)
    {
        var items = Named(studio);
        if (looks is null || items.Count <= Wrong || !gate.Met(QuizNeeds.Unknown))
            yield break;
        foreach (var item in items)
        {
            var near = looks.Nearest(item, items, Wrong);
            if (near.Count < Wrong)
                continue;
            var art = new QuizArt(QuizArtKind.Icon, item.Name);
            yield return new QuizQuestion($"{ClosePick}:{item.Name}", ClosePick, QuizLevel.Master, QuizShape.FourPictures, $"Which of these items is called {item.Display}?", null,
                near.Prepend(item).Select(s => new QuizAnswer(s.Display, new QuizArt(QuizArtKind.Icon, s.Name), QuizNeeds.Unknown)).ToList(), 0, QuizNeeds.Unknown);
            yield return new QuizQuestion($"{CloseName}:{item.Name}", CloseName, QuizLevel.Master, QuizShape.FourText, "Which item is this a close-up of?", art.Part(IconZoom),
                near.Prepend(item).Select(s => new QuizAnswer(s.Display, null, QuizNeeds.Unknown)).ToList(), 0, QuizNeeds.Unknown);
            var shown = Random.Shared.Next(2) == 0 ? item : near[0];
            yield return new QuizQuestion($"{CloseSay}:{item.Name}:{shown.Name}", CloseSay, QuizLevel.Master, QuizShape.Statement, $"This item is called {shown.Display}.", art,
                Statement(), shown == item ? 0 : 1, QuizNeeds.Unknown);
        }
    }

    IEnumerable<QuizQuestion> MapsOf(MapCatalogData? maps, QuizGate gate, QuizLevel level, string source, double zoom, string prompt)
    {
        if (maps is null)
            yield break;
        var named = maps.Areas.Where(a => !a.ListOnly)
            .Select(a => (Area: a, Name: AreaName(a)))
            .Where(p => p.Name is not null)
            .GroupBy(p => p.Name!, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.First().Area, Name: g.Key))
            .ToList();
        foreach (var (area, name) in named)
        {
            var pool = named.Where(o => o.Area.IsDungeon == area.IsDungeon && o.Area != area && gate.Met(QuizNeeds.Area + o.Area.Label)).ToList();
            if (pool.Count < Wrong)
                continue;
            var arts = area.IsDungeon
                ? area.Floors.Where(f => f.Texture is not null).Select(f => new QuizArt(QuizArtKind.Map, area.Label, f.Token)).ToList()
                : area.Ages.Count > 0 ? new List<QuizArt> { new(QuizArtKind.Map, area.Label) } : new List<QuizArt>();
            foreach (var whole in arts)
            {
                var art = zoom > 0 ? whole.Part(zoom) : whole;
                var answers = Pick(pool, Wrong).Select(o => new QuizAnswer(o.Name, null, QuizNeeds.Area + o.Area.Label))
                    .Prepend(new QuizAnswer(name, null, QuizNeeds.Area + area.Label)).ToList();
                var id = art.Floor is null ? $"{source}:{area.Label}" : $"{source}:{area.Label}:{art.Floor}";
                yield return new QuizQuestion(id, source, level, QuizShape.FourText, prompt, art, answers, 0, QuizNeeds.Area + area.Label);
            }
        }
    }

    IEnumerable<QuizQuestion> Floors(MapCatalogData? maps)
    {
        if (maps is null)
            yield break;
        foreach (var area in maps.Areas.Where(a => a.IsDungeon && !a.ListOnly))
        {
            if (AreaName(area) is not { } name)
                continue;
            var floors = area.Floors.Where(f => f.Texture is not null)
                .Select(f => (Floor: f, Name: _names.Floor(f.FloorNum)))
                .Where(f => f.Name is not null)
                .GroupBy(f => f.Name!, StringComparer.CurrentCultureIgnoreCase)
                .Select(g => (g.First().Floor, Name: g.Key))
                .OrderBy(f => f.Floor.FloorNum)
                .ToList();
            if (floors.Count < 2)
                continue;
            var shape = floors.Count > Wrong ? QuizShape.FourText : QuizShape.TwoText;
            var wrong = shape == QuizShape.FourText ? Wrong : 1;
            for (var i = 0; i < floors.Count; i++)
            {
                var here = i;
                var others = Enumerable.Range(0, floors.Count).Where(j => j != here).OrderBy(j => Math.Abs(j - here)).ThenBy(_ => Random.Shared.Next()).Take(wrong)
                    .Select(j => new QuizAnswer(floors[j].Name)).ToList();
                yield return new QuizQuestion($"{FloorOf}:{area.Label}:{floors[i].Floor.Token}", FloorOf, QuizLevel.Master, shape, $"Which floor of {name} is this map of?",
                    new QuizArt(QuizArtKind.Map, area.Label, floors[i].Floor.Token), others.Prepend(new QuizAnswer(floors[i].Name)).ToList(), 0, QuizNeeds.Area + area.Label);
            }
        }
    }

    IEnumerable<QuizQuestion> Photos(MapCatalogData? maps, QuizGate gate, QuizLevel level, string source, double zoom, string prompt)
    {
        var photos = _uploads.List()
            .Where(u => UploadKind.Of(u) == UploadType.Image)
            .Select(u => (Upload: u, Place: PhotoPlaces.Of(u.Id)))
            .Where(p => !string.IsNullOrWhiteSpace(p.Place))
            .ToList();
        if (photos.Count == 0)
            yield break;
        var places = photos.Select(p => p.Place!).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        var areas = maps?.Areas.Where(a => !a.ListOnly)
            .Select(a => (Area: a, Name: AreaName(a)))
            .Where(p => p.Name is not null && gate.Met(QuizNeeds.Area + p.Area.Label))
            .ToList() ?? new();
        foreach (var (upload, place) in photos)
        {
            var wrong = Pick(places.Where(p => !Alike(p, place!)).ToList(), Wrong).Select(p => new QuizAnswer(p)).ToList();
            foreach (var (area, name) in Pick(areas, areas.Count))
            {
                if (wrong.Count >= Wrong)
                    break;
                if (!Alike(name!, place!) && wrong.All(w => !Alike(w.Text, name!)))
                    wrong.Add(new QuizAnswer(name!, null, QuizNeeds.Area + area.Label));
            }
            if (wrong.Count < Wrong)
                continue;
            var art = new QuizArt(QuizArtKind.Photo, upload.Id);
            yield return new QuizQuestion($"{source}:{upload.Id}", source, level, QuizShape.FourText, prompt,
                zoom > 0 ? art.Part(zoom) : art, wrong.Prepend(new QuizAnswer(place!)).ToList(), 0, QuizNeeds.None);
        }
    }

    IEnumerable<QuizQuestion> Steps(QuizGate gate)
    {
        var quests = new List<(string Id, string Title)>();
        foreach (var (_, name) in ProgressNames.Episode)
            if (name.IndexOf(After, StringComparison.Ordinal) is > 0 and var at && !quests.Any(q => q.Id == name[..at])
                && _names.Quest(name[..at]) is { Title: { Length: > 0 } title })
                quests.Add((name[..at], title));
        foreach (var (id, title) in quests)
        {
            var pool = quests.Where(q => q.Id != id && !Alike(q.Title, title) && gate.Met(QuizNeeds.Quest + q.Id)).ToList();
            if (pool.Count < Wrong || _names.Quest(id) is not { } words)
                continue;
            foreach (var (label, text) in words.Steps)
            {
                var step = $"{id}{After}{label}_Exp";
                if (text.Length == 0 || text.Length > LongestStep || !QuizGate.IsStep(step) || ProgressNames.Episode.All(e => e.Name != step)
                    || text.Contains(title, StringComparison.CurrentCultureIgnoreCase))
                    continue;
                var answers = Pick(pool, Wrong).Select(q => new QuizAnswer(q.Title, null, QuizNeeds.Quest + q.Id))
                    .Prepend(new QuizAnswer(title, null, QuizNeeds.Quest + id)).ToList();
                yield return new QuizQuestion($"{StoryStep}:{step}", StoryStep, QuizLevel.Cucco, QuizShape.FourText,
                    $"“{text}”\nWhich story quest is this step from?", null, answers, 0, QuizNeeds.Step + step);
            }
        }
    }

    string? AreaName(MapArea area) => _names.Location(area.Label) ?? _names.Place(area.Stages.FirstOrDefault() ?? area.Label);

    static IReadOnlyList<QuizAnswer> Statement() => new[] { new QuizAnswer("✓"), new QuizAnswer("X") };

    static bool Alike(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.CurrentCultureIgnoreCase);

    static List<T> Pick<T>(IReadOnlyList<T> pool, int count) => pool.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();
}
