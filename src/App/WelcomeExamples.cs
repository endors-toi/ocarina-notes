namespace OcarinaNotes;

public sealed class WelcomeExamples
{
    static readonly (string Text, int Share, bool Have)[] Finds =
    {
        ("Obtained Lens of Truth", 97, true),
        ("Cleared Forest Temple", 81, true),
        ("Unlocked Adult's Wallet", 58, false)
    };

    static readonly string[] FactLines =
    {
        "You obtained Lens of Truth earlier than 90% of players.",
        "Average run time by this point is 25h. You got 10h. Speedrunning I see?",
        "You are 10 skulltulas short of the typical player. Keep up!"
    };

    const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;

    readonly Func<int, int> _s;
    readonly Func<double, double> _appear;
    readonly Func<double> _age;

    public WelcomeExamples(Func<int, int> s, Func<double, double> appear, Func<double> age)
    {
        _s = s;
        _appear = appear;
        _age = age;
    }

    int S(int value) => _s(value);

    public void Heroes(Graphics g, Rectangle panel, double alpha, Font label, Font path)
    {
        WelcomeArt.Panel(g, panel, S(8), alpha);
        var inner = Rectangle.Inflate(panel, -S(18), -S(12));
        const int gap = 24;
        var column = (inner.Width - S(gap)) / 2;
        var left = new Rectangle(inner.X, inner.Y, column, S(22));
        var right = new Rectangle(inner.X + column + S(gap), inner.Y, column, S(22));
        Kit.DrawText(g, "Players near 42%", label, left, WelcomeArt.Fade(Kit.Gold, alpha), Flags);
        Kit.DrawText(g, "You", label, right, WelcomeArt.Fade(Kit.Gold, alpha), Flags);
        var row = S(24);
        for (var i = 0; i < Finds.Length; i++)
        {
            var (text, share, have) = Finds[i];
            var a = alpha * _appear(0.2 + i * 0.08);
            var y = inner.Y + S(26) + i * row;
            var shareWidth = S(34);
            var trackWidth = S(72);
            var nameWidth = column - shareWidth - S(8) - trackWidth - S(8);
            Kit.DrawText(g, text, path, new Rectangle(left.X, y, nameWidth, row), WelcomeArt.Fade(Kit.Text, a), Flags | TextFormatFlags.EndEllipsis);
            var track = new RectangleF(left.X + nameWidth + S(8), y + row / 2f - S(4), trackWidth, S(8));
            using (var rounded = Kit.Rounded(track, S(4)))
            using (var fill = new SolidBrush(WelcomeArt.Fade(Kit.Band, a)))
                g.FillPath(fill, rounded);
            var grown = (float)WelcomeArt.EaseOut(WelcomeArt.Clamp((_age() - 0.3 - i * 0.08) / 0.6));
            var filled = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * share / 100f * grown), track.Height);
            using (var rounded = Kit.Rounded(filled, S(4)))
            using (var fill = new SolidBrush(WelcomeArt.Fade(Kit.Rim, a)))
                g.FillPath(fill, rounded);
            Kit.DrawText(g, $"{share}%", label, new Rectangle(left.Right - shareWidth, y, shareWidth, row), WelcomeArt.Fade(Kit.Text, a), Flags | TextFormatFlags.Right);

            Kit.DrawText(g, text, path, new Rectangle(right.X, y, column - S(28), row), WelcomeArt.Fade(Kit.Text, a), Flags | TextFormatFlags.EndEllipsis);
            if (have)
                WelcomeArt.CheckMark(g, new Rectangle(right.Right - S(18), y + (row - S(14)) / 2, S(14), S(14)), WelcomeArt.Fade(Kit.Leaf, a));
            else
                Kit.DrawText(g, "–", label, new Rectangle(right.Right - S(18), y, S(18), row), WelcomeArt.Fade(Kit.Faint, a), Flags | TextFormatFlags.Right);
        }
    }

    public void Facts(Graphics g, Rectangle panel, double alpha, Font label, Font path)
    {
        WelcomeArt.Panel(g, panel, S(8), alpha);
        var inner = Rectangle.Inflate(panel, -S(18), -S(12));
        Kit.DrawText(g, "Facts near your percent", label, new Rectangle(inner.X, inner.Y, inner.Width, S(22)), WelcomeArt.Fade(Kit.Gold, alpha), Flags);
        var row = S(24);
        for (var i = 0; i < FactLines.Length; i++)
        {
            var a = alpha * _appear(0.34 + i * 0.08);
            var y = inner.Y + S(26) + i * row;
            WelcomeArt.CheckMark(g, new Rectangle(inner.X, y + (row - S(14)) / 2, S(14), S(14)), WelcomeArt.Fade(Kit.Gold, a));
            Kit.DrawText(g, FactLines[i], path, new Rectangle(inner.X + S(26), y, inner.Width - S(26), row), WelcomeArt.Fade(Kit.Text, a), Flags | TextFormatFlags.EndEllipsis);
        }
    }
}
