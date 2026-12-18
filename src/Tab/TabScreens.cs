using System.Globalization;
using System.Text;

namespace OcarinaNotes;

public sealed class TabScreens
{
    const int RiddleChars = 54;
    const char ColourMark = '﷐';
    const char ColourEnd = '﷑';
    const int Orange = 0;
    const int Magenta = 2;
    const int Green = 3;
    const string PointsIcon = "Item_AgonyStone";
    const string WalletIcon = "Item_Wallet_Medium";
    const string ClueIcon = "Armor_Child_Mask_Truth";
    const string MapIcon = "Item_Dungeon_Map";
    const string LandmarkIcon = "Armor_GlassTruth";
    const string Running = "In sync with Ocarina Notes";
    const float Dimmed = 0.45f;
    static readonly QuizLevel[] Levels = { QuizLevel.Egg, QuizLevel.Cucco, QuizLevel.Master };

    readonly Logger _log;
    readonly Config _config;
    readonly GossipQuests _gossip;
    readonly Figures _figures;
    readonly DocumentStore _store;
    readonly Func<LinkWatch?> _where;
    readonly AmiiboWatch _amiibo;
    readonly QuizRecord _quiz;
    readonly MapCatalog _maps;
    readonly MessageNames _names;
    readonly Func<StudioAssets?> _art;
    readonly SynchronizationContext _ui;
    readonly Action _refresh;
    readonly TabMap _map;
    readonly DateTime _since = DateTime.Now;
    readonly object _lock = new();
    string? _armed;
    DateTime _armedUntil;
    CardSuit _suit = FigureTable.Suits[0];
    QuizAnswered? _answered;
    QuizAsking? _asking;
    QuizLevel _level = QuizLevel.Egg;
    DateTime _deadline;
    QuizResult? _result;
    int _earned;

    public TabScreens(Logger log, Config config, GossipQuests gossip, Figures figures, DocumentStore store, Func<LinkWatch?> where, AmiiboWatch amiibo,
        QuizRecord quiz, MapCatalog maps, MessageNames names, SceneData scenes, Func<StudioAssets?> art, SynchronizationContext ui, Action refresh)
    {
        _log = log;
        _config = config;
        _gossip = gossip;
        _figures = figures;
        _store = store;
        _where = where;
        _amiibo = amiibo;
        _quiz = quiz;
        _maps = maps;
        _names = names;
        _art = art;
        _ui = ui;
        _refresh = refresh;
        _map = new TabMap(log, config, maps, names, scenes, where);
    }

    public TabScreen Screen => _config.TabScreen;

    public static string Coloured(int colour, string text) => $"{ColourMark}{(char)colour}{text}{ColourEnd}";

