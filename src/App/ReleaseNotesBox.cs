using System.Text;
using System.Text.RegularExpressions;

namespace OcarinaNotes;

public sealed class ReleaseNotesBox : RichTextBox
{
    static readonly Regex Inline = new(@"\*\*(.+?)\*\*|__(.+?)__|`([^`]+)`|!?\[([^\]]*)\]\([^)]*\)|(?<![\w*])\*(?![\s*])(.+?)(?<![\s*])\*(?![\w*])|(?<![\w_])_(?![\s_])(.+?)(?<![\s_])_(?![\w_])", RegexOptions.Compiled);
    static readonly Regex Heading = new(@"^\s{0,3}(#{1,6})\s+(.*?)\s*#*\s*$", RegexOptions.Compiled);
    static readonly Regex Bullet = new(@"^(\s*)[-*+]\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex Numbered = new(@"^(\s*)(\d+[.)])\s+(.*)$", RegexOptions.Compiled);
    static readonly Regex Rule = new(@"^\s{0,3}([-*_])(\s*\1){2,}\s*$", RegexOptions.Compiled);

    readonly Dictionary<(FontStyle, float), Font> _fonts = new();
    string _shown = "";

    enum Kind { Text, Heading, Bullet, Numbered, Blank }

    sealed record Block(Kind Kind, int Level, string Marker, StringBuilder Text);

    public ReleaseNotesBox()
    {
        ReadOnly = true;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        WordWrap = true;
        DetectUrls = false;
        BorderStyle = BorderStyle.FixedSingle;
    }

    public void ShowNotes(IReadOnlyList<(string Title, string Notes)> releases)
    {
        var key = string.Join("\u0001", releases.Select(r => r.Title + "\u0002" + r.Notes));
        if (key == _shown)
            return;
        _shown = key;
        Clear();
        for (var i = 0; i < releases.Count; i++)
        {
            if (i > 0)
                Paragraph(Array.Empty<(string, FontStyle)>(), 1f, false, 0);
            Paragraph(new[] { (releases[i].Title, FontStyle.Bold) }, 1.15f, false, 0);
            foreach (var block in Blocks(releases[i].Notes))
                Write(block);
        }
        if (TextLength > 0 && Text.EndsWith('\n'))
        {
            Select(TextLength - 1, 1);
            SelectedText = "";
        }
        Select(TextLength, 0);
        SelectionBullet = false;
        Select(0, 0);
        ScrollToCaret();
    }

    static List<Block> Blocks(string notes)
    {
        var blocks = new List<Block>();
        Block? open = null;
        foreach (var raw in notes.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0)
            {
                open = null;
                if (blocks.Count > 0 && blocks[^1].Kind != Kind.Blank)
                    blocks.Add(new Block(Kind.Blank, 0, "", new StringBuilder()));
                continue;
            }
            if (Rule.IsMatch(line))
            {
                open = null;
                continue;
            }
            Match m;
            if ((m = Heading.Match(line)).Success)
            {
                blocks.Add(new Block(Kind.Heading, m.Groups[1].Length, "", new StringBuilder(m.Groups[2].Value)));
                open = null;
                continue;
            }
            if ((m = Bullet.Match(line)).Success)
            {
                open = new Block(Kind.Bullet, m.Groups[1].Value.Replace("\t", "  ").Length / 2, "", new StringBuilder(m.Groups[2].Value.Trim()));
                blocks.Add(open);
                continue;
            }
            if ((m = Numbered.Match(line)).Success)
            {
                open = new Block(Kind.Numbered, m.Groups[1].Value.Replace("\t", "  ").Length / 2, m.Groups[2].Value, new StringBuilder(m.Groups[3].Value.Trim()));
                blocks.Add(open);
                continue;
            }
            if (open is not null)
            {
                open.Text.Append(' ').Append(line.Trim());
                continue;
            }
            open = new Block(Kind.Text, 0, "", new StringBuilder(line.Trim()));
            blocks.Add(open);
        }
        while (blocks.Count > 0 && blocks[^1].Kind == Kind.Blank)
            blocks.RemoveAt(blocks.Count - 1);
        return blocks;
    }

    void Write(Block block)
    {
        var step = LogicalToDeviceUnits(18);
        switch (block.Kind)
        {
            case Kind.Blank:
                Paragraph(Array.Empty<(string, FontStyle)>(), 1f, false, 0);
                break;
            case Kind.Heading:
                Paragraph(Runs(block.Text.ToString(), FontStyle.Bold), block.Level <= 2 ? 1.1f : 1f, false, 0);
                break;
            case Kind.Bullet:
                Paragraph(Runs(block.Text.ToString(), FontStyle.Regular), 1f, true, block.Level * step);
                break;
            case Kind.Numbered:
                Paragraph(Runs(block.Text.ToString(), FontStyle.Regular).Prepend(($"{block.Marker} ", FontStyle.Regular)), 1f, false, block.Level * step + LogicalToDeviceUnits(4));
                break;
            default:
                Paragraph(Runs(block.Text.ToString(), FontStyle.Regular), 1f, false, 0);
                break;
        }
    }

    static IEnumerable<(string Text, FontStyle Style)> Runs(string text, FontStyle style)
    {
        var at = 0;
        foreach (Match m in Inline.Matches(text))
        {
            if (m.Index > at)
                yield return (text[at..m.Index], style);
            if (m.Groups[1].Success || m.Groups[2].Success)
                foreach (var run in Runs(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, style | FontStyle.Bold))
                    yield return run;
            else if (m.Groups[3].Success)
                yield return (m.Groups[3].Value, style);
            else if (m.Groups[4].Success)
                foreach (var run in Runs(m.Groups[4].Value, style))
                    yield return run;
            else
                foreach (var run in Runs(m.Groups[5].Success ? m.Groups[5].Value : m.Groups[6].Value, style | FontStyle.Italic))
                    yield return run;
            at = m.Index + m.Length;
        }
        if (at < text.Length)
            yield return (text[at..], style);
    }

    void Paragraph(IEnumerable<(string Text, FontStyle Style)> runs, float scale, bool bullet, int indent)
    {
        Select(TextLength, 0);
        SelectionFont = FontFor(FontStyle.Regular, scale);
        SelectionBullet = bullet;
        SelectionIndent = indent;
        SelectionHangingIndent = 0;
        if (bullet)
            BulletIndent = LogicalToDeviceUnits(12);
        foreach (var (text, style) in runs)
        {
            Select(TextLength, 0);
            SelectionFont = FontFor(style, scale);
            SelectionColor = ForeColor;
            SelectedText = text;
        }
        Select(TextLength, 0);
        SelectedText = "\n";
    }

    Font FontFor(FontStyle style, float scale)
    {
        if (!_fonts.TryGetValue((style, scale), out var font))
            _fonts[(style, scale)] = font = new Font(Font.FontFamily, Font.SizeInPoints * scale, style, GraphicsUnit.Point);
        return font;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (var font in _fonts.Values)
                font.Dispose();
        base.Dispose(disposing);
    }
}
