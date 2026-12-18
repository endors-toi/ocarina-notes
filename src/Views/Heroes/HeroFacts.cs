using System.Globalization;
using System.Numerics;

namespace OcarinaNotes;

public sealed record FactBar(string Label, double Value, string Text, bool Mine, bool Veiled);

public sealed record HeroFact(string Key, double Score, IReadOnlyList<(string Text, bool Strong)> Said, IReadOnlyList<(string Label, long Count)> Bins, int You, int Peak, string? Left, string? Right, IReadOnlyList<FactBar> Bars, double Scale, bool IsTime = false);

public static class HeroFacts
{
    const double Edge = 0.25;
    const double Most = 0.5;
    const double Near = 0.15;
    const int CrowdBins = 20;
    const int PaceBins = 6;
    const int Bands = 10;
    const int Shown = 5;
    const string Played = "playtime_total";

    sealed record TotalWords(string Id, string Many, string One, string? None, string? High, string? Low, string Unit = "");

    static readonly TotalWords[] Words =
    {
        new("defeat_total", "You've defeated *{0}* enemies", "You've defeated *1* enemy", null, "Hyrule's monsters have taken note.", "A gentle soul."),
        new("death_times", "You've fallen *{0}* times", "You've fallen just *once*", "You haven't fallen once", "Every fall is a lesson.", "The fairies are out of work."),
        new("rupee_total", "You've collected *{0}* rupees", "You've collected *1* rupee", null, "Business is booming.", "Travelling light."),
        new("npc_talked_count", "You've talked to *{0}* people", "You've talked to *1* person", null, "Quite the social hero, for one so quiet.", "You keep to yourself."),
        new("fishing_total", "You've gone fishing *{0}* times", "You've gone fishing *once*", "You haven't gone fishing yet", "The pond owner knows you by name.", null),
        new("mini_game_play_total", "You've played *{0}* minigames", "You've played *1* minigame", "You haven't played a minigame yet", "Never one to turn down a game.", null),
        new("ocarina_play_total", "You've played *{0}* songs on the ocarina", "You've played *1* song on the ocarina", null, "The ocarina hardly leaves your hands.", null),
        new("grass_cut_count_total", "You've cut grass *{0}* times", "You've cut grass *once*", null, "No blade of grass is safe.", "You let the grass grow."),
        new("pots_broken_total", "You've broken *{0}* pots", "You've broken *1* pot", "You haven't broken a single pot", "Hyrule's potters are working overtime.", "Hyrule's pottery thanks you."),
        new("z_targeting_total", "You've Z-targeted *{0}* times", "You've Z-targeted *once*", null, "Eyes always on the target.", null),
        new("jump_count_total", "You've jumped *{0}* times", "You've jumped *once*", null, "Gravity is more of a suggestion.", null),
        new("roll_count_total", "You've rolled *{0}* times", "You've rolled *once*", null, "Why walk when you can roll?", "You prefer to walk."),
        new("gossip_stone_access_total", "You've visited Gossip Stones *{0}* times", "You've visited a Gossip Stone *once*", "You haven't visited a Gossip Stone yet", "The stones have plenty to say about you.", null),
        new("underwater_time_total", "You've spent *{0} minutes* underwater", "You've spent *1 minute* underwater", null, "Practically a Zora.", "You keep your head above water.", " minutes"),
        new("stones_lifted_total", "You've lifted *{0}* rocks", "You've lifted *1* rock", null, "No rock left unturned.", null),
        new("sword_swing_count_total", "You've swung your sword *{0}* times", "You've swung your sword *once*", null, "Swing first, ask questions later.", "Every swing counts."),
        new("navi_talk_count_total", "You've talked with Navi *{0}* times", "You've talked with Navi *once*", "You haven't talked with Navi yet", "Hey! Listen! You did.", "You find your own way."),
        new("used_item_total", "You've used items *{0}* times", "You've used an item *once*", null, "Your pockets never rest.", null)
    };

