using System.Drawing.Drawing2D;
using System.Globalization;
using static OcarinaNotes.QuizPaint;

namespace OcarinaNotes;

public sealed class QuizView : JournalPageView
{
    enum Stage
    {
        Choose,
        Question,
        Feedback,
        End
    }

    const int Pad = 16;
    const int Gap = 14;
    const int Ring = 64;
    const int RowHeight = 50;
    const int PictureLeast = 110;
    const int IconMost = 220;
    const int PictureMost = 340;
    const double PictureAspect = 16.0 / 9;
    const int Column = 860;
    const int TileHeight = 130;
    const double Shrink = 0.7;
    const int Warn = 5;
    const int Mask = 76;
    const int CardIcon = 56;
    const double WordMs = 55;
    const double MaskPopMs = 380;
    const string MaskPrefix = "Armor_Child_Mask_";
    const string MaskSkipped = "Amiibo";
    const string EggIcon = "Item_PocketEgg";
    const string CuccoIcon = "Item_PocketCucco";
    const string MasterIcon = "Item_CojiroCucco";
    static readonly TimeSpan FeedbackFor = TimeSpan.FromMilliseconds(1200);
    static readonly TimeSpan MissedFor = TimeSpan.FromMilliseconds(2800);
    const double EnterMs = 260;
    const double StaggerMs = 70;
    const double MarkMs = 240;
    const double ShakeMs = 320;
    const double CountMs = 900;
    const double PopMs = 320;
    const double StreakPopMs = 420;

    public static string LevelIcon(QuizLevel level) => level switch { QuizLevel.Egg => EggIcon, QuizLevel.Cucco => CuccoIcon, _ => MasterIcon };
    static readonly Color Pink = Color.FromArgb(0xF0, 0x6E, 0x9A);
    static readonly Color Well = Color.FromArgb(0x12, 0x0E, 0x0C);
    const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    const TextFormatFlags Centred = Line | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;

    readonly QuizRecord _quiz;
    readonly DocumentStore _store;
    readonly StudioArt _studio;
    readonly MapCatalog _maps;
    readonly Uploads _uploads;
    readonly Config _config;
    readonly QuizBoard _board;
    readonly KitLabel _counts;
    readonly System.Windows.Forms.Timer _timer;
    readonly Dictionary<QuizLevel, int> _eligible = new();
    readonly List<Bitmap?> _answerArt = new();
    Stage _stage;
    QuizAsking? _asking;
    Bitmap? _picture;
    bool _loading;
    DateTime? _shownAt;
    int? _picked;
    int _focus;
    bool _keyed;
    Point? _still;
    DateTime _dealtAt;
    DateTime _pictureAt;
    DateTime _endAt;
    bool _timedOut;
    DateTime _feedbackAt;
    QuizAnswered? _answered;
    QuizResult? _result;
    readonly SpendArm _arm;
    bool _busy;
    int _countsVersion;
    string? _mask;
    string _greeting = "";
    DateTime _greetAt;
    string _headline = "";
    string _cheer = "";

