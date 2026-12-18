using System.Globalization;

namespace OcarinaNotes;

public sealed class PlayFiguresView : Control
{
    const int NavShare = 22;
    const int NavLeast = 190;
    const int NavMost = 250;
    const int Gap = 18;

    readonly FiguresNav _nav = new();
    readonly FiguresTable _table;
    PlayLedgerModel? _model;
    string _section;

    public event Action<string>? SectionChosen;

    public PlayFiguresView(string section, Action<DateTime> openDay)
    {
        _section = section;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        _table = new FiguresTable(openDay);
        _nav.Chosen += id =>
        {
            Open(id, null);
            SectionChosen?.Invoke(id);
        };
        Controls.Add(_nav);
        Controls.Add(_table);
    }

    public string Section => _section;

    int S(int value) => LogicalToDeviceUnits(value);

    public void Show(PlayLedgerModel model)
    {
        _model = model;
        if (model.Sections.All(s => s.Id != _section))
            _section = model.Sections[0].Id;
        Refresh(null, false);
    }

    public void Open(string section, string? pin)
    {
        _section = section;
        Refresh(pin, true);
    }

    public void Find(string text) => _table.Find(text);

    public (string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows)? Table() => _table.Table();

    void Refresh(string? pin, bool moved)
    {
        if (_model is not { } model)
            return;
        _nav.Show(model.Sections, _section);
        _table.Show(model, model.Sections.First(s => s.Id == _section), pin, moved);
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (Width <= 0 || Height <= 0)
            return;
        var nav = Math.Clamp(Width * NavShare / 100, S(NavLeast), S(NavMost));
        _nav.Bounds = new Rectangle(0, 0, nav, Height);
        _table.Bounds = new Rectangle(nav + S(Gap), 0, Math.Max(0, Width - nav - S(Gap)), Height);
    }
}

public sealed class FiguresNav : WorldBody
{
    IReadOnlyList<LedgerSection> _sections = Array.Empty<LedgerSection>();
    string _selected = "";

    public event Action<string>? Chosen;

    public void Show(IReadOnlyList<LedgerSection> sections, string selected)
    {
        _sections = sections;
        _selected = selected;
        Relayout();
    }

    protected override int Lay(Graphics? g, int width)
    {
        var over = Kit.Bold(Kit.BodySize * 0.82f, this);
        var y = S(14);
        Draw(g, "SECTIONS", over, new Rectangle(S(12), y, width - S(12), over.Height), Kit.Plain);
        y += over.Height + S(10);
        var body = Body;
        var strong = Strong;
        var small = Small;
        var height = body.Height + S(16);
        foreach (var section in _sections)
        {
            var box = new Rectangle(0, y, width - S(2), height);
            var selected = section.Id == _selected;
            if (g is not null && (selected || Hovered(box)))
            {
                using (var fill = new SolidBrush(selected ? Color.FromArgb(26, Kit.Rim) : Color.FromArgb(10, Kit.Text)))
                    g.FillRectangle(fill, box);
                if (selected)
                    using (var bar = new SolidBrush(Kit.Rim))
                        g.FillRectangle(bar, box.X, box.Y, S(3), box.Height);
            }
            var count = section.Rows.Count.ToString(CultureInfo.CurrentCulture);
            var countWidth = TextWidth(count, small) + S(4);
            Draw(g, section.Name, selected ? strong : body, new Rectangle(box.X + S(12), box.Y, Math.Max(1, box.Width - countWidth - S(30)), box.Height), selected ? Kit.Text : Kit.Muted, TextFormatFlags.VerticalCenter);
            Draw(g, count, small, new Rectangle(box.Right - S(12) - countWidth, box.Y, countWidth, box.Height), Kit.Plain, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            if (!selected)
            {
                var id = section.Id;
                Act(g, box, () => Chosen?.Invoke(id));
            }
            y += height + S(2);
        }
        return y;
    }
}