    const double TimeBias = 0.3;
    const int TimeFacts = 3;
    const int TimeBins = 8;

    public static string Among(int percent) => $"at {percent}%";

    public static IReadOnlyList<HeroFact> Of(int percent, WorldCohort? cohort, WorldPublished published, IReadOnlyDictionary<string, long>? totals, IReadOnlyList<MilestoneRow> rows, bool veiled,
        IReadOnlyDictionary<string, long>? own = null, IReadOnlyList<Milestone>? milestones = null, bool timeFirst = false)
    {
        var facts = new List<HeroFact?>();
        var at = Among(percent);
        if (cohort?.Bucket is { N: > 0 } bucket)
        {
            facts.Add(Pace(bucket, totals, percent, at));
            foreach (var words in Words)
                facts.Add(Total(words, bucket, totals, at));
            facts.AddRange(Ratios(bucket, totals, at));
            facts.Add(Rarest(rows, at));
            facts.Add(Missing(rows, at, veiled));
        }
        if (own is { Count: > 0 } && milestones is { Count: > 0 })
            facts.AddRange(MilestoneFacts(published.Times, own, milestones, at));
        facts.Add(Crowd(published.Index.Heroes, percent));
        facts.Add(Trend(published.Buckets, Played, percent, 3600, (band, value) => $"The longest stretch of the adventure is *{band}*: heroes spend about *{Hours(value)}* there."));
        facts.Add(Trend(published.Buckets, "death_times", percent, 1, (band, value) => $"The roughest stretch of the adventure is *{band}*: heroes fall about *{Times(value)}* there."));
        var all = facts.OfType<HeroFact>();
        if (timeFirst)
            all = all.Select(f => f.IsTime ? f with { Score = Math.Min(1, f.Score + TimeBias) } : f);
        return all.OrderByDescending(f => f.Score).ThenByDescending(f => timeFirst && f.IsTime).ToList();
    }

    static IEnumerable<HeroFact> MilestoneFacts(WorldTimes times, IReadOnlyDictionary<string, long> own, IReadOnlyList<Milestone> milestones, string at)
    {
        var made = new List<HeroFact>();
        foreach (var milestone in milestones)
        {
            if (!own.TryGetValue(MilestoneTimes.Key(milestone.List, milestone.Bit), out var seconds) || times.Of(milestone.List, milestone.Bit) is not { N: > 0 } theirs)
                continue;
            var you = seconds / 3600.0;
            var them = theirs.Average / 3600.0;
            if (you <= 0 || them <= 0)
                continue;
            var verb = milestone.Kind switch { MilestoneKind.Song => "learned", MilestoneKind.Place => "reached", _ => "finished" };
            var text = $"You {verb} *{Name(milestone.Name)}* at *{Hours(you)}* of play. Heroes {at} took *{Hours(them)}*.";
            var gap = Math.Abs(Math.Log(you / them));
            var (bins, mine, peak) = Grouped(theirs.Counts, times.Edges, seconds / 60.0);
            if (bins.Count == 0)
                continue;
            made.Add(Said($"time:{milestone.List}:{milestone.Bit}", gap < 0.05 ? 0.2 : Math.Min(0.9, 0.2 + gap * 0.9), text, bins, mine, peak) with { IsTime = true });
        }
        return made.OrderByDescending(f => f.Score).Take(TimeFacts);
    }

    static string Minutes(double minutes) => minutes >= 60 ? Hours(minutes / 60) : $"{N(Math.Round(minutes))} min";

