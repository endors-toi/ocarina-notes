using System.Drawing.Drawing2D;
using System.Globalization;

namespace OcarinaNotes;

public sealed class HallView : JournalPageView
{
    const int Gap = 18;
    internal const int SideShare = 32;
    internal const int SideLeast = 280;
    internal const int SideMost = 380;
    const int CountHeight = 200;
    const int Records = 0;
    const int Boards = 1;

    readonly CurrentGame _game;
    readonly WorldBar _bar;
    readonly KitLabel _infoLine;
    readonly WorldView _boards;
    readonly KitCard _foesCard;
    readonly KitCard _countCard;
    readonly KitCard _rushCard;
    readonly FoeTimesView _foes;
    readonly HallCountView _count;
    readonly RushView _rush;
    string _shown = "";
    int _tab = Records;

    public HallView(MapSync sync, WorldService world, MessageNames names, StudioArt studio, Config config, Action saveConfig, Action<JournalPage> navigate, Logger log)
    {
        _game = sync.Game;
        _bar = new WorldBar(new[] { "Your Records", "Leaderboards" }, WorldView.HallInfo);
        _bar.SectionChosen += Choose;
        _infoLine = new KitLabel { Text = _bar.Info.Line, TextAlign = ContentAlignment.MiddleRight, ForeColor = Kit.Faint, BackColor = Kit.Body, AutoSize = false, Visible = false };
        _bar.Info.Toggled += () =>
        {
            _infoLine.Visible = _bar.Info.Open;
            PerformLayout();
        };
        _boards = new WorldView(WorldSection.Hall, _bar, world, names, sync, studio, config, saveConfig, navigate, log) { Visible = false };
        _foes = new FoeTimesView(names, studio, log);
        _count = new HallCountView();
        _rush = new RushView();
        _foesCard = new KitCard("Rematch times", _foes);
        _countCard = new KitCard("Foes defeated", _count);
        _rushCard = new KitCard("Boss rush", _rush);
        Controls.Add(_infoLine);
        Controls.Add(_boards);
        Controls.Add(_foesCard);
        Controls.Add(_countCard);
        Controls.Add(_rushCard);
        Controls.Add(_bar);
        _bar.Show(Array.Empty<string>(), false);
        Kit.Follow(this, () =>
        {
            PerformLayout();
            Invalidate(true);
        });
    }

    void Choose(int tab)
    {
        _tab = tab;
        _bar.Select(tab);
        var boards = tab == Boards;
        _foesCard.Visible = !boards;
        _countCard.Visible = !boards;
        _rushCard.Visible = !boards;
        _boards.Visible = boards;
        if (boards)
            _boards.Entering();
        else
        {
            _boards.Leaving();
            _bar.Show(Array.Empty<string>(), false);
        }
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var gap = S(Gap);
        _bar.Bounds = new Rectangle(0, 0, Width, _bar.Height);
        var below = _bar.Bottom;
        if (_infoLine.Visible)
        {
            _infoLine.Font = _bar.Info.LineFont;
            _infoLine.Bounds = new Rectangle(0, below + S(4), Width, _infoLine.Font.Height + S(4));
            below = _infoLine.Bottom;
        }
        var top = below + gap;
        var height = Math.Max(0, Height - top);
        _boards.Bounds = new Rectangle(0, top, Width, height);
        var side = Math.Clamp((Width - gap) * SideShare / 100, S(SideLeast), S(SideMost));
        var left = Math.Max(0, Width - side - gap);
        var count = Math.Min(S(CountHeight), Math.Max(0, (height - gap) / 2));
        _foesCard.Bounds = new Rectangle(0, top, left, height);
        _countCard.Bounds = new Rectangle(left + gap, top, side, count);
        _rushCard.Bounds = new Rectangle(left + gap, top + count + gap, side, Math.Max(0, height - count - gap));
    }

    public override void Entering()
    {
        if (_tab == Boards)
            _boards.Entering();
        Tick();
    }

    public override void Leaving()
    {
        _bar.Info.Close();
        _boards.Leaving();
    }

    public override void RefreshView()
    {
        if (_tab == Boards)
            _boards.RefreshView();
    }

