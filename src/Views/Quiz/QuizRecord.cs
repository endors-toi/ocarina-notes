using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public enum QuizEnd
{
    Wrong,
    Time,
    Left,
    Complete
}

public sealed record QuizRound(int Score, QuizEnd Ended, DateTime At, int Paid, int Earned);

public sealed record QuizBest(int Score, DateTime Date);

public sealed record QuizResult(QuizLevel Level, int Score, QuizEnd Ended, bool NewBest, int Paid, int Earned);

public sealed record QuizAnswered(bool Right, int RightIndex, QuizAsking? Next, QuizResult? Ended, int Reward);

public sealed class QuizRecord
{
    public static readonly QuizLevel[] Levels = { QuizLevel.Egg, QuizLevel.Cucco, QuizLevel.Master };
    public const int RetryCost = 20;
    public const int RewardEvery = 5;
    public const int MasterUnlock = 10;
    public static int Reward(QuizLevel level) => level switch { QuizLevel.Egg => 5, QuizLevel.Cucco => 15, _ => 30 };
    public static TimeSpan Limit(QuizLevel level) => TimeSpan.FromSeconds(level == QuizLevel.Master ? 15 : 30);
    static readonly TimeSpan Fresh = TimeSpan.FromDays(7);
    const int KeptDays = 365;
    const int AskedDays = 30;
    const string DayFormat = "yyyy-MM-dd";
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    sealed class Round
    {
        public required QuizLevel Level { get; init; }
        public required int Paid { get; init; }
        public required List<QuizQuestion> Pool { get; init; }
        public HashSet<string> Asked { get; } = new(StringComparer.Ordinal);
        public int Score { get; set; }
        public int Earned { get; set; }
        public QuizAsking? Current { get; set; }
    }

    readonly QuizBank _bank;
    readonly DocumentStore _store;
    readonly Logger _log;
    readonly Config _config;
    readonly string _path;
    readonly object _lock = new();
    readonly SortedDictionary<string, Dictionary<QuizLevel, List<QuizRound>>> _days = new(StringComparer.Ordinal);
    readonly Dictionary<QuizLevel, QuizBest> _best = new();
    readonly Dictionary<string, DateTime> _asked = new(StringComparer.Ordinal);
    Round? _round;
    int _pending;
    bool _failed;

    public QuizRecord(QuizBank bank, Config config, DocumentStore store, Logger log, string path)
    {
        _config = config;
        _bank = bank;
        _store = store;
        _log = log;
        _path = path;
        Load();
        ClaimPending();
    }

    public event Action? Changed;

    public QuizBank Bank => _bank;

    public static string Name(QuizLevel level) => level switch { QuizLevel.Egg => "Egg", QuizLevel.Cucco => "Cucco", _ => "Cojiro" };

    public bool Unlocked(QuizLevel level) => level != QuizLevel.Master || (Best(QuizLevel.Cucco)?.Score ?? 0) >= MasterUnlock;

    public IReadOnlyList<QuizRound> Today(QuizLevel level)
    {
        lock (_lock)
            return _days.TryGetValue(Day(DateTime.Now), out var day) && day.TryGetValue(level, out var rounds) ? rounds.ToList() : Array.Empty<QuizRound>();
    }

    public QuizRound? Last(QuizLevel level)
    {
        lock (_lock)
            return _days.Values.Reverse().Select(d => d.TryGetValue(level, out var rounds) && rounds.Count > 0 ? rounds[^1] : null).FirstOrDefault(r => r is not null);
    }

    public QuizBest? Best(QuizLevel level)
    {
        lock (_lock)
            return _best.GetValueOrDefault(level);
    }

    public int Pending
    {
        get
        {
            lock (_lock)
                return _pending;
        }
    }

    public int ClaimPending()
    {
        int claimed;
        lock (_lock)
        {
            if (_pending <= 0)
                return 0;
            try
            {
                if (Wallet.Credit(_store, _pending) is not { } now)
                    return 0;
                claimed = _pending;
                _pending = 0;
                SaveLocked();
                _log.Write($"Quiz: {claimed} rupees kept from before the first deposit are claimed; {Wallet.Holder} now holds {now}");
            }
            catch (Exception e)
            {
                _log.Write($"Quiz: {_pending} kept rupee(s) could not be claimed: {e.GetType().Name}: {e.Message}");
                return 0;
            }
        }
        Raise();
        return claimed;
    }