    public static byte[] Encode(string text)
    {
        var o = new List<byte>();
        var run = new StringBuilder();
        void Flush()
        {
            if (run.Length == 0)
                return;
            o.AddRange(Encoding.UTF8.GetBytes(run.ToString()));
            run.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == ColourMark && i + 1 < text.Length)
            {
                Flush();
                o.AddRange(new byte[] { 0x0E, 0, 0, 3, 0, 2, 0, (byte)text[++i], 0 });
            }
            else if (c == ColourEnd)
            {
                Flush();
                o.AddRange(new byte[] { 0x0E, 0, 0, 3, 0, 2, 0, 0xFF, 0xFF });
            }
            else
                run.Append(c);
        }
        Flush();
        return o.ToArray();
    }

    public TabPage Compose()
    {
        lock (_lock)
        {
            if (_armed is not null && DateTime.Now > _armedUntil)
                _armed = null;
            var ops = new List<TabOp>();
            var focus = new List<TabFocus>();
            var screen = Screen;
            foreach (var (s, group) in TabLayout.Groups)
                ops.Add(TabOp.Shown(group, s == screen));
            var title = "";
            var line = "";
            var ring = "";
            switch (screen)
            {
                case TabScreen.Gossip:
                    Gossip(ops, focus);
                    break;
                case TabScreen.Cards:
                    Cards(ops, focus);
                    title = $"{TabLayout.CardsTitle}/{TabLayout.TitleText}";
                    line = $"{TabLayout.CardsLine}/{TabLayout.CaptionText}";
                    break;
                case TabScreen.Quiz:
                    Quiz(ops, focus);
                    break;
                case TabScreen.Map:
                    line = $"{_map.Compose(ops, focus)}/{TabLayout.CaptionText}";
                    ring = TabMap.Ring;
                    break;
            }
            return new TabPage(screen, ops, focus, title, line, Running, ring);
        }
    }

    bool Arm(string path)
    {
        if (!_config.ConfirmSpending || (_armed == path && DateTime.Now <= _armedUntil))
        {
            _armed = null;
            return true;
        }
        _armed = path;
        _armedUntil = DateTime.Now + SpendArm.For;
        return false;
    }

    string SpendLabel(string path, string action, long amount) => _armed == path ? SpendArm.Asking(amount, _config.CheatMode) : SpendArm.Rest(action, amount, _config.CheatMode);

    static string Text(string part, string pane) => $"{part}/{pane}";

    static void Words(List<TabOp> ops, string part, string pane, string text) => ops.Add(TabOp.Words(Text(part, pane), text));

    internal static void Button(List<TabOp> ops, string part, string text, bool dimmed, string? badge = null)
    {
        ops.Add(TabOp.Shown(Text(part, "N_Disable_00"), true));
        ops.Add(TabOp.Opacity(Text(part, "N_Disable_00"), dimmed ? Dimmed : 1));
        ops.Add(TabOp.Shown(Text(part, "N_Disable_01"), false));
        Words(ops, part, TabLayout.ButtonText, text);
        ops.Add(TabOp.Shown(Text(part, "N_New_00"), badge is not null));
        if (badge is not null)
            Words(ops, part, "T_New_00", badge);
    }

    static void Selected(List<TabOp> ops, string part, bool selected)
    {
        ops.Add(TabOp.Shown(Text(part, "W_Select_00"), selected));
        ops.Add(TabOp.Opacity(Text(part, "W_Select_00"), selected ? 1 : 0));
    }

    static (string, string) Split(string text, int most)
    {
        if (text.Length <= most)
            return (text, "");
        var cut = text.LastIndexOf(' ', most);
        if (cut <= 0)
            cut = most;
        return (text[..cut].TrimEnd(), text[cut..].TrimStart());
    }

    static string Count(int n) => n.ToString("#,0", CultureInfo.CurrentCulture);

    void Gossip(List<TabOp> ops, List<TabFocus> focus)
    {
        var state = _gossip.State();
        var wallet = Wallet.Read(_store)?.Balance ?? 0;
        var where = _where();
        var offer = where is null ? null : _gossip.Offer(where);
        var found = state.Active is null && state.Done.Count > 0 && state.Done.MaxBy(d => d.Value) is { } last && last.Value >= _since ? GossipQuests.Quest(last.Key) : null;
        var quest = state.Active is { } active ? GossipQuests.Quest(active) : found;
        var hints = quest is null ? 0 : state.Hints.GetValueOrDefault(quest.Number);
        var g = TabLayout.GossipTitle;
        if (quest is null)
        {
            Words(ops, g, TabLayout.TitleText, "No Gossip Quest is active");
            var (a, b) = Split(offer is null ? "Walk on and a quest near Link will be offered." : "A quest near Link is offered. Press New quest to take it.", RiddleChars);
            Words(ops, TabLayout.GossipRiddle[0], TabLayout.CaptionText, a);
            Words(ops, TabLayout.GossipRiddle[1], TabLayout.CaptionText, b);
            Words(ops, TabLayout.GossipClue, TabLayout.CaptionText, "");
        }
        else
        {
            Words(ops, g, TabLayout.TitleText, quest.Title);
            var (a, b) = Split(quest.Rumor, RiddleChars);
            Words(ops, TabLayout.GossipRiddle[0], TabLayout.CaptionText, a);
            Words(ops, TabLayout.GossipRiddle[1], TabLayout.CaptionText, b);
            Words(ops, TabLayout.GossipClue, TabLayout.CaptionText, found is not null ? Coloured(Green, "Found") : hints >= 1 ? Coloured(Orange, quest.Clue) : "");
        }
        var cells = TabLayout.GossipCells;
        var texts = TabLayout.GossipCellTexts;
        var show = quest is not null;
        for (var i = 0; i < 3; i++)
        {
            ops.Add(TabOp.Shown(cells[i], show));
            ops.Add(TabOp.Shown(texts[i], show));
        }
        if (quest is not null)
        {
            var action = quest.IsStone ? QuestListView.ActionIcon(quest.Action) ?? LandmarkIcon : LandmarkIcon;
            ops.Add(TabOp.Picture(Text(cells[0], TabLayout.CellIcon), TabIcon.Item, action));
            Words(ops, texts[0], TabLayout.CaptionText, quest.IsStone ? $"Gossip Stone · {quest.Action}" : "Landmark");
            ops.Add(TabOp.Picture(Text(cells[1], TabLayout.CellIcon), TabIcon.Item, PointsIcon));
            Words(ops, texts[1], TabLayout.CaptionText, LinkWatch.Plural(quest.Points, "point", "points"));
            ops.Add(TabOp.Picture(Text(cells[2], TabLayout.CellIcon), TabIcon.Item, WalletIcon));
            Words(ops, texts[2], TabLayout.CaptionText, LinkWatch.Plural((int)Math.Min(int.MaxValue, wallet), "rupee", "rupees"));
            focus.Add(new TabFocus(cells[0], "", "", ""));
            focus.Add(new TabFocus(cells[1], "", "", ""));
            focus.Add(new TabFocus(cells[2], "", "", ""));
        }
        var buy = TabLayout.GossipBuy;
        var icons = TabLayout.GossipBuyIcons;
        var hintsShown = quest is not null && found is null;
        for (var i = 0; i < 2; i++)
        {
            ops.Add(TabOp.Shown(buy[i], hintsShown));
            ops.Add(TabOp.Shown(icons[i], hintsShown));
        }
        if (hintsShown)
        {
            ops.Add(TabOp.Picture(Text(icons[0], TabLayout.PictureIcon), TabIcon.Item, ClueIcon));
            ops.Add(TabOp.Picture(Text(icons[1], TabLayout.PictureIcon), TabIcon.Item, MapIcon));
            var clueCost = GossipQuests.HintCost(0);
            var mapCost = GossipQuests.HintCost(1);
            if (hints >= 1)
                Button(ops, buy[0], "Clue bought", true);
            else
                Button(ops, buy[0], _armed == buy[0] ? SpendArm.Asking(clueCost, _config.CheatMode) : $"Buy the clue · {Prices.Rupees(clueCost, _config.CheatMode)}", false);
            if (hints >= 2)
                Button(ops, buy[1], "Map hint bought", true);
            else if (hints == 0)
                Button(ops, buy[1], $"Map hint · after the clue", true);
            else
                Button(ops, buy[1], _armed == buy[1] ? SpendArm.Asking(mapCost, _config.CheatMode) : $"Buy the map hint · {Prices.Rupees(mapCost, _config.CheatMode)}", false);
            focus.Add(new TabFocus(buy[0], "", "", hints >= 1 ? "" : SpendLabel(buy[0], "Buy", clueCost)));
            focus.Add(new TabFocus(buy[1], "", "", hints == 1 ? SpendLabel(buy[1], "Buy", mapCost) : ""));
        }
        Button(ops, TabLayout.GossipNew, offer is null ? "No quest nearby" : "New quest", offer is null, found is not null && offer is not null ? "New" : null);
        focus.Add(new TabFocus(TabLayout.GossipNew, "", "", offer is null ? "" : "New quest"));
        var map = quest is not null && (hints >= 2 || found is not null) ? MapOf(quest) : null;
        ops.Add(TabOp.Shown(TabLayout.GossipMap, map is not null));
        if (map is { } m)
            ops.Add(TabOp.Picture(Text(TabLayout.GossipMap, TabLayout.PictureIcon), m.Dungeon ? TabIcon.Dungeon : TabIcon.Field, m.Texture));
        Words(ops, TabLayout.GossipDone, TabLayout.CaptionText, map is null && quest is not null && hints >= 2
            ? $"Map hint: {_names.Location(quest.Area) ?? quest.Area}"
            : $"Quests done: {Count(state.Done.Count)} of {Count(GossipTable.Quests.Length)}");
    }

    (string Texture, bool Dungeon)? MapOf(GossipQuest quest)
    {
        if (_maps.Current is not { } data || GossipQuests.MapOf(data, quest.Spots) is not { } found)
            return null;
        return found.Texture is null ? null : (found.Texture, found.Area.IsDungeon);
    }

    void GossipPress(string path)
    {
        var state = _gossip.State();
        if (path == TabLayout.GossipNew)
        {
            if (_where() is not { } where || _gossip.Offer(where) is not { } number)
            {
                _log.Write("Pause tab: New quest is pressed, but no quest is offered; nothing changes");
                return;
            }
            _log.Write($"Pause tab: New quest makes the offered quest #{number} the active one");
            _gossip.Pick(number);
            _ui.Post(_ => _refresh(), null);
            return;
        }
        var slot = Array.IndexOf(TabLayout.GossipBuy, path);
        if (slot < 0 || state.Active is not { } active)
            return;
        var hints = state.Hints.GetValueOrDefault(active);
        if (hints != slot)
            return;
        if (!Arm(path))
            return;
        if (_gossip.BuyHint(active))
            _log.Write($"Pause tab: hint {slot + 1} of quest #{active} bought from the game");
        _ui.Post(_ => _refresh(), null);
    }

    IReadOnlyList<Figure> Dealt() => FigureTable.InSuit(_suit).Take(TabLayout.CardsCells.Length).ToList();

    static string SuitName(CardSuit suit) => suit switch
    {
        CardSuit.Quests => "Gossip Quests",
        _ => suit.ToString()
    };

    void Cards(List<TabOp> ops, List<TabFocus> focus)
    {
        var unlocked = _figures.Unlocked;
        var owned = _figures.Owned();
        var reader = _amiibo.OnTouchpoint;
        var usable = _amiibo.NotLive() is null;
        var wallet = Wallet.Read(_store)?.Balance ?? 0;
        var dealt = Dealt();
        var have = FigureTable.InSuit(_suit).Count(f => owned.ContainsKey(f.Model));
        var all = FigureTable.InSuit(_suit).Count();
        var summary = unlocked ? $"{SuitName(_suit)} · {Count(have)} of {Count(all)} gained" : "Cards unlock when Link first steps into Hyrule Field";
        Words(ops, TabLayout.CardsTitle, TabLayout.TitleText, "Amiibo Cards");
        Words(ops, TabLayout.CardsLine, TabLayout.CaptionText, summary);
        for (var i = 0; i < TabLayout.CardsSuits.Length; i++)
        {
            var suit = FigureTable.Suits[i];
            var part = TabLayout.CardsSuits[i];
            var waiting = unlocked && FigureTable.InSuit(suit).Any(f => owned.TryGetValue(f.Model, out var o) && !o.Claimed);
            Button(ops, part, SuitName(suit), false, waiting ? "New" : null);
            Selected(ops, part, suit == _suit);
            var gained = FigureTable.InSuit(suit).Count(f => owned.ContainsKey(f.Model));
            focus.Add(new TabFocus(part, SuitName(suit), unlocked ? $"{Count(gained)} of {Count(FigureTable.InSuit(suit).Count())} gained" : summary, suit == _suit ? "" : "Deal"));
        }
        for (var i = 0; i < TabLayout.CardsCells.Length; i++)
        {
            var cell = TabLayout.CardsCells[i];
            var text = TabLayout.CardsCellTexts[i];
            var figure = i < dealt.Count ? dealt[i] : null;
            var (x, y) = CellPlace(i, dealt.Count);
            ops.Add(TabOp.Shown(cell, figure is not null));
            ops.Add(TabOp.Shown(text, figure is not null));
            if (figure is null)
                continue;
            ops.Add(TabOp.At(cell, x, y));
            ops.Add(TabOp.At(text, x, y - CaptionBelow));
            var mine = unlocked && owned.TryGetValue(figure.Model, out var o) ? o : null;
            ops.Add(TabOp.Picture(Text(cell, TabLayout.CellIcon), mine is null ? TabIcon.Shadow : TabIcon.Item, mine is null ? figure.Sigil + "_Sh" : figure.Sigil));
            Words(ops, text, TabLayout.CaptionText, figure.Title);
            var name = figure.Subtitle.Length > 0 ? $"{figure.Title}, {figure.Subtitle}" : figure.Title;
            string line, label;
            if (!unlocked)
                (line, label) = (summary, "");
            else if (mine is null)
            {
                line = $"{figure.Game} · {figure.HowToGet(_config.CheatMode)}";
                label = figure.Gain == FigureGain.Price ? SpendLabel(cell, "Buy", figure.Amount) : "";
            }
            else if (!mine.Claimed)
                (line, label) = ($"{figure.Game} · Ready to claim", "Claim");
            else
            {
                var record = FigureRecord.Read(_store, figure.Model);
                if (record is not null && record.BonusOffered(figure))
                    (line, label) = ($"{figure.Game} · Its bonus is ready to claim", "Claim bonus");
                else
                {
                    var days = !figure.Limited ? "Gives its mask at every scan" : record is { BonusChecked: true } ? "Bonus claimed" : $"Bonus: {Math.Min(record?.UsageCount ?? 0, FigureRecord.BonusDays)} of {FigureRecord.BonusDays} days";
                    line = reader == figure.Model ? $"{figure.Game} · On the reader" : $"{figure.Game} · {days}";
                    label = usable && reader != figure.Model ? "Use card" : "";
                }
            }
            focus.Add(new TabFocus(cell, name, line, label));
        }
    }

    const float CaptionBelow = 185;

    static (float X, float Y) CellPlace(int i, int count) => count <= 5
        ? (-1400 + 700 * i, -200)
        : (-1400 + 700 * (i % 5), i < 5 ? 40 : -450);

    void CardsPress(string path)
    {
        var suit = Array.IndexOf(TabLayout.CardsSuits, path);
        if (suit >= 0)
        {
            _suit = FigureTable.Suits[suit];
            _armed = null;
            return;
        }
        var cell = Array.IndexOf(TabLayout.CardsCells, path);
        var dealt = Dealt();
        if (cell < 0 || cell >= dealt.Count || !_figures.Unlocked)
            return;
        var figure = dealt[cell];
        var owned = _figures.Owned();
        if (!owned.TryGetValue(figure.Model, out var mine))
        {
            if (figure.Gain != FigureGain.Price || !Arm(path))
                return;
            _log.Write(_figures.Buy(figure.Model) ? $"Pause tab: {figure.Name} bought from the game" : $"Pause tab: {figure.Name} could not be bought from the game");
        }
        else if (!mine.Claimed)
            _log.Write(_figures.Claim(figure.Model) ? $"Pause tab: {figure.Name} claimed from the game" : $"Pause tab: {figure.Name} could not be claimed");
        else if (FigureRecord.Read(_store, figure.Model) is { } record && record.BonusOffered(figure))
            FigureRecord.ClaimBonus(_store, figure.Model, _log);
        else
        {
            string? why = null;
            _ui.Send(_ => why = _amiibo.Put(figure.Model), null);
            _log.Write(why is null ? $"Pause tab: {figure.Name} goes on the reader from the game" : $"Pause tab: {figure.Name} stays off the reader: {why}");
        }
        _ui.Post(_ => _refresh(), null);
    }

    static bool InGame(QuizQuestion q) =>
        (q.Picture is null || q.Picture.Kind == QuizArtKind.Icon) && q.Answers.All(a => a.Art is null || a.Art.Kind == QuizArtKind.Icon);

    static int AnswerCount(QuizAsking asking) => asking.Question.Shape is QuizShape.TwoText or QuizShape.Statement ? 2 : Math.Min(4, asking.Answers.Count);

    void Quiz(List<TabOp> ops, List<TabFocus> focus)
    {
        if (_asking is not null && _answered is null && DateTime.Now >= _deadline)
        {
            _result = _quiz.TimeUp();
            _log.Write($"Pause tab: the Quiz's question timed out");
            Paid();
            _asking = null;
        }
        var t = TabLayout.QuizTitle;
        var answers = TabLayout.QuizAnswers;
        var icons = TabLayout.QuizAnswerIcons;
        var ends = TabLayout.QuizEnd;
        if (_asking is { } asking)
        {
            var count = AnswerCount(asking);
            Words(ops, t, TabLayout.TitleText, $"{QuizRecord.Name(_level)} · Question {asking.Number}");
            var (a, b) = Split(asking.Question.Prompt, RiddleChars);
            Words(ops, TabLayout.QuizPrompt[0], TabLayout.CaptionText, a);
            Words(ops, TabLayout.QuizPrompt[1], TabLayout.CaptionText, b);
            var picture = asking.Question.Picture is { Kind: QuizArtKind.Icon } art ? art.Key : null;
            ops.Add(TabOp.Shown(TabLayout.QuizPicture, picture is not null));
            if (picture is not null)
                ops.Add(TabOp.Picture(Text(TabLayout.QuizPicture, TabLayout.PictureIcon), TabIcon.Item, picture));
            for (var i = 0; i < 4; i++)
            {
                var shown = i < count;
                var answer = shown ? asking.Answers[i] : null;
                var (x, y) = AnswerPlace(i);
                ops.Add(TabOp.Shown(answers[i], shown));
                ops.Add(TabOp.At(answers[i], x, y));
                var icon = answer?.Art is { Kind: QuizArtKind.Icon } ia ? ia.Key : null;
                ops.Add(TabOp.Shown(icons[i], icon is not null));
                if (icon is not null)
                    ops.Add(TabOp.Picture(Text(icons[i], TabLayout.PictureIcon), TabIcon.Item, icon));
                if (!shown)
                    continue;
                var words = answer!.Text;
                if (_answered is { } done)
                    words = i == done.RightIndex ? Coloured(Green, words) : i == _picked && !done.Right ? Coloured(Magenta, words) : words;
                Button(ops, answers[i], words, false);
                focus.Add(new TabFocus(answers[i], "", "", _answered is null ? "Answer" : "Next"));
            }
            for (var i = 0; i < 3; i++)
                ops.Add(TabOp.Shown(ends[i], false));
            var left = Math.Max(0, (int)Math.Ceiling((_deadline - DateTime.Now).TotalSeconds));
            Words(ops, TabLayout.QuizTally, TabLayout.CaptionText, _answered is { } shownAnswer
                ? shownAnswer.Right ? Coloured(Green, "Right!") + $" Score {Count(_quiz.Score)}" : Coloured(Magenta, "Wrong") + " · the round is over"
                : $"{left} s left · Score {Count(_quiz.Score)}");
            return;
        }
        ops.Add(TabOp.Shown(TabLayout.QuizPicture, false));
        for (var i = 0; i < 4; i++)
        {
            ops.Add(TabOp.Shown(answers[i], false));
            ops.Add(TabOp.Shown(icons[i], false));
        }
        var wallet = Wallet.Read(_store)?.Balance ?? 0;
        if (_result is { } result)
        {
            Words(ops, t, TabLayout.TitleText, "Round over");
            Words(ops, TabLayout.QuizPrompt[0], TabLayout.CaptionText, $"{QuizRecord.Name(result.Level)}: {LinkWatch.Plural(result.Score, "right answer", "right answers")}{(result.NewBest ? ", a new best" : "")}");
            Words(ops, TabLayout.QuizPrompt[1], TabLayout.CaptionText, _earned > 0 ? $"{Prices.Rupees(_earned, _config.CheatMode)} paid into the wallet" : result.Ended == QuizEnd.Time ? "Time ran out" : result.Ended == QuizEnd.Left ? "The round was left" : "");
        }
        else
        {
            Words(ops, t, TabLayout.TitleText, "ZELDA Quiz");
            Words(ops, TabLayout.QuizPrompt[0], TabLayout.CaptionText, "Pick a level. Each is free once a day.");
            Words(ops, TabLayout.QuizPrompt[1], TabLayout.CaptionText, $"A retry costs {Prices.Rupees(QuizRecord.RetryCost, _config.CheatMode)}.");
        }
        for (var i = 0; i < 3; i++)
        {
            var level = Levels[i];
            var part = ends[i];
            ops.Add(TabOp.Shown(part, true));
            ops.Add(TabOp.At(part, EndPlace(i), EndY));
            var name = QuizRecord.Name(level);
            if (!_quiz.Unlocked(level))
            {
                Button(ops, part, $"{name} · Locked", true);
                focus.Add(new TabFocus(part, "", "", ""));
            }
            else if (_quiz.Free(level))
            {
                Button(ops, part, $"{name} · Free", false);
                focus.Add(new TabFocus(part, "", "", "Play"));
            }
            else
            {
                Button(ops, part, _armed == part ? SpendArm.Asking(QuizRecord.RetryCost, _config.CheatMode) : $"{name} · Retry", false);
                focus.Add(new TabFocus(part, "", "", SpendLabel(part, "Retry", QuizRecord.RetryCost)));
            }
        }
        var best = string.Join(" · ", Levels.Where(_quiz.Unlocked).Select(l => $"{QuizRecord.Name(l)} best {Count(_quiz.Best(l)?.Score ?? 0)}"));
        Words(ops, TabLayout.QuizTally, TabLayout.CaptionText, $"{best} · {LinkWatch.Plural((int)Math.Min(int.MaxValue, wallet), "rupee", "rupees")}");
    }

    int _picked;
    const float EndY = -330;

    static float EndPlace(int i) => -900 + 900 * i;

    static (float X, float Y) AnswerPlace(int i) => (i % 2 == 0 ? -640 : 640, i < 2 ? -230 : -440);

    void Paid()
    {
        _earned += _quiz.ClaimPending();
    }

    void QuizPress(string path)
    {
        var answer = Array.IndexOf(TabLayout.QuizAnswers, path);
        if (_asking is { } asking && answer >= 0)
        {
            if (_answered is { } done)
            {
                _answered = null;
                _asking = done.Next;
                if (_asking is null)
                    _result = done.Ended ?? _quiz.LastResult;
                else
                    _deadline = DateTime.Now + QuizRecord.Limit(_level);
                return;
            }
            if (answer >= AnswerCount(asking))
                return;
            _picked = answer;
            _answered = _quiz.Answer(answer);
            Paid();
            if (_answered is null)
                _asking = null;
            return;
        }
        var end = Array.IndexOf(TabLayout.QuizEnd, path);
        if (_asking is not null || end < 0)
            return;
        var level = Levels[end];
        if (!_quiz.Unlocked(level))
            return;
        var art = _art();
        var reached = _config.SpoilerQuiz;
        QuizAsking? started;
        if (_quiz.Free(level))
            started = _quiz.Start(level, art, reached, InGame);
        else
        {
            if (!Arm(path))
                return;
            started = _quiz.Retry(level, art, reached, InGame);
        }
        if (started is null)
        {
            _log.Write($"Pause tab: a {QuizRecord.Name(level)} round could not start from the game");
            return;
        }
        _level = level;
        _asking = started;
        _answered = null;
        _result = null;
        _earned = 0;
        _deadline = DateTime.Now + QuizRecord.Limit(level);
        _log.Write($"Pause tab: a {QuizRecord.Name(level)} round starts from the game");
        _ui.Post(_ => _refresh(), null);
    }

    public void Press(TabPress press)
    {
        lock (_lock)
        {
            if (press.Screen != Screen)
            {
                _log.Write($"Pause tab: a press on {press.Screen}, but the page now shows {Screen}; it is dropped");
                return;
            }
            if (_armed is not null && _armed != press.Path)
                _armed = null;
            switch (Screen)
            {
                case TabScreen.Gossip:
                    GossipPress(press.Path);
                    break;
                case TabScreen.Cards:
                    CardsPress(press.Path);
                    break;
                case TabScreen.Quiz:
                    QuizPress(press.Path);
                    break;
                case TabScreen.Map:
                    _map.Press(press.Path);
                    break;
            }
        }
    }

    public void Opened()
    {
        lock (_lock)
        {
            _armed = null;
            if (_asking is null)
                _result = null;
            _map.Opened();
        }
    }

    public void Closed()
    {
        lock (_lock)
        {
            _armed = null;
            if (_asking is null)
                return;
            _result = _quiz.Leave();
            Paid();
            _asking = null;
            _answered = null;
            _log.Write("Pause tab: the page closed mid-round, so the Quiz round ends as left");
        }
    }
}