    static (IReadOnlyList<(string Label, long Count)> Bins, int You, int Peak) Grouped(IReadOnlyList<long> counts, IReadOnlyList<long> edges, double? youMinutes)
    {
        if (counts.Count == 0 || counts.Count != edges.Count)
            return (Array.Empty<(string, long)>(), -1, -1);
        var youBin = -1;
        if (youMinutes is { } m)
            for (var i = edges.Count - 1; i >= 0; i--)
                if (m >= edges[i])
                {
                    youBin = i;
                    break;
                }
        var nonzero = Enumerable.Range(0, counts.Count).Where(i => counts[i] > 0).ToList();
        if (nonzero.Count == 0)
            return (Array.Empty<(string, long)>(), -1, -1);
        var lo = youBin >= 0 ? Math.Min(nonzero[0], youBin) : nonzero[0];
        var hi = Math.Max(nonzero[^1], youBin);
        var step = Math.Max(1, (int)Math.Ceiling((hi - lo + 1) / (double)TimeBins));
        var bins = new List<(string, long)>();
        var you = -1;
        for (var start = lo; start <= hi; start += step)
        {
            long count = 0;
            for (var i = start; i < start + step && i < counts.Count; i++)
                count += counts[i];
            if (youBin >= start && youBin < start + step)
                you = bins.Count;
            bins.Add((Minutes(edges[start]), count));
        }
        var peak = bins.Select((b, i) => (b.Item2, i)).OrderByDescending(b => b.Item2).First().i;
        return (bins, you, peak);
    }

    public static IReadOnlyList<(string Text, bool Strong)> Runs(string text)
    {
        var runs = new List<(string, bool)>();
        var parts = text.Split('*');
        for (var i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0)
                runs.Add((parts[i], i % 2 == 1));
        return runs;
    }

    static HeroFact Said(string key, double score, string text, IReadOnlyList<(string, long)> bins, int you, int peak, string? left = null, string? right = null) =>
        new(key, score, Runs(text), bins, you, peak, left, right, Array.Empty<FactBar>(), 0);

    static HeroFact Listed(string key, double score, string text, IReadOnlyList<FactBar> bars, double scale) =>
        new(key, score, Runs(text), Array.Empty<(string, long)>(), -1, -1, null, null, bars, scale);

    static string Name(string name) => name.Replace("*", "");

    static string N(double value) =>
        value.ToString(Math.Abs(value) >= 100 || value == Math.Floor(value) ? "#,0" : "#,0.#", CultureInfo.CurrentCulture);

    static string Pct(double fraction) => Math.Clamp((int)Math.Round(fraction * 100), 1, 99).ToString(CultureInfo.CurrentCulture);

    static string Share(double fraction) => ((int)Math.Round(fraction * 100)).ToString(CultureInfo.CurrentCulture);

    static string Hours(double hours) => $"{hours.ToString(hours >= 10 ? "0" : "0.#", CultureInfo.CurrentCulture)} h";

    static string Times(double times) => times < 1.5 ? "once" : $"{N(Math.Round(times))} times";

    static string Every(double minutes) =>
        minutes >= 90 ? $"{(minutes / 60).ToString("0.#", CultureInfo.CurrentCulture)} hours" : Math.Round(minutes) <= 1 ? "minute" : $"{N(Math.Round(minutes))} minutes";

    static string Compact(double value) =>
        value >= 1_000_000 ? $"{(value / 1_000_000).ToString("0.#", CultureInfo.CurrentCulture)}M"
        : value >= 1000 ? $"{(value / 1000).ToString("0.#", CultureInfo.CurrentCulture)}k"
        : value >= 10 || value == Math.Floor(value) ? Math.Floor(value).ToString("0", CultureInfo.CurrentCulture)
        : value.ToString("0.#", CultureInfo.CurrentCulture);

    static int Log2Bin(long value) => value <= 0 ? 0 : Math.Min(47, 64 - BitOperations.LeadingZeroCount((ulong)value));

    static string BinLabel(int bin, int factor)
    {
        if (bin == 0)
            return "0";
        var low = (1L << (bin - 1)) / (double)factor;
        var high = ((1L << bin) - 1) / (double)factor;
        var a = Compact(low);
        var b = Compact(high);
        return a == b ? a : $"{a}–{b}";
    }