    public QuizLevel? Playing
    {
        get
        {
            lock (_lock)
                return _round?.Level;
        }
    }

    public QuizAsking? Current
    {
        get
        {
            lock (_lock)
                return _round?.Current;
        }
    }

    public int Score
    {
        get
        {
            lock (_lock)
                return _round?.Score ?? 0;
        }
    }

    public bool Free(QuizLevel level) => Playing is null && Unlocked(level) && Today(level).Count == 0;

    public QuizAsking? Start(QuizLevel level, StudioAssets? art, bool reachedOnly, Func<QuizQuestion, bool>? keep = null)
    {
        if (!Free(level))
            return null;
        var pool = _bank.Eligible(level, art, reachedOnly).Where(q => keep is null || keep(q)).ToList();
        lock (_lock)
        {
            if (_round is not null || pool.Count == 0)
                return null;
            _round = new Round { Level = level, Paid = 0, Pool = pool };
            _log.Write($"Quiz: {Name(level)} round started, free, {pool.Count} question(s) to draw from{(reachedOnly ? " Link has reached" : "")}");
            return DealLocked();
        }
    }

    public QuizAsking? Retry(QuizLevel level, StudioAssets? art, bool reachedOnly, Func<QuizQuestion, bool>? keep = null)
    {
        if (Playing is not null || !Unlocked(level) || Today(level).Count == 0)
            return null;
        var pool = _bank.Eligible(level, art, reachedOnly).Where(q => keep is null || keep(q)).ToList();
        if (pool.Count == 0)
            return null;
        lock (_lock)
        {
            if (_round is not null)
                return null;
            var reached = reachedOnly ? " Link has reached" : "";
            if (_config.CheatMode)
            {
                _round = new Round { Level = level, Paid = 0, Pool = pool };
                _log.Write($"Quiz: {Name(level)} round started, a retry taken free in cheat mode; {pool.Count} question(s) to draw from{reached}");
                return DealLocked();
            }
            if (Wallet.Debit(_store, RetryCost) is not { } left)
            {
                _log.Write($"Quiz: retry of {Name(level)} not bought: {Wallet.Holder} holds fewer than {RetryCost} rupees");
                return null;
            }
            _round = new Round { Level = level, Paid = RetryCost, Pool = pool };
            _log.Write($"Quiz: {Name(level)} round started, a retry for {RetryCost} rupees; {Wallet.Holder} now holds {left}; {pool.Count} question(s) to draw from{reached}");
            return DealLocked();
        }
    }

    public QuizAnswered? Answer(int index)
    {
        QuizAnswered answered;
        lock (_lock)
        {
            if (_round?.Current is not { } asking)
                return null;
            if (index != asking.Right)
            {
                answered = new QuizAnswered(false, asking.Right, null, EndLocked(QuizEnd.Wrong), 0);
            }
            else
            {
                _round.Score++;
                var reward = RewardLocked(_round);
                var next = DealLocked();
                answered = new QuizAnswered(true, asking.Right, next, _round is null ? _lastResult : null, reward);
            }
        }
        Raise();
        return answered;
    }

    public QuizResult? TimeUp() => End(QuizEnd.Time);

    public QuizResult? Leave() => End(QuizEnd.Left);

    public QuizAsking? Skip()
    {
        QuizAsking? next;
        lock (_lock)
        {
            if (_round is null)
                return null;
            next = DealLocked();
        }
        if (next is null)
            Raise();
        return next;
    }

    public QuizResult? LastResult
    {
        get
        {
            lock (_lock)
                return _lastResult;
        }
    }

    QuizResult? _lastResult;

    QuizResult? End(QuizEnd how)
    {
        QuizResult? result;
        lock (_lock)
            result = _round is null ? null : EndLocked(how);
        if (result is not null)
            Raise();
        return result;
    }

