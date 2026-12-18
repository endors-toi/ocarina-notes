using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using BepuPhysics;
using BepuUtilities;

namespace OcarinaNotes;

public sealed partial class PlaygroundView
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_broken is not null)
        {
            Notice(g, ClientRectangle, _broken);
            return;
        }
        if (_frame is not null && _framed)
            g.DrawImageUnscaled(_frame, 0, 0);
        if (_scene is { HasRupees: false } || (_studio.Current is { RupeeModels: null }))
        {
            Notice(g, _tableArea, NoRupees);
            Notice(g, _stage, NoRupees);
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        PaintBand(g);
        using (var edge = new Pen(Kit.Band))
        using (var path = Kit.Rounded(new RectangleF(_stage.X + 0.5f, _stage.Y + 0.5f, _stage.Width - 1, _stage.Height - 1), S(6)))
            g.DrawPath(edge, path);
        PaintSpeech(g);
        PaintRows(g);
        PaintHints(g);
        PaintTargets(g);
        PaintTags(g);
        PaintSwing(g);
        PaintDial(g);
        PaintTint(g);
        PaintShutter(g);
    }

    void PaintTint(Graphics g)
    {
        if (_tint <= 0)
            return;
        using var shade = new SolidBrush(Color.FromArgb((int)Math.Round(TintAlpha * Smooth(_tint)), 0x05, 0x03, 0x02));
        g.FillRectangle(shade, _tableArea);
    }

    void PaintShutter(Graphics g)
    {
        if (_shutter <= 0)
            return;
        var height = (int)Math.Round(_tableArea.Height * _shutter);
        if (height <= 0)
            return;
        var cover = new Rectangle(_tableArea.X, _tableArea.Y, _tableArea.Width, height);
        var slat = S(34);
        var state = g.Save();
        g.SetClip(cover);
        if (_shutterArt is { } art)
        {
            using var brush = new TextureBrush(art, WrapMode.TileFlipX);
            brush.ScaleTransform(slat / (float)art.Height, slat / (float)art.Height, MatrixOrder.Append);
            brush.TranslateTransform(cover.X, cover.Bottom % slat, MatrixOrder.Append);
            g.FillRectangle(brush, cover);
        }
        else
            using (var plain = new SolidBrush(Kit.Raised))
                g.FillRectangle(plain, cover);
        using (var groove = new Pen(Color.FromArgb(200, 0x0C, 0x08, 0x05), Math.Max(2, S(3))))
        using (var lip = new Pen(Color.FromArgb(70, 0xFF, 0xF0, 0xD8), 1))
            for (var y = cover.Bottom - slat; y > cover.Y - slat; y -= slat)
            {
                g.DrawLine(groove, cover.X, y, cover.Right, y);
                g.DrawLine(lip, cover.X, y + Math.Max(2, S(3)), cover.Right, y + Math.Max(2, S(3)));
            }
        var rail = new Rectangle(cover.X, cover.Bottom - S(12), cover.Width, S(12));
        using (var bar = new LinearGradientBrush(rail, Color.FromArgb(0x3A, 0x30, 0x28), Color.FromArgb(0x16, 0x10, 0x0C), LinearGradientMode.Vertical))
            g.FillRectangle(bar, rail);
        g.Restore(state);
    }

    void PaintHints(Graphics g)
    {
        if (_table is null)
            return;
        var hints = new (Mouse Button, string Text)[]
        {
            (Mouse.Left, "Move Rupees"),
            (Mouse.Middle, "Zoom/Pan"),
            (Mouse.Right, "Rotate")
        };
        var font = Kit.Regular(Kit.BodySize * 0.95f, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        var line = font.Height + S(8);
        var icon = line;
        var gap = S(4);
        var spacing = S(18);
        var widths = hints.Select(h => Kit.MeasureText(h.Text, font, Size.Empty, flags).Width).ToArray();
        var width = widths.Sum(w => icon + gap + w) + spacing * (hints.Length - 1);
        var x = _tableArea.Right - S(16) - width;
        var y = _tableArea.Bottom - S(14) - line;
        if (x >= _tableArea.X + S(12) && y >= _tableArea.Y + S(12))
        {
            var glyphs = _prompts is null ? null : Kit.Of(_prompts, Kit.BodySize * 2.3f);
            for (var i = 0; i < hints.Length; i++)
            {
                var box = new Rectangle(x, y, icon, line);
                if (glyphs is not null)
                    Kit.DrawText(g, Glyph(hints[i].Button), glyphs, Rectangle.Inflate(box, S(12), S(14)), Kit.Text,
                        TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                else
                    PlainMouse(g, box, hints[i].Button);
                x += icon + gap;
                Kit.DrawText(g, hints[i].Text, font, new Rectangle(x, y, widths[i] + S(2), line), Kit.Muted, flags);
                x += widths[i] + spacing;
            }
        }
        var keys = new (string Key, string Text)[]
        {
            ("Shift", "Triple strength"),
            ("Ctrl", "Whirlwind"),
            ("Alt", "Air explosion")
        };
        var keyFont = Kit.Bold(Kit.BodySize * 0.85f, this);
        var keyWidths = keys.Select(k => Kit.MeasureText(k.Key, keyFont, Size.Empty, flags).Width + S(14)).ToArray();
        var textWidths = keys.Select(k => Kit.MeasureText(k.Text, font, Size.Empty, flags).Width).ToArray();
        var keyGap = S(6);
        var keysWidth = keys.Select((_, i) => keyWidths[i] + keyGap + textWidths[i]).Sum() + spacing * (keys.Length - 1);
        var keyX = _tableArea.Right - S(16) - keysWidth;
        var keyY = y - line - S(4);
        if (keyX < _tableArea.X + S(12) || keyY < _tableArea.Y + S(12))
            return;
        var centered = flags | TextFormatFlags.HorizontalCenter;
        for (var i = 0; i < keys.Length; i++)
        {
            var cap = new Rectangle(keyX, keyY, keyWidths[i], line);
            using (var path = Kit.Rounded(new RectangleF(cap.X + 0.5f, cap.Y + 0.5f, cap.Width - 1, cap.Height - 1), S(4)))
            {
                using (var fill = new SolidBrush(Kit.Raised))
                    g.FillPath(fill, path);
                using var edge = new Pen(Kit.Band);
                g.DrawPath(edge, path);
            }
            Kit.DrawText(g, keys[i].Key, keyFont, cap, Kit.Text, centered);
            keyX += keyWidths[i] + keyGap;
            Kit.DrawText(g, keys[i].Text, font, new Rectangle(keyX, keyY, textWidths[i] + S(2), line), Kit.Muted, flags);
            keyX += textWidths[i] + spacing;
        }
    }

    static string Glyph(Mouse button) => button switch
    {
        Mouse.Left => "\uF701",
        Mouse.Right => "\uF702",
        _ => "\uF704"
    };

    void PlainMouse(Graphics g, Rectangle box, Mouse button)
    {
        var h = box.Height * 0.72f;
        var w = h * 0.62f;
        var body = new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        var split = body.Y + h * 0.42f;
        using var pen = new Pen(Kit.Text, Math.Max(1, S(2) * 0.75f));
        using var brush = new SolidBrush(Kit.Text);
        var state = g.Save();
        using (var path = Kit.Rounded(body, w / 2))
        {
            g.SetClip(path, CombineMode.Intersect);
            if (button == Mouse.Left)
                g.FillRectangle(brush, body.X, body.Y, w / 2, split - body.Y);
            else if (button == Mouse.Right)
                g.FillRectangle(brush, body.X + w / 2, body.Y, w / 2, split - body.Y);
            g.Restore(state);
            g.DrawPath(pen, path);
        }
        g.DrawLine(pen, body.X, split, body.Right, split);
        g.DrawLine(pen, body.X + w / 2, body.Y, body.X + w / 2, split);
        if (button == Mouse.Middle)
            g.FillRectangle(brush, body.X + w / 2 - w * 0.09f, body.Y + h * 0.12f, w * 0.18f, h * 0.2f);
    }

    void PaintTargets(Graphics g)
    {
        if (_table is null)
            return;
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
        var state = g.Save();
        g.SetClip(_tableArea);
        var label = Kit.Number(Kit.BodySize * 1.6f, this);
        foreach (var (at, text) in _labels)
            if (!float.IsNaN(at.X))
                Kit.DrawText(g, text, label, new Rectangle((int)at.X - S(60), (int)at.Y - label.Height / 2, S(120), label.Height), Kit.Muted, flags);
        var pop = Kit.Number(Kit.BodySize * 2.2f, this);
        foreach (var (at, text, fade) in _popsAt)
            if (!float.IsNaN(at.X))
                Kit.DrawText(g, text, pop, new Rectangle((int)at.X - S(80), (int)at.Y - pop.Height / 2, S(160), pop.Height), Color.FromArgb((int)(255 * Math.Clamp(fade, 0, 1)), Kit.Gold), flags);
        g.Restore(state);
    }

    void PaintSwing(Graphics g)
    {
        if (_table is null)
            return;
        var numeral = Kit.Number(Kit.BodySize * 1.15f, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var x = _tableArea.X + S(16);
        if (_table.Left is { } left)
        {
            var clock = $"0:{(int)MathF.Ceiling(left):00}";
            var clockSize = Kit.MeasureText(clock, numeral, Size.Empty, flags);
            var pill = new Rectangle(x, _tableArea.Y + S(14), clockSize.Width + S(20), numeral.Height + S(8));
            using (var path = Kit.Pill(pill))
            {
                using (var fill = new SolidBrush(Color.FromArgb(220, 0x10, 0x0A, 0x06)))
                    g.FillPath(fill, path);
                using var edge = new Pen(Kit.Rim);
                g.DrawPath(edge, path);
            }
            Kit.DrawText(g, clock, numeral, new Rectangle(pill.X + S(10), pill.Y + S(4), clockSize.Width + S(2), numeral.Height), left <= 5 ? Kit.Gold : Kit.Text, flags);
            x = pill.Right + S(8);
        }
        if (_swing == 0)
            return;
        var text = (_swing > 0 ? "+" : "−") + Math.Abs(_swing).ToString("#,0", CultureInfo.CurrentCulture);
        var size = Kit.MeasureText(text, numeral, Size.Empty, flags);
        var coin = numeral.Height;
        var width = S(8) + (int)(coin * 0.75f) + S(4) + size.Width + S(10);
        var card = new RectangleF(x, _tableArea.Y + S(14), width, numeral.Height + S(8));
        using (var path = Kit.Pill(Rectangle.Round(card)))
        {
            using (var fill = new SolidBrush(Color.FromArgb(220, 0x10, 0x0A, 0x06)))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.Rim);
            g.DrawPath(edge, path);
        }
        RupeeBox.Coin(g, Math.Max(1, Math.Abs(_swing)), new RectangleF(card.X + S(8), card.Y + S(4), coin * 0.75f, coin), _studio.Current);
        Kit.DrawText(g, text, numeral, new Rectangle((int)card.X + S(8) + (int)(coin * 0.75f) + S(4), (int)card.Y + S(4), size.Width + S(2), numeral.Height), _swing > 0 ? Kit.Gold : Kit.Muted, flags);
    }

    void PaintTags(Graphics g)
    {
        var numeral = Kit.Number(Kit.BodySize * 1.15f, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var state = g.Save();
        g.SetClip(_tableArea);
        foreach (var (at, value) in _tags)
        {
            var text = value.ToString("#,0", CultureInfo.CurrentCulture);
            var size = Kit.MeasureText(text, numeral, Size.Empty, flags);
            var coin = numeral.Height;
            var width = S(8) + (int)(coin * 0.75f) + S(4) + size.Width + S(10);
            var height = numeral.Height + S(8);
            var card = new RectangleF(at.X - width / 2f, at.Y - S(12) - height, width, height);
            using (var path = Kit.Pill(Rectangle.Round(card)))
            {
                using (var fill = new SolidBrush(Color.FromArgb(220, 0x10, 0x0A, 0x06)))
                    g.FillPath(fill, path);
                using var edge = new Pen(Kit.Rim);
                g.DrawPath(edge, path);
            }
            RupeeBox.Coin(g, Math.Max(1, value), new RectangleF(card.X + S(8), card.Y + S(4), coin * 0.75f, coin), _studio.Current);
            Kit.DrawText(g, text, numeral, new Rectangle((int)card.X + S(8) + (int)(coin * 0.75f) + S(4), (int)card.Y + S(4), size.Width + S(2), numeral.Height), Kit.Text, flags);
        }
        g.Restore(state);
    }

    void PaintDial(Graphics g)
    {
        if (_dialAnchor is not { } anchor)
            return;
        var numeral = Kit.Number(Kit.BodySize * 1.7f, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
        int pad = S(8), digit = S(30), gap = S(4), arrow = S(20), check = S(36);
        var width = pad + 3 * digit + 2 * gap + S(10) + check + pad;
        var height = pad + arrow + numeral.Height + arrow + pad;
        var x = Math.Clamp((int)(anchor.X - width / 2f), _tableArea.X + S(8), Math.Max(_tableArea.X + S(8), _tableArea.Right - width - S(8)));
        var y = Math.Clamp((int)anchor.Y - S(12) - height, _tableArea.Y + S(8), Math.Max(_tableArea.Y + S(8), _tableArea.Bottom - height - S(8)));
        _dialCard = new Rectangle(x, y, width, height);
        using (var path = Kit.Rounded(new RectangleF(x + 0.5f, y + 0.5f, width - 1, height - 1), S(6)))
        {
            using (var fill = new SolidBrush(Color.FromArgb(235, Kit.Raised)))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.Band);
            g.DrawPath(edge, path);
        }
        using var arrows = new SolidBrush(Kit.Muted);
        for (var i = 0; i < _dial.Length; i++)
        {
            var left = x + pad + i * (digit + gap);
            _dialUp[i] = new Rectangle(left, y + pad, digit, arrow);
            _dialDown[i] = new Rectangle(left, y + pad + arrow + numeral.Height, digit, arrow);
            Triangle(g, arrows, _dialUp[i], true);
            Triangle(g, arrows, _dialDown[i], false);
            var face = new Rectangle(left, y + pad + arrow, digit, numeral.Height);
            using (var well = new SolidBrush(Color.FromArgb(200, 0x10, 0x0A, 0x06)))
            using (var path = Kit.Rounded(new RectangleF(face.X + 0.5f, face.Y + 0.5f, face.Width - 1, face.Height - 1), S(4)))
                g.FillPath(well, path);
            Kit.DrawText(g, _dial[i].ToString(CultureInfo.InvariantCulture), numeral, face, Kit.Rim, flags);
        }
        _dialCheck = new Rectangle(x + width - pad - check, y + (height - check) / 2, check, check);
        var ready = _dial.Any(d => d > 0);
        using (var path = Kit.Rounded(new RectangleF(_dialCheck.X + 0.5f, _dialCheck.Y + 0.5f, check - 1, check - 1), S(6)))
        using (var fill = new SolidBrush(ready ? Kit.Gold : Kit.Band))
            g.FillPath(fill, path);
        using var tick = new Pen(Kit.Body, S(3)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var c = _dialCheck;
        g.DrawLines(tick, new[]
        {
            new PointF(c.X + c.Width * 0.26f, c.Y + c.Height * 0.52f),
            new PointF(c.X + c.Width * 0.43f, c.Y + c.Height * 0.69f),
            new PointF(c.X + c.Width * 0.75f, c.Y + c.Height * 0.33f)
        });
    }

    void Triangle(Graphics g, Brush brush, Rectangle area, bool up)
    {
        var cx = area.X + area.Width / 2f;
        var half = S(7);
        var top = area.Y + (area.Height - S(8)) / 2f;
        g.FillPolygon(brush, up
            ? new[] { new PointF(cx, top), new PointF(cx + half, top + S(8)), new PointF(cx - half, top + S(8)) }
            : new[] { new PointF(cx - half, top), new PointF(cx + half, top), new PointF(cx, top + S(8)) });
    }

    void Notice(Graphics g, Rectangle area, string text) =>
        Kit.DrawText(g, text, Kit.Regular(Kit.BodySize, this), Rectangle.Inflate(area, -S(24), -S(24)), Kit.Faint,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);


    void PaintBand(Graphics g)
    {
        var card = new RectangleF(_band.X + 0.5f, _band.Y + 0.5f, _band.Width - 1, _band.Height - 1);
        using (var path = Kit.Rounded(card, S(6)))
        {
            using (var fill = new SolidBrush(Kit.Raised))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.Band);
            g.DrawPath(edge, path);
        }
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        var body = Kit.Regular(Kit.BodySize, this);
        var inner = Rectangle.Inflate(_band, -S(16), -S(14));
        if (!_wallet)
        {
            Kit.DrawText(g, Wallet.Nothing, body, inner, Kit.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var numeral = Kit.Number(Kit.BodySize * 2.4f, this);
        var label = Kit.Regular(Kit.BodySize * 0.9f, this);
        var coin = numeral.Height;
        RupeeBox.Coin(g, Math.Max(1, _balance), new RectangleF(inner.X, inner.Y, coin * 0.75f, coin), _studio.Current);
        var x = inner.X + (int)(coin * 0.75f) + S(10);
        Kit.DrawText(g, _balance.ToString("#,0", CultureInfo.CurrentCulture), numeral, new Rectangle(x, inner.Y, inner.Right - x, numeral.Height), Kit.Rim, flags);
        var y = inner.Y + numeral.Height + S(2);
        Kit.DrawText(g, Wallet.Label, label, new Rectangle(x, y, inner.Right - x, label.Height), Kit.Muted, flags);
        y += label.Height + S(10);
        var ready = _nextDeposit is not { } next || next <= DateTime.Now;
        var nextLine = ready ? "A deposit can be made now" : $"Next deposit from {When.Relative(_nextDeposit!.Value)}";
        var bold = Kit.Bold(Kit.BodySize, this);
        Kit.DrawText(g, nextLine, bold, new Rectangle(inner.X, y, inner.Width, bold.Height), Kit.Gold, flags);
        if (_vault > 0)
        {
            y += bold.Height + S(3);
            var more = _vault.ToString("#,0", CultureInfo.CurrentCulture);
            Kit.DrawText(g, $"and {more} more {(_vault == 1 ? "rupee stays" : "rupees stay")} in the vault", body, new Rectangle(inner.X, y, inner.Width, body.Height), Kit.Faint, flags);
        }
    }

    void PaintSpeech(Graphics g)
    {
        if (_table is null)
            return;
        var text = LineText();
        var font = Kit.Regular(Kit.BodySize * 1.05f, this);
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var most = Math.Min(_stage.Width - S(20), S(340)) - S(28);
        var size = Kit.MeasureText(text, font, new Size(most, 0), flags);
        var width = Math.Min(most, size.Width + S(2)) + S(28);
        var height = size.Height + S(20);
        var tail = S(16);
        var tip = CounterCamera().Project(_crown + new Vector3(0, 0.1f, 0));
        if (float.IsNaN(tip.X))
            tip = new PointF(_stage.X + _stage.Width / 2f, _stage.Y + S(10) + height + tail);
        var x = Math.Clamp(tip.X - width / 2f, _stage.X + S(10), Math.Max(_stage.X + S(10), _stage.Right - S(10) - width));
        var y = Math.Max(_stage.Y + S(10), tip.Y - tail - height);
        var card = new RectangleF(x + 0.5f, y + 0.5f, width, height);
        var tipAt = new PointF(Math.Clamp(tip.X, card.X + S(18), card.Right - S(18)), Math.Max(card.Bottom + S(6), tip.Y));
        using (var path = Bubble(card, S(10), tipAt, S(9)))
        {
            using (var fill = new SolidBrush(Color.FromArgb(235, Kit.Raised)))
                g.FillPath(fill, path);
            using var edge = new Pen(Kit.Band);
            g.DrawPath(edge, path);
        }
        Kit.DrawText(g, text, font, new Rectangle((int)card.X + S(14), (int)card.Y + S(10), width - S(28), size.Height + S(2)), Kit.Text, flags);
    }

    static GraphicsPath Bubble(RectangleF card, float radius, PointF tip, float half)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        var foot = Math.Clamp(tip.X, card.X + radius + half, card.Right - radius - half);
        path.AddArc(card.X, card.Y, d, d, 180, 90);
        path.AddArc(card.Right - d, card.Y, d, d, 270, 90);
        path.AddArc(card.Right - d, card.Bottom - d, d, d, 0, 90);
        path.AddLine(foot + half, card.Bottom, tip.X, tip.Y);
        path.AddLine(tip.X, tip.Y, foot - half, card.Bottom);
        path.AddArc(card.X, card.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    void PaintRows(Graphics g)
    {
        var bold = Kit.Bold(Kit.BodySize, this);
        var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        var icon = Math.Max(S(10), _rowLine - S(6));
        for (var i = 0; i < _rows.Count && i < _offers.Count; i++)
        {
            var row = _rows[i];
            var card = new RectangleF(row.X + 0.5f, row.Y + 0.5f, row.Width - 1, row.Height - 1);
            using (var path = Kit.Rounded(card, S(6)))
            {
                using (var fill = new SolidBrush(i == _picked ? Kit.TabSelected : Color.FromArgb(235, Kit.Raised)))
                    g.FillPath(fill, path);
                using var edge = new Pen(i == _picked ? Kit.Rim : Kit.Band);
                g.DrawPath(edge, path);
            }
            var counts = _offers[i].Counts;
            var shown = Enumerable.Range(0, counts.Length).Where(d => counts[d] > 0).ToList();
            var texts = shown.Select(d => $"× {counts[d].ToString("#,0", CultureInfo.CurrentCulture)}").ToList();
            var widest = texts.Max(t => Kit.MeasureText(t, bold, Size.Empty, flags).Width);
            var content = (int)(icon * 0.75f) + S(6) + widest;
            var x = row.X + Math.Max(S(6), (row.Width - content) / 2);
            var y = row.Y + (row.Height - shown.Count * _rowLine) / 2;
            for (var k = 0; k < shown.Count; k++)
            {
                var line = new Rectangle(x, y + k * _rowLine, row.Right - x - S(4), _rowLine);
                RupeeBox.Coin(g, PlaygroundRupees.Values[shown[k]], new RectangleF(line.X, line.Y + (_rowLine - icon) / 2f, icon * 0.75f, icon), _studio.Current);
                var textX = line.X + (int)(icon * 0.75f) + S(6);
                Kit.DrawText(g, texts[k], bold, new Rectangle(textX, line.Y, Math.Max(1, row.Right - textX - S(4)), _rowLine), i == _picked ? Kit.Text : Kit.Muted, flags);
            }
        }
    }
}