    static HeroFact? Total(TotalWords words, WorldBucket bucket, IReadOnlyDictionary<string, long>? totals, string at)
    {
        if (totals is null || !totals.TryGetValue(words.Id, out var raw) || bucket.Average(words.Id) is not { } sum)
            return null;
        var factor = Math.Max(1, PlayTotals.Find(words.Id)?.Factor ?? 1);
        var you = raw / (double)factor;
        var average = sum / factor;
        var n = bucket.N;
        var counts = bucket.TotalBins.GetValueOrDefault(words.Id);
        if (counts is null || counts.Sum() == 0)
            return null;
        var mine = Log2Bin(raw);
        var below = (counts.Take(mine).Sum() + counts.ElementAtOrDefault(mine) / 2.0) / n;
        string text;
        double score;
        if (raw == 0)
        {
            var have = n - counts[0];
            if (words.None is null || have <= 0)
                return null;
            text = $"{words.None}. *{Pct(have / (double)n)}%* of heroes {at} have.";
            score = 0.8 * have / n;
        }
        else
        {
            var lead = (Math.Round(you, 1) == 1 ? words.One : words.Many).Replace("{0}", N(you));
            var fewer = words.Unit.Length > 0 ? "less" : "fewer";
            var steady = $"{lead}. Right in step with heroes {at}, who averaged *{N(average)}{words.Unit}*.";
            if (n >= WorldPublished.Enough)
            {
                (text, score) = below >= 1 - Edge
                    ? ($"{lead}. That's more than *{Pct(below)}%* of heroes {at}.{Quip(words.High)}", below)
                    : below <= Edge
                        ? ($"{lead}. That's {fewer} than *{Pct(1 - below)}%* of heroes {at}.{Quip(words.Low)}", 1 - below)
                        : (steady, 0.2);
            }
            else if (average <= 0)
                (text, score) = ($"{lead}. No other hero {at} has, yet.{Quip(words.High)}", 0.7);
            else
            {
                var ratio = you / average;
                (text, score) = ratio >= 1.5
                    ? ($"{lead}. That's *{Ratio(ratio)}* the average hero {at}.{Quip(words.High)}", Math.Min(0.95, 0.5 + Math.Log(ratio) / 3))
                    : ratio <= 1 / 1.5
                        ? ($"{lead}. That's *{Pct(1 - ratio)}%* {fewer} than the average hero {at}.{Quip(words.Low)}", Math.Min(0.95, 0.5 + Math.Log(1 / ratio) / 3))
                        : (steady, 0.2);
            }
        }
        var lowest = Math.Min(mine, Array.FindIndex(counts, c => c > 0));
        var highest = Math.Max(mine, Array.FindLastIndex(counts, c => c > 0));
        var bins = new List<(string, long)>();
        for (var i = lowest; i <= highest; i++)
            bins.Add((BinLabel(i, factor), counts[i]));
        var peak = bins.Select((b, i) => (b.Item2, i)).OrderByDescending(b => b.Item2).First().i;
        return Said($"total:{words.Id}", score, text, bins, mine - lowest, peak);
    }

    static string Quip(string? quip) => quip is null ? "" : $" {quip}";

    static string Ratio(double ratio) =>
        Math.Abs(ratio - 2) < 0.05 ? "twice" : Math.Abs(ratio - 3) < 0.05 ? "three times" : $"{ratio.ToString("0.#", CultureInfo.CurrentCulture)} times";

