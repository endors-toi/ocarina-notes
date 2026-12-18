using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public sealed class QuizLooks
{
    const int Side = 24;
    const double Alike = 0.5;
    static readonly ConditionalWeakTable<StudioAssets, QuizLooks> Known = new();

    readonly Dictionary<string, float[]> _signatures = new(StringComparer.Ordinal);

    QuizLooks(StudioAssets studio)
    {
        foreach (var stamp in studio.Family(StudioArt.ItemFamily)?.Stamps ?? Enumerable.Empty<StudioStamp>())
            if (Signature(stamp.Bitmap) is { } signature)
                _signatures[stamp.Name] = signature;
    }

    public static void Prepare(StudioAssets? studio)
    {
        if (studio is not null)
            lock (Known)
                if (!Known.TryGetValue(studio, out _))
                    Known.Add(studio, new QuizLooks(studio));
    }

    public static QuizLooks? Of(StudioAssets? studio)
    {
        if (studio is null)
            return null;
        lock (Known)
            return Known.TryGetValue(studio, out var looks) ? looks : null;
    }

    public double Distance(string a, string b) =>
        _signatures.TryGetValue(a, out var x) && _signatures.TryGetValue(b, out var y) ? Difference(x, y) : double.MaxValue;

    public bool Same(string a, string b) => a == b || Distance(a, b) < Alike;

    public bool Apart(IEnumerable<string> names)
    {
        var list = names.ToList();
        for (var i = 0; i < list.Count; i++)
            for (var j = i + 1; j < list.Count; j++)
                if (Same(list[i], list[j]))
                    return false;
        return true;
    }

    public List<StudioStamp> Nearest(StudioStamp of, IEnumerable<StudioStamp> pool, int count)
    {
        var chosen = new List<StudioStamp>();
        foreach (var stamp in pool.Where(s => s.Name != of.Name).OrderBy(s => Distance(of.Name, s.Name)))
        {
            if (chosen.Count == count)
                break;
            if (Distance(of.Name, stamp.Name) == double.MaxValue)
                break;
            if (!Same(of.Name, stamp.Name) && chosen.All(c => !Same(c.Name, stamp.Name)))
                chosen.Add(stamp);
        }
        return chosen;
    }

    static float[]? Signature(Bitmap bitmap)
    {
        try
        {
            using var small = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(bitmap, new Rectangle(0, 0, Side, Side), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
            }
            var pixels = new byte[Side * Side * 4];
            var data = small.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < Side; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * Side * 4, Side * 4);
            }
            finally
            {
                small.UnlockBits(data);
            }
            var signature = new float[Side * Side * 4];
            for (var i = 0; i < Side * Side; i++)
            {
                var alpha = pixels[i * 4 + 3];
                var weight = alpha / 255f;
                signature[i * 4] = pixels[i * 4] * weight;
                signature[i * 4 + 1] = pixels[i * 4 + 1] * weight;
                signature[i * 4 + 2] = pixels[i * 4 + 2] * weight;
                signature[i * 4 + 3] = alpha;
            }
            return signature;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static double Difference(float[] a, float[] b)
    {
        double total = 0;
        for (var i = 0; i < Side * Side; i++)
        {
            var at = i * 4;
            total += (Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2])) / 3 + Math.Abs(a[at + 3] - b[at + 3]);
        }
        return total / (Side * Side);
    }
}