    public override void Tick()
    {
        if (IsDisposed)
            return;
        var records = _game.Records();
        var shown = records is null ? "" : $"{records.Live}|{string.Join(";", records.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value}"))}";
        if (shown == _shown)
            return;
        _shown = shown;
        _foes.Show(records);
        _count.Show(records);
        _rush.Show(records);
    }

    public override void ArtChanged()
    {
        _foes.Invalidate();
        _boards.ArtChanged();
    }
}

public sealed class FoeTimesView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    internal const int TileWidth = 190;
    const int TileHeight = 104;
    internal const int Gap = 10;
    internal const int ArtHeight = 30;
    const float Numeral = 22f;
    const string TeamPrefix = "EnemyTeam_";

    readonly MessageNames _names;
    readonly StudioArt _studio;
    readonly Logger _log;
    readonly HashSet<string> _raw = new(StringComparer.Ordinal);
    KeptRecords? _records;

    public FoeTimesView(MessageNames names, StudioArt studio, Logger log)
    {
        _names = names;
        _studio = studio;
        _log = log;
    }

    public void Show(KeptRecords? records)
    {
        _records = records;
        Relayout();
    }

    string FoeName(string foe)
    {
        for (var id = foe; id.IndexOf('_') > 0; id = id[..id.LastIndexOf('_')])
            if (_names.Find(id) is { } name)
                return name;
        if (_raw.Add(foe))
            _log.Write($"Hall: {foe} has no name in the game's messages; shown by its id");
        return foe;
    }

    internal static string BossCard(string foe) => foe.StartsWith(TeamPrefix, StringComparison.Ordinal)
        ? StudioArt.BossPrefix + foe[TeamPrefix.Length..]
        : foe;

    protected override int Lay(Graphics? g, int width)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        if (_records is not { } records)
        {
            Draw(g, "No Hall of Fallen Foes records from the game yet.", body, new Rectangle(0, 0, width, body.Height), Kit.Faint);
            Draw(g, "They arrive with the first read once a save is loaded.", body, new Rectangle(0, body.Height + S(4), width, body.Height), Kit.Faint);
            return body.Height * 2 + S(4);
        }
        var gap = S(Gap);
        var columns = Math.Max(1, (width + gap) / (S(TileWidth) + gap));
        var tileWidth = Math.Max(1, (width - gap * (columns - 1)) / columns);
        var bold = Kit.Bold(Kit.BodySize, this);
        var small = Kit.Regular(Kit.BodySize * 0.9f, this);
        var numeral = Kit.Number(Numeral, this);
        var art = _studio.Current;
        var y = 0;
        for (var i = 0; i < HallRecords.Order.Length; i++)
        {
            var foe = HallRecords.Order[i];
            var tile = new Rectangle(i % columns * (tileWidth + gap), i / columns * (S(TileHeight) + gap), tileWidth, S(TileHeight));
            y = tile.Bottom;
            Tile(g, tile);
            var name = FoeName(foe);
            var card = art?.Bosses.GetValueOrDefault(BossCard(foe));
            var nameTop = tile.Y + S(8) + S(ArtHeight) + S(4);
            var valueTop = nameTop + bold.Height + S(4);
            if (card is not null)
            {
                if (g is not null)
                    DrawCard(g, card.Bitmap, new Rectangle(tile.X + S(8), tile.Y + S(8), tile.Width - S(16), valueTop - S(4) - tile.Y - S(8)));
            }
            else
            {
                var artBox = new Rectangle(tile.X + S(8), tile.Y + S(8), tile.Width - S(16), S(ArtHeight));
                if (g is not null)
                    JournalArt.PlainDiamond(g, new PointF(artBox.X + artBox.Width / 2f, artBox.Y + artBox.Height / 2f), Kit.Plain);
                Draw(g, name, bold, new Rectangle(tile.X + S(6), nameTop, tile.Width - S(12), bold.Height), Kit.Text, TextFormatFlags.HorizontalCenter);
            }
            var valueBox = new Rectangle(tile.X + S(4), valueTop, tile.Width - S(8), Math.Max(0, tile.Bottom - valueTop - S(4)));
            var have = records.Flag($"{HallRecords.TimeTrial}.{foe}.HaveRecordedTime");
            var best = records.Number($"{HallRecords.TimeTrial}.{foe}.BestTimeFrame");
            if (have == true && best is { } frames)
                Draw(g, HallRecords.Time(frames / 600), numeral, valueBox, Kit.Rim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            else if (have == false)
                Draw(g, "No record yet", small, valueBox, Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            else
                Draw(g, "Not known", small, valueBox, Kit.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        return y;
    }

    internal static void DrawCard(Graphics g, Bitmap card, Rectangle box)
    {
        var scale = Math.Min(box.Width / (float)card.Width, box.Height / (float)card.Height);
        var w = card.Width * scale;
        var h = card.Height * scale;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(card, new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h));
        g.Restore(state);
    }
}

public sealed class HallCountView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const float Numeral = 34f;
    public const string Uncounted = "Available on next visit to the Hall of Fallen Foes";

    KeptRecords? _records;

    public void Show(KeptRecords? records)
    {
        _records = records;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        var wrap = TextFormatFlags.WordBreak;
        if (HallRecords.Count(_records) is not (var defeated, var total, _))
        {
            var height = Kit.MeasureText(Uncounted, body, new Size(Math.Max(1, width), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            if (g is not null)
                Kit.DrawText(g, Uncounted, body, new Rectangle(0, 0, width, height), Kit.Faint, wrap | TextFormatFlags.NoPrefix);
            return height;
        }
        var numeral = Kit.Number(Numeral, this);
        var count = defeated.ToString("#,0", CultureInfo.CurrentCulture);
        var countWidth = Kit.MeasureText(count, numeral, Size.Empty, Line).Width;
        Draw(g, count, numeral, new Rectangle(0, 0, countWidth + S(2), numeral.Height), Kit.Rim);
        var of = $"of {total.ToString("#,0", CultureInfo.CurrentCulture)}";
        Draw(g, of, body, new Rectangle(countWidth + S(8), numeral.Height - body.Height - S(4), Math.Max(0, width - countWidth - S(8)), body.Height), Kit.Muted);
        var y = numeral.Height + S(6);
        Bar(g, new Rectangle(0, y, width - S(2), S(8)), total > 0 ? defeated / (double)total : 0, Kit.Rim);
        y += S(8);
        return y;
    }
}

public sealed class RushView : KitScrollView
{
    protected override Color Surface => Kit.Body;

    const float Numeral = 24f;
    KeptRecords? _records;

    public void Show(KeptRecords? records)
    {
        _records = records;
        Relayout();
    }

    static string? Shown(KeptRecords records, string minute, string second, string hundredths) =>
        records.Number(minute) is { } m && records.Number(second) is { } s && records.Number(hundredths) is { } c
            ? $"{m}:{s:00}.{c:00}"
            : null;

    protected override int Lay(Graphics? g, int width)
    {
        var body = Kit.Regular(Kit.BodySize, this);
        if (_records is not { } records)
        {
            Draw(g, "Not known yet.", body, new Rectangle(0, 0, width, body.Height), Kit.Faint);
            return body.Height;
        }
        var numeral = Kit.Number(Numeral, this);
        var bold = Kit.Bold(Kit.BodySize, this);
        var y = 0;
        var any = false;
        foreach (var slot in HallRecords.Slots)
        {
            Draw(g, slot.Label, bold, new Rectangle(0, y, width, bold.Height), Kit.Muted);
            y += bold.Height + S(2);
            var recorded = HallRecords.Recorded(records, slot.Best, slot.Have);
            var time = recorded == true ? Shown(records, slot.Minute, slot.Second, slot.Hundredths) : null;
            any |= recorded == true;
            if (time is not null)
            {
                Draw(g, time, numeral, new Rectangle(0, y, width, numeral.Height), Kit.Rim);
                y += numeral.Height;
            }
            else
            {
                Draw(g, recorded is null ? "Not known" : "No record yet", body, new Rectangle(0, y, width, body.Height), Kit.Faint);
                y += body.Height;
            }
            y += S(12);
        }
        Draw(g, "Last rush", bold, new Rectangle(0, y, width, bold.Height), Kit.Muted);
        y += bold.Height + S(2);
        var last = any ? Shown(records, "DreamWorld_ResultMinute", "DreamWorld_ResultSecond", "DreamWorld_ResultMilliSecond") : null;
        if (last is not null)
        {
            Draw(g, last, numeral, new Rectangle(0, y, width, numeral.Height), Kit.Rim);
            y += numeral.Height;
        }
        else
        {
            Draw(g, "No rush finished yet", body, new Rectangle(0, y, width, body.Height), Kit.Faint);
            y += body.Height;
        }
        return y;
    }
}