    static IEnumerable<HeroFact?> Ratios(WorldBucket bucket, IReadOnlyDictionary<string, long>? totals, string at)
    {
        if (totals is null)
            yield break;
        double? Mine(string id) => totals.TryGetValue(id, out var v) && v > 0 ? v / (double)Math.Max(1, PlayTotals.Find(id)?.Factor ?? 1) : null;
        double? Theirs(string id) => bucket.Average(id) is > 0 and var v ? v / Math.Max(1, PlayTotals.Find(id)?.Factor ?? 1) : null;
        var hours = Mine(Played);
        var theirHours = Theirs(Played);
        var heroes = $"Heroes {at}";

        if (Mine("sword_swing_count_total") is { } swings && Mine("defeat_total") is { } foes && Theirs("sword_swing_count_total") is { } theirSwings && Theirs("defeat_total") is { } theirFoes)
        {
            var you = swings / foes;
            var them = theirSwings / theirFoes;
            yield return Versus("ratio:swings", you, them,
                $"It takes you *{N(Math.Round(you, 1))}* sword swings to defeat a foe. {heroes} need *{N(Math.Round(them, 1))}*.{Quip(you < them * (1 - Near) ? "Clean and efficient." : you > them * (1 + Near) ? "Better safe than sorry." : null)}",
                N(Math.Round(you, 1)), N(Math.Round(them, 1)), heroes);
        }
        if (hours is { } h && theirHours is { } th)
        {
            if (Mine("death_times") is { } deaths && Theirs("death_times") is { } theirDeaths)
            {
                var you = h * 60 / deaths;
                var them = th * 60 / theirDeaths;
                yield return Versus("ratio:falls", you, them,
                    $"You fall once every *{Every(you)}*. {heroes} fall once every *{Every(them)}*.{Quip(you > them * (1 + Near) ? "Steady hands." : you < them * (1 - Near) ? "Hyrule hits back." : null)}",
                    Every(you), Every(them), heroes);
            }
            if (Mine("rupee_total") is { } rupees && Theirs("rupee_total") is { } theirRupees)
            {
                var you = rupees / h;
                var them = theirRupees / th;
                yield return Versus("ratio:rupees", you, them,
                    $"You earn *{N(Math.Round(you))} rupees* an hour. {heroes} earn *{N(Math.Round(them))}*.{Quip(you > them * (1 + Near) ? "Business is good." : null)}",
                    N(Math.Round(you)), N(Math.Round(them)), heroes);
            }
            if (Mine("navi_talk_count_total") is { } navi && Theirs("navi_talk_count_total") is { } theirNavi)
            {
                var you = h * 60 / navi;
                var them = th * 60 / theirNavi;
                yield return Versus("ratio:navi", 1 / you, 1 / them,
                    $"You check in with Navi every *{Every(you)}*. {heroes} check in every *{Every(them)}*.{Quip(you < them * (1 - Near) ? "Hey! Listen!" : null)}",
                    Every(you), Every(them), heroes);
            }
        }
        if (Mine("roll_count_total") is { } rolls && Mine("jump_count_total") is { } jumps && Theirs("roll_count_total") is { } theirRolls && Theirs("jump_count_total") is { } theirJumps)
        {
            var you = rolls / jumps;
            var them = theirRolls / theirJumps;
            string Rolls(double v) => Math.Round(v, 1) == 1 ? "once" : $"{N(Math.Round(v, 1))} times";
            yield return Versus("ratio:rolls", you, them,
                $"For every jump, you roll *{Rolls(you)}*. {heroes} roll *{Rolls(them)}*.{Quip(you > them * (1 + Near) ? "Rolling is faster, after all." : null)}",
                N(Math.Round(you, 1)), N(Math.Round(them, 1)), heroes);
        }
    }

    static HeroFact Versus(string key, double you, double them, string text, string youText, string themText, string heroes)
    {
        var gap = Math.Abs(Math.Log(you / them));
        var score = gap < 0.05 ? 0.15 : Math.Min(0.9, gap * 0.9);
        var bars = new[] { new FactBar("You", you, youText, true, false), new FactBar(heroes, them, themText, false, false) };
        return Listed(key, score, text, bars, Math.Max(you, them));
    }

    static (string Did, string Kind) Verb(MilestoneKind kind) => kind switch
    {
        MilestoneKind.Song => ("learned", "a song"),
        MilestoneKind.Place => ("visited", "a place"),
        _ => ("played through", "a story beat")
    };

