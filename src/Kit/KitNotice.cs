using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed record Notice(string Kicker, string Title, string? Detail, Color Core, bool Gold, Func<Bitmap?>? Picture = null, Action? Open = null);

public sealed class Notices : IDisposable
{
    const int Most = 3;
    const int Margin = 16;
    const int Gap = 10;

    readonly List<NoticeForm> _shown = new();
    readonly Queue<Notice> _waiting = new();
    readonly Func<TimeSpan?> _linger;
    bool _disposed;

    public Notices(Func<TimeSpan?> linger) => _linger = linger;

    public void Show(Notice notice)
    {
        if (_disposed)
            return;
        if (_shown.Count >= Most)
        {
            _waiting.Enqueue(notice);
            return;
        }
        Open(notice);
    }

    void Open(Notice notice)
    {
        var form = new NoticeForm(notice, _linger());
        form.FormClosed += (_, _) =>
        {
            _shown.Remove(form);
            if (_disposed)
                return;
            if (_waiting.Count > 0)
                Open(_waiting.Dequeue());
            else
                Place();
        };
        form.SizeChanged += (_, _) => Place();
        _shown.Add(form);
        Place();
        form.Show();
    }

    void Place()
    {
        var area = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
        int? bottom = null;
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            var form = _shown[i];
            var y = (bottom ?? area.Bottom - form.S(Margin)) - form.Height;
            form.Location = new Point(area.Right - form.S(Margin) - form.Width, y);
            bottom = y - form.S(Gap);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _waiting.Clear();
        foreach (var form in _shown.ToList())
            form.Close();
        _shown.Clear();
    }
}