    int RewardLocked(Round round)
    {
        if (round.Score % RewardEvery != 0)
            return 0;
        var reward = Reward(round.Level);
        if (Wallet.Credit(_store, reward) is not { } now)
        {
            _pending += reward;
            SaveLocked();
            _log.Write($"Quiz: {round.Score} right on {Name(round.Level)}, {reward} rupees kept: nothing is deposited with {Wallet.Holder} yet");
            return 0;
        }
        round.Earned += reward;
        _log.Write($"Quiz: {round.Score} right on {Name(round.Level)} earned {reward} rupees; {Wallet.Holder} now holds {now}");
        return reward;
    }

    QuizAsking? DealLocked()
    {
        var round = _round!;
        var today = DateTime.Now.Date;
        var left = round.Pool.Where(q => !round.Asked.Contains(q.Id)).ToList();
        if (left.Count == 0)
        {
            round.Current = null;
            EndLocked(QuizEnd.Complete);
            return null;
        }
        var fresh = left.Where(q => !_asked.TryGetValue(q.Id, out var at) || today - at >= Fresh).ToList();
        var from = fresh.Count > 0 ? fresh : left;
        var hand = from.Where(q => q.Source == QuizBank.Hand).ToList();
        var share = QuizBank.HandShare(round.Level);
        if (share > 0 && hand.Count > 0 && hand.Count < from.Count)
            from = Random.Shared.NextDouble() < share ? hand : from.Where(q => q.Source != QuizBank.Hand).ToList();
        var question = from[Random.Shared.Next(from.Count)];
        round.Asked.Add(question.Id);
        _asked[question.Id] = today;
        round.Current = QuizAsking.Of(question, round.Asked.Count);
        return round.Current;
    }

    QuizResult EndLocked(QuizEnd how)
    {
        var round = _round!;
        _round = null;
        var now = DateTime.Now;
        var key = Day(now);
        if (!_days.TryGetValue(key, out var day))
            _days[key] = day = new Dictionary<QuizLevel, List<QuizRound>>();
        if (!day.TryGetValue(round.Level, out var rounds))
            day[round.Level] = rounds = new List<QuizRound>();
        rounds.Add(new QuizRound(round.Score, how, now, round.Paid, round.Earned));
        var best = round.Score > 0 && (!_best.TryGetValue(round.Level, out var old) || round.Score > old.Score);
        if (best)
            _best[round.Level] = new QuizBest(round.Score, now.Date);
        _log.Write($"Quiz: {Name(round.Level)} round ended {Text(how)} with {round.Score} right{(best ? ", a new best" : "")}{(round.Earned > 0 ? $", {round.Earned} rupees earned" : "")}");
        _lastResult = new QuizResult(round.Level, round.Score, how, best, round.Paid, round.Earned);
        SaveLocked();
        return _lastResult;
    }

    void Raise() => Changed?.Invoke();

    static string Day(DateTime time) => time.ToString(DayFormat, CultureInfo.InvariantCulture);

    static string Text(QuizEnd how) => how switch
    {
        QuizEnd.Wrong => "on a wrong answer",
        QuizEnd.Time => "when time ran out",
        QuizEnd.Left => "when the view was left",
        _ => "with every question asked"
    };

    static string Key(QuizEnd how) => how switch
    {
        QuizEnd.Wrong => "wrong",
        QuizEnd.Time => "time",
        QuizEnd.Left => "left",
        _ => "complete"
    };

    static QuizEnd? FromKey(string? key) => key switch
    {
        "wrong" => QuizEnd.Wrong,
        "time" => QuizEnd.Time,
        "left" => QuizEnd.Left,
        "complete" => QuizEnd.Complete,
        _ => null
    };

    static QuizLevel? LevelOf(string key) => key switch { "Egg" => QuizLevel.Egg, "Cucco" => QuizLevel.Cucco, "Cojiro" => QuizLevel.Master, _ => null };