    static HeroFact? Rarest(IReadOnlyList<MilestoneRow> rows, string at)
    {
        var held = rows.Where(r => r.Have).OrderBy(r => r.Share).ThenBy(r => r.Milestone.Name, StringComparer.CurrentCulture).ToList();
        if (held.Count == 0 || held[0].Share >= Most)
            return null;
        var rare = held[0];
        var (did, _) = Verb(rare.Milestone.Kind);
        var name = Name(rare.Milestone.Name);
        var text = rare.Share <= 0
            ? $"No hero {at} has {did} *{name}* yet. You're the first."
            : $"Only *{Share(rare.Share)}%* of heroes {at} have {did} *{name}*. You're one of the few.";
        var bars = held.Take(Shown).Select(r => new FactBar(r.Milestone.Name, r.Share, $"{Share(r.Share)}%", true, false)).ToList();
        return Listed("milestone:rarest", Math.Min(0.95, 1 - rare.Share), text, bars, 1);
    }

    static HeroFact? Missing(IReadOnlyList<MilestoneRow> rows, string at, bool veiled)
    {
        var lacking = rows.Where(r => !r.Have && r.Share >= Most).OrderByDescending(r => r.Share).ThenBy(r => r.Milestone.Name, StringComparer.CurrentCulture).ToList();
        if (lacking.Count == 0)
            return null;
        var common = lacking[0];
        var (did, kind) = Verb(common.Milestone.Kind);
        var text = veiled
            ? $"*{Share(common.Share)}%* of heroes {at} have {did} {kind} you haven't yet."
            : $"*{Share(common.Share)}%* of heroes {at} have {did} *{Name(common.Milestone.Name)}*. You haven't, yet.";
        var bars = lacking.Take(Shown).Select(r => new FactBar(veiled ? "Unreached milestone" : r.Milestone.Name, r.Share, $"{Share(r.Share)}%", false, veiled)).ToList();
        return Listed("milestone:missing", 0.9 * common.Share, text, bars, 1);
    }

    public static PlayedBins Binned(long[] played, double? hours)
    {
        var youBin = hours is { } h ? Math.Min(played.Length > 0 ? played.Length - 1 : 100, (int)Math.Floor(h)) : -1;
        var nonzero = Enumerable.Range(0, played.Length).Where(i => played[i] > 0).ToList();
        if (nonzero.Count == 0)
            return new PlayedBins(Array.Empty<(string, long)>(), -1, -1);
        var lo = Math.Min(nonzero[0], youBin >= 0 ? youBin : int.MaxValue);
        var hi = Math.Max(nonzero[^1], youBin);
        var step = Math.Max(1, (int)Math.Ceiling((hi - lo + 1) / (double)PaceBins));
        var bins = new List<(string Label, long Count)>();
        var you = -1;
        for (var start = lo; start <= hi; start += step)
        {
            long count = 0;
            for (var i = start; i < start + step && i < played.Length; i++)
                count += played[i];
            var end = start + step;
            var label = start >= 100 ? "100+ h" : step == 1 ? $"{start} h" : $"{start}–{Math.Min(end, 100)} h";
            if (youBin >= start && youBin < end)
                you = bins.Count;
            bins.Add((label, count));
        }
        var peak = bins.Select((b, i) => (b.Count, i)).OrderByDescending(b => b.Count).First().i;
        return new PlayedBins(bins, you, peak);
    }