    public QuizView(QuizRecord quiz, DocumentStore store, StudioArt studio, MapCatalog maps, Uploads uploads, Config config)
    {
        _quiz = quiz;
        _store = store;
        _studio = studio;
        _maps = maps;
        _uploads = uploads;
        _config = config;
        _arm = new SpendArm(config);
        _board = new QuizBoard(Lay, Press);
        _counts = new KitLabel { AutoSize = true, ForeColor = Kit.Faint, BackColor = Kit.Body };
        _timer = new System.Windows.Forms.Timer { Interval = 40 };
        _timer.Tick += (_, _) => Animate();
        _arm.Changed += _board.Invalidate;
        _quiz.Changed += QuizChanged;
        Controls.Add(_board);
        Controls.Add(_counts);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            _board.Refresh();
        });
    }

    bool ReachedOnly => _config.SpoilerQuiz;

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var choosing = _stage == Stage.Choose;
        _counts.Visible = choosing && ReachedOnly;
        var foot = 0;
        if (_counts.Visible)
        {
            foot = _counts.Height + S(8);
            _counts.Location = new Point(S(4), Height - foot + S(4));
        }
        _board.Bounds = new Rectangle(0, 0, Width, Math.Max(0, Height - foot));
    }

    public override void Entering()
    {
        if (_stage != Stage.End && _quiz.Playing is null)
            _stage = Stage.Choose;
        if (_stage == Stage.Choose)
            Greet();
        Count();
        PerformLayout();
        _board.Refresh();
    }

    public override void Leaving()
    {
        if (_quiz.Playing is not null)
            _quiz.Leave();
        Reset(Stage.Choose);
    }

    public override bool Ticking => false;

    public override void RefreshView()
    {
        if (_stage == Stage.Choose)
            _board.Invalidate();
    }

    public override void ArtChanged()
    {
        QuizLooks.Prepare(_studio.Current);
        if (_mask is null && Masks() is { Count: > 0 } masks)
            _mask = masks[Random.Shared.Next(masks.Count)].Name;
        Count();
        _board.Refresh();
    }

    public override void CatalogReady()
    {
        Count();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _quiz.Changed -= QuizChanged;
            if (_quiz.Playing is not null)
                _quiz.Leave();
            _timer.Dispose();
            _arm.Dispose();
            ClearPictures();
        }
        base.Dispose(disposing);
    }

    void QuizChanged()
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        if (InvokeRequired)
        {
            BeginInvoke(QuizChanged);
            return;
        }
        _board.Invalidate();
    }

    void Count()
    {
        var version = ++_countsVersion;
        var art = _studio.Current;
        QuizLooks.Prepare(art);
        var reached = ReachedOnly;
        var ui = SynchronizationContext.Current;
        Task.Run(() => QuizRecord.Levels.ToDictionary(l => l, l => _quiz.Bank.Eligible(l, art, reached).Count)).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully)
                return;
            ui?.Post(_ =>
            {
                if (IsDisposed || version != _countsVersion)
                    return;
                foreach (var (level, count) in t.Result)
                    _eligible[level] = count;
                _counts.Text = $"Link has reached enough for {_eligible[QuizLevel.Egg]} Egg, {_eligible[QuizLevel.Cucco]} Cucco and {_eligible[QuizLevel.Master]} Cojiro questions.";
                PerformLayout();
                _board.Refresh();
            }, null);
        });
    }

    void Reset(Stage stage)
    {
        _stage = stage;
        _asking = null;
        _picked = null;
        _answered = null;
        _timedOut = false;
        _shownAt = null;
        _loading = false;
        _arm.Disarm();
        _focus = 0;
        _keyed = false;
        ClearPictures();
        _timer.Stop();
        if (stage == Stage.End)
        {
            _endAt = DateTime.UtcNow;
            (_headline, _cheer) = QuizLines.Cheer(_result);
            _timer.Start();
        }
        else if (stage == Stage.Choose && Visible)
            Greet();
        PerformLayout();
        _board.Refresh();
    }

    List<StudioStamp> Masks() => _studio.Current?.Family(StudioArt.ItemFamily)?.Stamps
        .Where(s => s.Name.StartsWith(MaskPrefix, StringComparison.Ordinal) && !s.Name.Contains(MaskSkipped, StringComparison.Ordinal) && s.Display != s.Name)
        .ToList() ?? new List<StudioStamp>();

    void Greet()
    {
        var masks = Masks();
        _mask = masks.Count > 0 ? masks[Random.Shared.Next(masks.Count)].Name : null;
        _greeting = QuizLines.Greeting(_quiz, _config.CheatMode);
        _greetAt = DateTime.UtcNow;
        _timer.Start();
    }

    void ClearPictures()
    {
        _picture?.Dispose();
        _picture = null;
        foreach (var bitmap in _answerArt)
            bitmap?.Dispose();
        _answerArt.Clear();
    }

    void Begin(QuizLevel level, bool retry)
    {
        if (_busy)
            return;
        _busy = true;
        _arm.Disarm();
        var art = _studio.Current;
        QuizLooks.Prepare(art);
        var reached = ReachedOnly;
        var ui = SynchronizationContext.Current;
        Task.Run(() => retry ? _quiz.Retry(level, art, reached) : _quiz.Start(level, art, reached)).ContinueWith(t =>
        {
            ui?.Post(_ =>
            {
                _busy = false;
                if (IsDisposed)
                    return;
                if (t.IsCompletedSuccessfully && t.Result is { } asking)
                {
                    _result = null;
                    Show(asking);
                    _board.Focus();
                }
                else
                    _board.Refresh();
            }, null);
        });
    }

    void Show(QuizAsking asking)
    {
        ClearPictures();
        _stage = Stage.Question;
        _asking = asking;
        _picked = null;
        _answered = null;
        _timedOut = false;
        _focus = 0;
        _keyed = false;
        _still = _board.Pointer;
        _dealtAt = DateTime.UtcNow;
        _pictureAt = _dealtAt;
        _shownAt = null;
        _loading = false;
        var art = _studio.Current;
        foreach (var answer in asking.Answers)
            _answerArt.Add(answer.Art is { } a ? QuizPictures.Load(a, art, _maps, _uploads, new Size(S(110), S(90))) : null);
        if (asking.Question.Shape == QuizShape.FourPictures && _answerArt.Any(b => b is null))
        {
            Next(_quiz.Skip());
            return;
        }
        if (asking.Question.Picture is { } picture)
        {
            var box = QuizPictures.Slow(picture) ? new Size((int)(S(PictureMost) * PictureAspect), S(PictureMost)) : new Size(S(IconMost) * 2, S(IconMost));
            if (QuizPictures.Slow(picture))
            {
                _loading = true;
                var ui = SynchronizationContext.Current;
                Task.Run(() => QuizPictures.Load(picture, null, _maps, _uploads, box)).ContinueWith(t =>
                {
                    ui?.Post(_ =>
                    {
                        var bitmap = t.IsCompletedSuccessfully ? t.Result : null;
                        if (IsDisposed || _asking != asking)
                        {
                            bitmap?.Dispose();
                            return;
                        }
                        _loading = false;
                        if (bitmap is null)
                        {
                            Next(_quiz.Skip());
                            return;
                        }
                        _picture = bitmap;
                        _shownAt = DateTime.UtcNow;
                        _pictureAt = _shownAt.Value;
                        _board.Refresh();
                    }, null);
                });
            }
            else if ((_picture = QuizPictures.Load(picture, art, _maps, _uploads, box)) is null)
            {
                Next(_quiz.Skip());
                return;
            }
        }
        if (!_loading)
            _shownAt = DateTime.UtcNow;
        _timer.Start();
        PerformLayout();
        _board.Refresh();
        _board.AutoScrollPosition = Point.Empty;
    }

    void Next(QuizAsking? next)
    {
        if (next is not null)
        {
            Show(next);
            return;
        }
        _result = _quiz.LastResult;
        Reset(Stage.End);
    }

    void Pick(int index)
    {
        if (_stage != Stage.Question || _asking is null || _shownAt is null || index < 0 || index >= _asking.Answers.Count)
            return;
        _answered = _quiz.Answer(index);
        if (_answered is null)
            return;
        _picked = index;
        _result = _answered.Ended;
        _stage = Stage.Feedback;
        _feedbackAt = DateTime.UtcNow;
        _board.Invalidate();
    }

    void Animate()
    {
        var now = DateTime.UtcNow;
        if (_stage == Stage.Question && _shownAt is { } shown && _asking is { } asking && now - shown >= QuizRecord.Limit(asking.Question.Level))
        {
            _timedOut = true;
            _result = _quiz.TimeUp();
            _stage = Stage.Feedback;
            _feedbackAt = now;
        }
        else if (_stage == Stage.Feedback && now - _feedbackAt >= (_timedOut || _answered?.Right == false ? MissedFor : FeedbackFor))
        {
            if (_answered?.Next is { } next)
                Show(next);
            else
                Reset(Stage.End);
            return;
        }
        var ending = _stage == Stage.End && (now - _endAt).TotalMilliseconds < CountMs + PopMs * 2;
        var greeting = _stage == Stage.Choose && (now - _greetAt).TotalMilliseconds < Math.Max(MaskPopMs, Words(_greeting).Count * WordMs + EnterMs);
        if (_stage is not (Stage.Question or Stage.Feedback) && !ending && !greeting)
            _timer.Stop();
        _board.Invalidate();
    }

    bool Press(Keys key)
    {
        if (_stage == Stage.End && key is Keys.Enter or Keys.Space or Keys.Escape)
        {
            Reset(Stage.Choose);
            return true;
        }
        if (_stage != Stage.Question || _asking is null)
            return false;
        var count = _asking.Answers.Count;
        switch (key)
        {
            case >= Keys.D1 and <= Keys.D4:
                Pick(key - Keys.D1);
                return true;
            case >= Keys.NumPad1 and <= Keys.NumPad4:
                Pick(key - Keys.NumPad1);
                return true;
            case Keys.Up or Keys.Left:
                _focus = _keyed ? (_focus + count - 1) % count : count - 1;
                _keyed = true;
                _board.Invalidate();
                return true;
            case Keys.Down or Keys.Right:
                _focus = _keyed ? (_focus + 1) % count : 0;
                _keyed = true;
                _board.Invalidate();
                return true;
            case Keys.Enter or Keys.Space:
                if (_keyed)
                    Pick(_focus);
                return true;
        }
        return false;
    }

    int Lay(QuizBoard board, Graphics? g, int width)
    {
        if (g is not null)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        }
        return _stage switch
        {
            Stage.Choose => LayChoose(board, g, width),
            Stage.End => LayEnd(board, g, width),
            _ => LayQuestion(board, g, width)
        };
    }

    int LayChoose(QuizBoard board, Graphics? g, int width)
    {
        var pad = S(Pad);
        var gap = S(Gap);
        var inner = Math.Max(1, width - pad * 2);
        var y = LayMask(board, g, pad, pad, inner) + gap;
        var kept = LayKept(board, g, pad, y, inner);
        if (kept > 0)
            y += kept;
        y += gap;
        var wide = width >= S(700);
        var cardWidth = wide ? (inner - gap * (QuizRecord.Levels.Length - 1)) / QuizRecord.Levels.Length : inner;
        var cardHeight = CardHeight(board);
        var wallet = Wallet.Read(_store);
        for (var i = 0; i < QuizRecord.Levels.Length; i++)
        {
            var x = wide ? pad + i * (cardWidth + gap) : pad;
            var top = wide ? y : y + i * (cardHeight + gap);
            LayCard(board, g, QuizRecord.Levels[i], new Rectangle(x, top, cardWidth, cardHeight), wallet);
        }
        return y + (wide ? cardHeight : cardHeight * QuizRecord.Levels.Length + gap * (QuizRecord.Levels.Length - 1)) + pad;
    }

    int LayKept(QuizBoard board, Graphics? g, int x, int y, int width)
    {
        var pending = _quiz.Pending;
        if (pending <= 0)
            return 0;
        var bold = Kit.Bold(Kit.BodySize * 0.95f, board);
        var small = Kit.Regular(Kit.BodySize * 0.95f, board);
        var coin = S(18);
        var textX = x + coin + S(8);
        var textWidth = Math.Max(1, width - coin - S(8));
        var kept = $"{pending.ToString("#,0", CultureInfo.CurrentCulture)} rupees kept for you";
        var urge = "Visit a shop in the game to make your first deposit and claim them.";
        var keptHeight = Kit.MeasureText(kept, bold, new Size(textWidth, 0), Wrap).Height;
        var urgeHeight = Kit.MeasureText(urge, small, new Size(textWidth, 0), Wrap).Height;
        var height = Math.Max(coin, keptHeight + S(2) + urgeHeight);
        if (g is not null)
        {
            RupeeBox.Coin(g, pending, new RectangleF(x, y + (height - coin) / 2f, coin, coin), _studio.Current);
            Kit.DrawText(g, kept, bold, new Rectangle(textX, y, textWidth, keptHeight), Kit.Gold, Wrap);
            Kit.DrawText(g, urge, small, new Rectangle(textX, y + keptHeight + S(2), textWidth, urgeHeight), Kit.Faint, Wrap);
        }
        return height;
    }

    int LayMask(QuizBoard board, Graphics? g, int x, int y, int width)
    {
        var name = Kit.Bold(Kit.BodySize * 1.05f, board);
        var line = Kit.Regular(Kit.BodySize * 1.3f, board);
        var stamp = _mask is { } mask ? _studio.Current?.Stamp(StudioArt.ItemFamily, mask) : null;
        var icon = S(Mask);
        var tail = S(12);
        var boxX = stamp is null ? x : x + icon + S(10) + tail;
        var boxWidth = Math.Max(1, Math.Min(x + width - boxX, S(Column)));
        var inset = S(18);
        var textWidth = Math.Max(1, boxWidth - inset * 2);
        var lineHeight = Kit.MeasureText(_greeting, line, new Size(textWidth, 0), Wrap).Height;
        var boxHeight = S(12) + (stamp is null ? 0 : name.Height + S(4)) + lineHeight + S(14);
        var height = Math.Max(stamp is null ? 0 : icon, boxHeight);
        if (g is null)
            return y + height;
        var box = new Rectangle(boxX, y + (height - boxHeight) / 2, boxWidth, boxHeight);
        var since = Since(_greetAt);
        if (stamp is not null)
        {
            var t = Math.Clamp(since / MaskPopMs, 0, 1);
            var scale = (float)(t < 0.6 ? 0.6 + 0.6 * (t / 0.6) : 1.2 - 0.2 * ((t - 0.6) / 0.4));
            var fit = Math.Min(icon / (float)stamp.Bitmap.Width, icon / (float)stamp.Bitmap.Height) * scale;
            var w = stamp.Bitmap.Width * fit;
            var h = stamp.Bitmap.Height * fit;
            g.DrawImage(stamp.Bitmap, new RectangleF(x + (icon - w) / 2, y + (height - h) / 2, w, h));
        }
        using (var path = Kit.Rounded(box, S(12)))
        {
            using (var fill = new SolidBrush(Well))
                g.FillPath(fill, path);
            using (var edge = new Pen(Kit.Rim, S(2)))
                g.DrawPath(edge, path);
        }
        if (stamp is not null)
        {
            var middle = box.Y + box.Height / 2f;
            var spread = tail * 0.7f;
            using (var fill = new SolidBrush(Well))
                g.FillPolygon(fill, new[] { new PointF(box.X + S(3), middle - spread), new PointF(box.X - tail, middle), new PointF(box.X + S(3), middle + spread) });
            using var rim = new Pen(Kit.Rim, S(2)) { LineJoin = LineJoin.Round };
            g.DrawLines(rim, new[] { new PointF(box.X, middle - spread), new PointF(box.X - tail, middle), new PointF(box.X, middle + spread) });
        }
        var textY = box.Y + S(12);
        if (stamp is not null)
        {
            Kit.DrawText(g, stamp.Display, name, new Rectangle(box.X + inset, textY, textWidth, name.Height), Kit.Rim, Line);
            textY += name.Height + S(4);
        }
        var ends = Words(_greeting);
        var shown = Math.Min(ends.Count, (int)(since / WordMs) + 1);
        var text = ends.Count == 0 ? "" : shown >= ends.Count ? _greeting : _greeting[..ends[shown - 1]];
        Kit.DrawText(g, text, line, new Rectangle(box.X + inset, textY, textWidth, lineHeight + S(4)), Kit.Text, Wrap);
        return y + height;
    }

    static List<int> Words(string text)
    {
        var ends = new List<int>();
        for (var i = 0; i < text.Length; i++)
            if (text[i] != ' ' && (i + 1 == text.Length || text[i + 1] == ' '))
                ends.Add(i + 1);
        return ends;
    }

    int CardHeight(QuizBoard board)
    {
        var title = Kit.Display(Kit.BodySize * 2.1f, board);
        var sub = Kit.Regular(Kit.BodySize * 1.05f, board);
        var small = Kit.Regular(Kit.BodySize * 0.95f, board);
        var number = Kit.Number(26f, board);
        return S(Pad) * 2 + Math.Max(S(CardIcon), title.Height + sub.Height) + S(26) + small.Height + S(2) + number.Height + S(12)
            + small.Height + S(8) + small.Height + S(6) + S(38);
    }

    void LayCard(QuizBoard board, Graphics? g, QuizLevel level, Rectangle r, Wallet? wallet)
    {
        var title = Kit.Display(Kit.BodySize * 2.1f, board);
        var sub = Kit.Regular(Kit.BodySize * 1.05f, board);
        var small = Kit.Regular(Kit.BodySize * 0.95f, board);
        var number = Kit.Number(26f, board);
        var button = Kit.Bold(Kit.BodySize * 1.05f, board);
        var pad = S(Pad);
        if (g is not null)
        {
            using var path = Kit.Rounded(r, S(12));
            using (var fill = new LinearGradientBrush(Rectangle.Inflate(r, 0, 1), Kit.HeaderTop, Well, LinearGradientMode.Vertical))
                g.FillPath(fill, path);
            using (var edge = new Pen(Kit.Frame))
                g.DrawPath(edge, path);
        }
        var x = r.X + pad;
        var inner = Math.Max(1, r.Width - pad * 2);
        var y = r.Y + pad;
        var locked = !_quiz.Unlocked(level);
        var stamp = _studio.Current?.Stamp(StudioArt.ItemFamily, LevelIcon(level));
        var icon = S(CardIcon);
        var head = Math.Max(icon, title.Height + sub.Height);
        var textX = x;
        if (stamp is not null)
        {
            if (g is not null)
            {
                var fit = Math.Min(icon / (float)stamp.Bitmap.Width, icon / (float)stamp.Bitmap.Height);
                var w = stamp.Bitmap.Width * fit;
                var h = stamp.Bitmap.Height * fit;
                var place = new RectangleF(x + (icon - w) / 2, y + (head - h) / 2, w, h);
                if (locked)
                    Faded(g, stamp.Bitmap, Rectangle.Round(place));
                else
                    g.DrawImage(stamp.Bitmap, place);
            }
            textX += icon + S(12);
        }
        var textTop = y + (head - title.Height - sub.Height) / 2;
        var textWidth = Math.Max(1, x + inner - textX);
        Draw(g, QuizRecord.Name(level), title, new Rectangle(textX, textTop, textWidth, title.Height), locked ? Kit.Muted : Kit.Gold);
        Draw(g, level switch { QuizLevel.Egg => "Easy", QuizLevel.Cucco => "Hard", _ => "Master" }, sub, new Rectangle(textX, textTop + title.Height, textWidth, sub.Height), Kit.Muted);
        y += head + S(8);
        if (g is not null)
            KitHeading.PaintUnderline(g, Kit.ArtOf(board), x, y, inner, S(10));
        y += S(18);
        var half = inner / 2;
        var last = _quiz.Last(level);
        var best = _quiz.Best(level);
        Draw(g, "Last run", small, new Rectangle(x, y, half, small.Height), Kit.Faint);
        Draw(g, "Your best run", small, new Rectangle(x + half, y, inner - half, small.Height), Kit.Faint);
        y += small.Height + S(2);
        var lastBox = new Rectangle(x, y, half, number.Height);
        var bestBox = new Rectangle(x + half, y, inner - half, number.Height);
        if (last is null)
            Draw(g, "None yet", sub, lastBox, Kit.Muted, TextFormatFlags.VerticalCenter);
        else
            Draw(g, last.Score.ToString(CultureInfo.CurrentCulture), number, lastBox, Kit.Text);
        if (best is null || best.Score == 0)
            Draw(g, "None yet", sub, bestBox, Kit.Muted, TextFormatFlags.VerticalCenter);
        else
            Draw(g, best.Score.ToString(CultureInfo.CurrentCulture), number, bestBox, Kit.Gold);
        y += number.Height + S(12);
        var coin = S(18);
        if (g is not null)
        {
            RupeeBox.Coin(g, QuizRecord.Reward(level), new RectangleF(x, y + (small.Height - coin) / 2f, coin, coin), _studio.Current);
            Kit.DrawText(g, $"{QuizRecord.Reward(level)} rupees for every {QuizRecord.RewardEvery} right", small,
                new Rectangle(x + coin + S(6), y, Math.Max(1, inner - coin - S(6)), small.Height), Kit.Muted, Line);
        }
        var today = _quiz.Today(level);
        var paid = today.Count > 0 && !locked;
        var pill = new Rectangle(x, r.Bottom - pad - S(38), Math.Max(1, Math.Min(inner - (paid ? S(34) : 0), S(250))), S(38));
        string label;
        string? why = null;
        var enabled = !_busy && _quiz.Playing is null;
        Action? act = null;
        if (locked)
        {
            label = "Locked";
            enabled = false;
            why = $"Reach {QuizRecord.MasterUnlock} on Cucco to unlock";
        }
        else if (!paid)
        {
            label = "Play";
            if (_eligible.TryGetValue(level, out var count) && count == 0)
            {
                enabled = false;
                why = ReachedOnly ? "No questions Link has reached yet" : "No questions to ask yet";
            }
            act = () => Begin(level, false);
        }
        else if (wallet is null && !_config.CheatMode)
        {
            label = SpendArm.Rest("Retry", QuizRecord.RetryCost, false);
            enabled = false;
            why = "Make your first deposit in the game";
        }
        else if (!_config.CheatMode && wallet!.Balance < QuizRecord.RetryCost)
        {
            label = SpendArm.Rest("Retry", QuizRecord.RetryCost, false);
            enabled = false;
            why = $"{Wallet.Holder} holds fewer than {QuizRecord.RetryCost} rupees";
        }
        else
        {
            label = _arm.Label(level, "Retry", QuizRecord.RetryCost);
            if (_eligible.TryGetValue(level, out var count) && count == 0)
            {
                enabled = false;
                why = ReachedOnly ? "No questions Link has reached yet" : "No questions to ask yet";
            }
            act = () =>
            {
                if (_arm.Press(level))
                    Begin(level, true);
            };
        }
        if (g is not null)
            KitButton.PaintPill(g, pill, label, button, enabled, _arm.Armed(level), enabled && board.Over(pill), false);
        if (enabled && act is not null)
            board.Clickable(g, pill, act);
        if (paid && !_config.CheatMode && g is not null && _studio.Current?.Stamp(StudioArt.RupeeFamily, "Obj_Rupee_Red")?.Bitmap is { } rupee)
        {
            var size = S(26);
            var scale = Math.Min(size / (float)rupee.Width, size / (float)rupee.Height);
            var w = (int)(rupee.Width * scale);
            var h = (int)(rupee.Height * scale);
            g.DrawImage(rupee, new Rectangle(pill.Right + S(8), pill.Y + (pill.Height - h) / 2, w, h));
        }
        if (why is not null)
            Draw(g, why, small, new Rectangle(x, pill.Y - small.Height - S(6), inner, small.Height), Kit.Faint);
    }

    int LayQuestion(QuizBoard board, Graphics? g, int width)
    {
        if (_asking is not { } asking)
            return 0;
        var pad = S(Pad);
        var gap = S(Gap);
        var inner = Math.Max(1, width - pad * 2);
        var column = Math.Min(inner, S(Column));
        var left = pad + (inner - column) / 2;
        var title = Kit.Display(Kit.BodySize * 2.2f, board);
        var sub = Kit.Regular(Kit.BodySize * 1.05f, board);
        var small = Kit.Regular(Kit.BodySize * 0.95f, board);
        var prompt = Kit.Regular(Kit.BodySize * 1.4f, board);
        var ring = S(Ring);
        var y = pad;
        PaintRing(board, g, new Rectangle(pad + (inner - ring) / 2, y, ring, ring));
        var bumped = _stage == Stage.Feedback && _answered?.Right == true;
        var streakLeft = PaintStreak(board, g, bumped ? asking.Number : _quiz.Score, bumped, new Rectangle(pad, y, inner, ring));
        if (g is not null && _stage == Stage.Feedback && _answered is { Reward: > 0 and var reward })
            PaintReward(board, g, reward, streakLeft, y + ring / 2);
        y += ring + S(4);
        Draw(g, $"Question {asking.Number}", title, new Rectangle(pad, y, inner, title.Height), Kit.Gold, TextFormatFlags.HorizontalCenter);
        y += title.Height;
        Draw(g, QuizRecord.Name(asking.Question.Level), sub, new Rectangle(pad, y, inner, sub.Height), Kit.Muted, TextFormatFlags.HorizontalCenter);
        y += sub.Height + gap;
        var promptHeight = Kit.MeasureText(asking.Question.Prompt, prompt, new Size(column, 0), Wrap | TextFormatFlags.HorizontalCenter).Height;
        var answers = asking.Question.Shape switch
        {
            QuizShape.FourPictures => S(TileHeight) * 2 + S(10),
            QuizShape.Statement => S(RowHeight) * 2,
            _ => asking.Answers.Count * (S(RowHeight) + S(10)) - S(10)
        };
        var room = board.ClientSize.Height - y - promptHeight - gap - pad;
        var picture = asking.Question.Picture;
        var most = picture is not null && QuizPictures.Slow(picture) ? S(PictureMost) : S(IconMost);
        var pictureHeight = picture is null ? 0 : Math.Clamp(room - gap - answers, S(PictureLeast), most);
        var share = Math.Clamp((room - (picture is null ? 0 : pictureHeight + gap)) / (double)Math.Max(1, answers), Shrink, 1);
        if (picture is not null)
        {
            var boxWidth = Math.Min(column, (int)(pictureHeight * PictureAspect));
            var box = new Rectangle(pad + (inner - boxWidth) / 2, y, boxWidth, pictureHeight);
            if (g is not null)
            {
                using (var fill = new SolidBrush(Well))
                    g.FillRectangle(fill, box);
                if (_picture is { } shown)
                {
                    var fit = Math.Min(box.Width / (float)shown.Width, box.Height / (float)shown.Height);
                    var w = (int)(shown.Width * fit);
                    var h = (int)(shown.Height * fit);
                    g.DrawImage(shown, new Rectangle(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
                    Veil(g, box, Ease(Since(_pictureAt) / EnterMs), Well);
                }
                else
                    Kit.DrawText(g, "Loading the picture…", small, box, Kit.Faint, Centred);
            }
            y = box.Bottom + gap;
        }
        var promptBox = new Rectangle(left, y, column, promptHeight);
        if (g is not null)
        {
            Kit.DrawText(g, asking.Question.Prompt, prompt, promptBox, Kit.Text, Wrap | TextFormatFlags.HorizontalCenter);
            Veil(g, Rectangle.Inflate(promptBox, S(2), S(2)), Arrive(-1), Kit.Body);
        }
        y += promptHeight + gap;
        return asking.Question.Shape switch
        {
            QuizShape.FourPictures => LayPictures(board, g, asking, left, y, column, share) + pad,
            QuizShape.Statement => LayStatement(board, g, asking, left, y, column, share) + pad,
            _ => LayRows(board, g, asking, left, y, column, share) + pad
        };
    }

    int PaintStreak(QuizBoard board, Graphics? g, int streak, bool bumped, Rectangle area)
    {
        var number = Kit.Number(30f, board);
        var word = Kit.Bold(Kit.BodySize * 1.05f, board);
        var text = streak.ToString(CultureInfo.CurrentCulture);
        var numberSize = Kit.MeasureText(text, number, Size.Empty, Line);
        var wordText = TierWord(streak);
        var wordSize = Kit.MeasureText(wordText, word, Size.Empty, Line);
        var hot = Tier(streak) > 0;
        var flame = hot ? S(26) : 0;
        var rowWidth = numberSize.Width + (hot ? flame + S(6) : 0);
        var blockWidth = Math.Max(rowWidth, wordSize.Width);
        var right = area.Right;
        var top = area.Y + Math.Max(0, (area.Height - wordSize.Height - numberSize.Height) / 2);
        var left = right - blockWidth;
        if (g is null)
            return left;
        var since = bumped ? Since(_feedbackAt) : double.MaxValue;
        var wordBox = new Rectangle(right - wordSize.Width - S(2), top, wordSize.Width + S(4), wordSize.Height);
        var colour = Heat(streak);
        if (bumped && Tier(streak) != Tier(streak - 1))
            Popped(g, wordBox, since, () => Kit.DrawText(g, wordText, word, wordBox, colour, Line));
        else
            Kit.DrawText(g, wordText, word, wordBox, hot ? colour : Kit.Faint, Line);
        var rowTop = top + wordSize.Height;
        var numberBox = new Rectangle(right - numberSize.Width - S(2), rowTop, numberSize.Width + S(4), numberSize.Height);
        if (hot)
        {
            var flicker = 1 + 0.06 * Math.Sin(Since(_dealtAt) / 1000 * Math.PI * 5) + (Tier(streak) >= 3 ? 0.05 * Math.Sin(Since(_dealtAt) / 1000 * Math.PI * 11) : 0);
            var height = (float)(flame * 1.15 * flicker);
            var flameBox = new RectangleF(numberBox.X - S(6) - flame, rowTop + (numberSize.Height - height) / 2 + S(2), flame, height);
            PaintFlame(g, flameBox, Tier(streak));
        }
        var scale = since < StreakPopMs ? (float)(1 + 0.45 * Math.Sin(Math.PI * since / StreakPopMs)) : 1f;
        var state = g.Save();
        g.TranslateTransform(numberBox.X + numberBox.Width / 2f, numberBox.Y + numberBox.Height / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-(numberBox.X + numberBox.Width / 2f), -(numberBox.Y + numberBox.Height / 2f));
        Kit.DrawText(g, text, number, numberBox, colour, Line);
        g.Restore(state);
        return left;
    }

    void PaintRing(QuizBoard board, Graphics? g, Rectangle r)
    {
        if (g is null)
            return;
        var limit = QuizRecord.Limit(_asking?.Question.Level ?? QuizLevel.Egg).TotalSeconds;
        var left = _shownAt is { } shown && _stage == Stage.Question ? Math.Max(0, limit - (DateTime.UtcNow - shown).TotalSeconds) : _timedOut ? 0 : limit;
        if (_stage == Stage.Feedback && !_timedOut && _shownAt is { } at)
            left = Math.Max(0, limit - (_feedbackAt - at).TotalSeconds);
        var whole = (int)Math.Ceiling(left);
        var colour = whole <= Warn ? Late : Kit.Rim;
        var stroke = S(6);
        var arc = Rectangle.Inflate(r, -stroke / 2, -stroke / 2);
        using (var track = new Pen(Kit.Band, stroke))
            g.DrawEllipse(track, arc);
        var sweep = (float)(360 * left / limit);
        var beat = _stage == Stage.Question && whole <= Warn ? (float)(0.5 + 0.5 * Math.Sin(left * Math.PI * 4)) : 0f;
        if (beat > 0)
            using (var halo = new Pen(Color.FromArgb((int)(70 * beat), Late), stroke * 2.2f))
                g.DrawEllipse(halo, arc);
        if (sweep > 0)
            using (var pen = new Pen(colour, stroke * (1 + 0.3f * beat)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawArc(pen, arc, -90, sweep);
        var number = Kit.Number(20f, board);
        Kit.DrawText(g, whole.ToString(CultureInfo.CurrentCulture), number, r, whole <= Warn ? Late : Kit.Text, Centred);
    }

    int LayRows(QuizBoard board, Graphics? g, QuizAsking asking, int x, int y, int width, double share)
    {
        var font = Kit.Bold(Kit.BodySize * 1.2f, board);
        var key = Kit.Number(14f, board);
        var height = (int)(S(RowHeight) * share);
        var gap = (int)(S(10) * share);
        for (var i = 0; i < asking.Answers.Count; i++)
        {
            var r = Tile(board, g, new Rectangle(x, y, width, height), i);
            if (g is not null)
            {
                Kit.DrawText(g, (i + 1).ToString(CultureInfo.InvariantCulture), key, new Rectangle(r.X + S(12), r.Y, S(24), r.Height), Kit.Faint, Line | TextFormatFlags.VerticalCenter);
                Kit.DrawText(g, asking.Answers[i].Text, font, new Rectangle(r.X + S(44), r.Y, r.Width - S(88), r.Height), Kit.Text, Line | TextFormatFlags.VerticalCenter);
            }
            Mark(g, r, i);
            Arrived(g, r, i);
            y += height + gap;
        }
        return y - gap;
    }

    int LayPictures(QuizBoard board, Graphics? g, QuizAsking asking, int x, int y, int width, double share)
    {
        var key = Kit.Number(14f, board);
        var gap = (int)(S(10) * share);
        var tileWidth = Math.Max(1, (width - gap) / 2);
        var height = (int)(S(TileHeight) * share);
        for (var i = 0; i < asking.Answers.Count; i++)
        {
            var r = Tile(board, g, new Rectangle(x + i % 2 * (tileWidth + gap), y + i / 2 * (height + gap), tileWidth, height), i);
            if (g is not null)
            {
                Kit.DrawText(g, (i + 1).ToString(CultureInfo.InvariantCulture), key, new Rectangle(r.X + S(12), r.Y + S(8), S(24), key.Height), Kit.Faint, Line);
                if (i < _answerArt.Count && _answerArt[i] is { } art)
                {
                    var fit = Math.Min(1f, Math.Min((r.Width - S(16)) / (float)art.Width, (r.Height - S(16)) / (float)art.Height));
                    var w = (int)(art.Width * fit);
                    var h = (int)(art.Height * fit);
                    g.DrawImage(art, new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
                }
            }
            Mark(g, r, i);
            Arrived(g, r, i);
        }
        return y + (height + gap) * ((asking.Answers.Count + 1) / 2) - gap;
    }

    int LayStatement(QuizBoard board, Graphics? g, QuizAsking asking, int x, int y, int width, double share)
    {
        var gap = S(10);
        var boxWidth = Math.Max(1, (width - gap) / 2);
        var height = (int)(S(RowHeight) * 2 * share);
        var glyphSize = Math.Min(S(44), height - S(16));
        for (var i = 0; i < 2; i++)
        {
            var r = Tile(board, g, new Rectangle(x + i * (boxWidth + gap), y, boxWidth, height), i);
            if (g is not null)
            {
                var glyph = new Rectangle(r.X + (r.Width - glyphSize) / 2, r.Y + (r.Height - glyphSize) / 2, glyphSize, glyphSize);
                if (i == 0)
                    Check(g, glyph, Kit.Leaf, S(6));
                else
                    Cross(g, glyph, Pink, S(6));
            }
            Mark(g, r, i);
            Arrived(g, r, i);
        }
        return y + height;
    }

    Rectangle Tile(QuizBoard board, Graphics? g, Rectangle r, int index)
    {
        var live = _stage == Stage.Question && _shownAt is not null;
        if (live)
            board.Clickable(g, r, () => Pick(index));
        if (g is null)
            return r;
        if (_still is { } still && board.Pointer != still)
            _still = null;
        var lit = live && (_still is null && board.Over(r) || _keyed && _focus == index && board.Focused);
        var right = _answered?.RightIndex ?? _asking?.Right;
        var dx = 0;
        if (_stage == Stage.Feedback && _picked == index && index != right && Since(_feedbackAt) is var shaking and < ShakeMs)
            dx = (int)(Math.Sin(shaking / ShakeMs * Math.PI * 6) * S(7) * (1 - shaking / ShakeMs));
        var drawn = new Rectangle(r.X + dx, r.Y + (int)((1 - Arrive(index)) * S(18)), r.Width, r.Height);
        using var path = Kit.Rounded(drawn, S(10));
        using (var fill = new SolidBrush(lit ? Kit.Button : Well))
            g.FillPath(fill, path);
        if (_stage == Stage.Feedback && _picked == index && index == right)
        {
            var flash = 1 - Math.Clamp(Since(_feedbackAt) / 700, 0, 1);
            if (flash > 0)
                using (var glow = new SolidBrush(Color.FromArgb((int)(90 * flash), Kit.Leaf)))
                    g.FillPath(glow, path);
        }
        using (var edge = new Pen(lit ? Kit.Rim : Kit.Frame, lit ? S(2) : 1))
            g.DrawPath(edge, path);
        return drawn;
    }

    void Mark(Graphics? g, Rectangle r, int index)
    {
        if (g is null || _stage != Stage.Feedback || _asking is null)
            return;
        var right = _answered?.RightIndex ?? _asking.Right;
        var since = Since(_feedbackAt);
        var drawIn = Ease(since / MarkMs);
        if (_picked == index)
        {
            var pulse = 0.5 + 0.5 * Math.Sin(since / 1000 * Math.PI * 3);
            using var path = Kit.Rounded(Rectangle.Inflate(r, S(2), S(2)), S(12));
            using (var glow = new Pen(Color.FromArgb((int)(60 + 70 * pulse), Color.White), S(8)))
                g.DrawPath(glow, path);
            using (var edge = new Pen(Color.White, S(3)))
                g.DrawPath(edge, path);
            if (index != right)
            {
                var size = (int)(Math.Min(r.Height - S(12), S(56)) * (0.4f + 0.6f * drawIn));
                Cross(g, new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size), Color.FromArgb((int)(220 * drawIn), Pink), S(7));
            }
        }
        if (index == right && (_picked != index || _timedOut))
        {
            using (var path = Kit.Rounded(Rectangle.Inflate(r, S(2), S(2)), S(12)))
            using (var edge = new Pen(Color.FromArgb((int)(255 * drawIn), Kit.Leaf), S(4)))
                g.DrawPath(edge, path);
            var full = Math.Min(r.Height - S(16), S(40));
            var size = (int)(full * (0.5f + 0.5f * drawIn));
            var centreY = r.Y + r.Height / 2;
            Check(g, new Rectangle(r.Right - S(14) - (full + size) / 2, centreY - size / 2, size, size), Color.FromArgb((int)(255 * drawIn), Kit.Leaf), S(5));
        }
    }

    void Arrived(Graphics? g, Rectangle r, int index)
    {
        if (g is not null)
            Veil(g, Rectangle.Inflate(r, S(4), S(4)), Arrive(index), Kit.Body);
    }

    void PaintReward(QuizBoard board, Graphics g, int amount, int right, int middle)
    {
        var t = Math.Clamp(Since(_feedbackAt) / FeedbackFor.TotalMilliseconds, 0, 1);
        var alpha = t < 0.7 ? 1f : (float)(1 - (t - 0.7) / 0.3);
        var rise = (int)(Ease(t) * S(26));
        var pop = (float)(0.6 + 0.4 * Ease(t * 3));
        var font = Kit.Bold(Kit.BodySize * 1.15f, board);
        var text = $"+{amount}";
        var textSize = Kit.MeasureText(text, font, Size.Empty, Line);
        var coin = S(26) * pop;
        var x = right - S(12) - textSize.Width - S(4) - coin;
        var y = middle - rise;
        using (var faded = new Bitmap(Math.Max(1, (int)coin + S(8) + textSize.Width), Math.Max(1, Math.Max((int)coin, textSize.Height) + S(4))))
        {
            using (var paint = Graphics.FromImage(faded))
            {
                paint.SmoothingMode = SmoothingMode.AntiAlias;
                paint.InterpolationMode = InterpolationMode.HighQualityBicubic;
                RupeeBox.Coin(paint, amount, new RectangleF(0, (faded.Height - coin) / 2f, coin, coin), _studio.Current);
                Kit.DrawText(paint, text, font, new Rectangle((int)coin + S(4), (faded.Height - textSize.Height) / 2, textSize.Width + S(4), textSize.Height), Kit.Gold, Line);
            }
            using var attributes = new System.Drawing.Imaging.ImageAttributes();
            attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = Math.Clamp(alpha, 0, 1) });
            g.DrawImage(faded, new Rectangle((int)x, y - faded.Height / 2, faded.Width, faded.Height), 0, 0, faded.Width, faded.Height, GraphicsUnit.Pixel, attributes);
        }
    }

    float Arrive(int index) => Ease((Since(_dealtAt) - (index + 1) * StaggerMs) / EnterMs);

    int LayEnd(QuizBoard board, Graphics? g, int width)
    {
        var pad = S(Pad);
        var inner = Math.Max(1, width - pad * 2);
        var headline = Kit.Display(Kit.BodySize * 2.8f, board);
        var cheer = Kit.Regular(Kit.BodySize * 1.3f, board);
        var label = Kit.Bold(Kit.BodySize * 1.1f, board);
        var big = Kit.Number(48f, board);
        var pop = Kit.Bold(Kit.BodySize * 1.3f, board);
        var button = Kit.Bold(Kit.BodySize * 1.05f, board);
        var pillHeight = S(38);
        if (_result is not { } result)
        {
            var back = new Rectangle(pad + (inner - S(220)) / 2, pad * 2, S(220), pillHeight);
            if (g is not null)
                KitButton.PaintPill(g, back, "Back to the quiz", button, true, false, board.Over(back), false);
            board.Clickable(g, back, () => Reset(Stage.Choose));
            return back.Bottom + pad;
        }
        var pending = _quiz.Pending;
        var unpaid = pending > 0
            ? $"{pending.ToString("#,0", CultureInfo.CurrentCulture)} rupees kept for you. Visit a shop in the game to make your first deposit and claim them."
            : null;
        var unpaidHeight = unpaid is null ? 0 : Kit.MeasureText(unpaid, cheer, new Size(inner, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(14);
        var total = headline.Height + S(4) + cheer.Height + S(28) + label.Height + S(4) + big.Height + S(10) + pop.Height + unpaidHeight + S(28) + pillHeight;
        var y = Math.Max(pad, (board.ClientSize.Height - total) / 2);
        var since = Since(_endAt);
        var line = new Rectangle(pad, y, inner, headline.Height);
        if (g is not null)
            Popped(g, line, since, () => Kit.DrawText(g, _headline, headline, line, Kit.Gold, Line | TextFormatFlags.HorizontalCenter));
        y += headline.Height + S(4);
        Draw(g, _cheer, cheer, new Rectangle(pad, y, inner, cheer.Height), Kit.Text, TextFormatFlags.HorizontalCenter);
        y += cheer.Height + S(28);
        var column = Math.Min(S(240), inner / 2);
        var lastX = pad + inner / 2 - column;
        var bestX = pad + inner / 2;
        Draw(g, "Last run", label, new Rectangle(lastX, y, column, label.Height), Kit.Muted, TextFormatFlags.HorizontalCenter);
        Draw(g, "Your best run", label, new Rectangle(bestX, y, column, label.Height), Kit.Muted, TextFormatFlags.HorizontalCenter);
        y += label.Height + S(4);
        var spell = Math.Min(CountMs, 120.0 * Math.Max(1, result.Score));
        var counting = Ease(since / spell);
        var counted = (int)Math.Round(result.Score * counting);
        var best = result.NewBest ? counted : _quiz.Best(result.Level)?.Score ?? result.Score;
        Draw(g, counted.ToString(CultureInfo.CurrentCulture), big, new Rectangle(lastX, y, column, big.Height), counting < 1 ? Kit.Muted : Kit.Text, TextFormatFlags.HorizontalCenter);
        if (!result.NewBest && best == 0)
            Draw(g, "None yet", label, new Rectangle(bestX, y, column, big.Height), Kit.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        else
            Draw(g, best.ToString(CultureInfo.CurrentCulture), big, new Rectangle(bestX, y, column, big.Height), Kit.Gold, TextFormatFlags.HorizontalCenter);
        y += big.Height + S(10);
        var popAt = since - spell;
        if (result.NewBest && g is not null && popAt > 0)
        {
            var mark = new Rectangle(pad, y, inner, pop.Height + S(6));
            Popped(g, mark, popAt, () => Kit.DrawText(g, "New best!", pop, mark, Kit.Gold, Line | TextFormatFlags.HorizontalCenter));
        }
        y += pop.Height;
        if (unpaid is not null)
        {
            if (g is not null)
                Kit.DrawText(g, unpaid, cheer, new Rectangle(pad, y + S(14), inner, unpaidHeight - S(14)), Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            y += unpaidHeight;
        }
        y += S(28);
        var pill = new Rectangle(pad + (inner - S(220)) / 2, y, S(220), pillHeight);
        if (g is not null)
            KitButton.PaintPill(g, pill, "Back to the quiz", button, true, false, board.Over(pill), false);
        board.Clickable(g, new Rectangle(0, 0, width, Math.Max(pill.Bottom + pad, board.ClientSize.Height)), () => Reset(Stage.Choose));
        board.Clickable(g, pill, () => Reset(Stage.Choose));
        return pill.Bottom + pad;
    }

    static void Popped(Graphics g, Rectangle line, double since, Action draw)
    {
        var t = Math.Clamp(since / PopMs, 0, 1);
        var scale = (float)(t < 0.6 ? 0.5 + 0.8 * (t / 0.6) : 1.3 - 0.3 * ((t - 0.6) / 0.4));
        var state = g.Save();
        g.TranslateTransform(line.X + line.Width / 2f, line.Y + line.Height / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-(line.X + line.Width / 2f), -(line.Y + line.Height / 2f));
        draw();
        g.Restore(state);
    }

    static void Draw(Graphics? g, string text, Font font, Rectangle bounds, Color colour, TextFormatFlags flags = TextFormatFlags.Default)
    {
        if (g is not null)
            Kit.DrawText(g, text, font, bounds, colour, Line | flags);
    }
}

public sealed class QuizBoard : KitScrollView
{
    protected override Color Surface => Kit.Body;

    readonly Func<QuizBoard, Graphics?, int, int> _lay;
    readonly Func<Keys, bool> _key;

    public QuizBoard(Func<QuizBoard, Graphics?, int, int> lay, Func<Keys, bool> key)
    {
        _lay = lay;
        _key = key;
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    public Point? Pointer { get; private set; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Pointer = e.Location;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        Pointer = null;
        base.OnMouseLeave(e);
    }

    protected override int Lay(Graphics? g, int width) => _lay(this, g, width);

    public void Clickable(Graphics? g, Rectangle bounds, Action act) => Act(g, bounds, act);

    public bool Over(Rectangle bounds) => Hovered(bounds);

    public override void Refresh() => Relayout();

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => _key(keyData) || base.ProcessCmdKey(ref msg, keyData);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