    void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;
            var record = JsonNode.Parse(File.ReadAllText(_path))!.AsObject();
            foreach (var (date, levels) in record["days"]?.AsObject() ?? new JsonObject())
            {
                if (!DateTime.TryParseExact(date, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _) || levels is not JsonObject byLevel)
                    continue;
                var day = new Dictionary<QuizLevel, List<QuizRound>>();
                foreach (var (name, list) in byLevel)
                {
                    if (LevelOf(name) is not { } level || list is not JsonArray items)
                        continue;
                    var rounds = new List<QuizRound>();
                    foreach (var item in items)
                        if (item?["score"]?.GetValue<int>() is { } score && FromKey(item["ended"]?.GetValue<string>()) is { } ended
                            && item["at"]?.GetValue<string>() is { } at && DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                            rounds.Add(new QuizRound(Math.Max(0, score), ended, time.ToLocalTime(), Math.Max(0, item["paid"]?.GetValue<int>() ?? 0), Math.Max(0, item["earned"]?.GetValue<int>() ?? 0)));
                    if (rounds.Count > 0)
                        day[level] = rounds;
                }
                if (day.Count > 0)
                    _days[date] = day;
            }
            foreach (var (name, value) in record["best"]?.AsObject() ?? new JsonObject())
                if (LevelOf(name) is { } level && value?["score"]?.GetValue<int>() is { } score && value["date"]?.GetValue<string>() is { } date
                    && DateTime.TryParseExact(date, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                    _best[level] = new QuizBest(score, when);
            foreach (var (id, value) in record["asked"]?.AsObject() ?? new JsonObject())
                if (value?.GetValue<string>() is { } date && DateTime.TryParseExact(date, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
                    _asked[id] = when;
            _pending = Math.Max(0, record["pending"]?.GetValue<int>() ?? 0);
            _log.Write($"Quiz: {_days.Count} day(s) of rounds, best {Best(QuizLevel.Egg)?.Score ?? 0} on Egg, {Best(QuizLevel.Cucco)?.Score ?? 0} on Cucco and {Best(QuizLevel.Master)?.Score ?? 0} on Cojiro, kept");
        }
        catch (Exception e)
        {
            _log.Write($"Quiz: could not read {_path}, the quiz starts from nothing: {e.GetType().Name}: {e.Message}");
            _days.Clear();
            _best.Clear();
            _asked.Clear();
        }
    }

    void SaveLocked()
    {
        var oldestDay = Day(DateTime.Now.AddDays(-KeptDays));
        foreach (var stale in _days.Keys.Where(d => string.CompareOrdinal(d, oldestDay) < 0).ToList())
            _days.Remove(stale);
        var oldestAsked = DateTime.Now.Date.AddDays(-AskedDays);
        foreach (var stale in _asked.Where(a => a.Value < oldestAsked).Select(a => a.Key).ToList())
            _asked.Remove(stale);
        var days = new JsonObject();
        foreach (var (date, levels) in _days)
        {
            var byLevel = new JsonObject();
            foreach (var (level, rounds) in levels.OrderBy(l => l.Key))
            {
                var items = new JsonArray();
                foreach (var round in rounds)
                    items.Add(new JsonObject { ["score"] = round.Score, ["ended"] = Key(round.Ended), ["at"] = Stamp(round.At), ["paid"] = round.Paid, ["earned"] = round.Earned });
                byLevel[Name(level)] = items;
            }
            days[date] = byLevel;
        }
        var best = new JsonObject();
        foreach (var (level, value) in _best.OrderBy(b => b.Key))
            best[Name(level)] = new JsonObject { ["score"] = value.Score, ["date"] = Day(value.Date) };
        var asked = new JsonObject();
        foreach (var (id, date) in _asked.OrderBy(a => a.Key, StringComparer.Ordinal))
            asked[id] = Day(date);
        var record = new JsonObject { ["days"] = days, ["best"] = best, ["asked"] = asked, ["pending"] = _pending };
        try
        {
            AtomicFile.Write(_path, record.ToJsonString(Options));
            _failed = false;
        }
        catch (Exception e)
        {
            if (_failed)
                return;
            _failed = true;
            _log.Write($"Quiz: could not keep {_path}: {e.Message}");
        }
    }

    static string Stamp(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
}