    static HeroFact? Pace(WorldBucket bucket, IReadOnlyDictionary<string, long>? totals, int percent, string at)
    {
        double? hours = totals?.GetValueOrDefault(Played) is > 0 and var seconds ? seconds / 3600.0 : null;
        var fine = bucket.PlayedFine.Length > 0 && bucket.PlayedFine.Sum() > 0;
        PlayedBins played;
        if (fine)
        {
            var (bins, you, peak) = Grouped(bucket.PlayedFine, bucket.FineEdges, hours * 60);
            played = new PlayedBins(bins, you, peak);
        }
        else
            played = Binned(bucket.Played, hours);
        if (played.Bins.Count == 0)
            return null;
        var text = $"Heroes most often reached {percent}% after *{played.Bins[played.Peak].Label}*.";
        var score = 0.5;
        if (hours is { } h)
        {
            var counts = fine ? bucket.PlayedFine : bucket.Played;
            var counted = counts.Sum();
            var bin = fine ? Math.Max(0, Array.FindLastIndex(bucket.FineEdges, e => h * 60 >= e)) : Math.Min(counts.Length - 1, (int)Math.Floor(h));
            var slower = counted > 0 ? (counts.Skip(bin + 1).Sum() + counts[bin] / 2.0) / counted : 0.5;
            var took = $" You took *{Hours(h)}*";
            if (counted >= WorldPublished.Enough && slower >= 1 - Edge)
            {
                text += $"{took}, quicker than *{Pct(slower)}%* of heroes {at}.";
                score = slower;
            }
            else if (counted >= WorldPublished.Enough && slower <= Edge)
            {
                text += $"{took}, the scenic route.";
                score = 1 - slower;
            }
            else
                text += $"{took}.";
        }
        return Said("pace", score, text, played.Bins, played.You, played.Peak) with { IsTime = true };
    }

    static HeroFact? Crowd(IReadOnlyDictionary<int, int> crowd, int percent)
    {
        var order = crowd.Where(c => c.Value > 0).OrderBy(c => c.Key).ToList();
        if (order.Count == 0)
            return null;
        var counts = new long[CrowdBins];
        foreach (var (at, n) in order)
            counts[Math.Min(CrowdBins - 1, Math.Clamp(at, 0, 100) * CrowdBins / 100)] += n;
        var total = order.Sum(c => (long)c.Value);
        int Quantile(double q)
        {
            long seen = 0;
            foreach (var (at, n) in order)
            {
                seen += n;
                if (seen >= total * q)
                    return at;
            }
            return order[^1].Key;
        }
        var low = Quantile(0.25);
        var high = Quantile(0.75);
        var span = low == high ? $"at *{low}%*" : $"between *{low}% and {high}%*";
        var end = percent < low ? ". Most heroes are further along than you." : percent > high ? ". You are further along than most heroes." : ", and so are you.";
        var you = Math.Min(CrowdBins - 1, Math.Clamp(percent, 0, 100) * CrowdBins / 100);
        return Said("crowd", 0.5, $"Half of all heroes today are {span}{end}", counts.Select(c => ("", c)).ToList(), you, you, "0%", "100%");
    }

    static HeroFact? Trend(IReadOnlyDictionary<int, WorldBucket> buckets, string id, int percent, int factor, Func<string, double, string> words)
    {
        var averages = new double?[Bands];
        for (var band = 0; band < Bands; band++)
        {
            long n = 0, sum = 0;
            foreach (var (at, bucket) in buckets)
                if (Math.Min(Bands - 1, at * Bands / 100) == band && bucket.Sums.TryGetValue(id, out var s))
                {
                    n += bucket.N;
                    sum += s;
                }
            averages[band] = n >= WorldPublished.Enough ? sum / (double)n / factor : null;
        }
        var steps = new double?[Bands];
        for (var band = 0; band < Bands; band++)
            if (averages[band] is { } here && (band == 0 ? 0 : averages[band - 1]) is { } before)
                steps[band] = Math.Max(0, here - before);
        if (steps.Count(s => s is not null) < 4)
            return null;
        var peak = Enumerable.Range(0, Bands).Where(b => steps[b] is not null).OrderByDescending(b => steps[b]).First();
        if (steps[peak] is not > 0)
            return null;
        var label = $"{peak * 100 / Bands}–{(peak + 1) * 100 / Bands}%";
        var scale = steps.Max(s => s ?? 0);
        var bins = Enumerable.Range(0, Bands).Select(b => ($"{b * 100 / Bands}%", (long)Math.Round((steps[b] ?? 0) / scale * 1000))).ToList();
        return Said($"trend:{id}", 0.45, words(label, steps[peak]!.Value), bins, Math.Min(Bands - 1, percent * Bands / 100), peak);
    }
}
