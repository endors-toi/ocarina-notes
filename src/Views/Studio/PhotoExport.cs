using System.Drawing.Imaging;
using System.Globalization;

namespace OcarinaNotes;

public static class PhotoExport
{
    public static string DefaultCaption(RecordEntry entry) => entry.Kind switch
    {
        EntryKind.Photo or EntryKind.Milestone => entry.Text,
        EntryKind.Quest => entry.Text.Split(" · ")[0],
        _ => ""
    };

    public static StudioEdit Saved(RecordEntry entry, Size size, Logger log) =>
        StudioEdit.Load(entry.Upload!, size, log) ?? StudioEdit.Default(entry.Upload!, size, DefaultCaption(entry), entry.Kind == EntryKind.Milestone);

    public static string Name(RecordEntry entry)
    {
        var time = entry.Time.ToString("yyyy-MM-dd HH-mm", CultureInfo.InvariantCulture);
        var file = entry.Kind == EntryKind.Milestone && TodaysRecord.Milestone(entry.Target) is { } milestone && TodaysRecord.CounterLabel(milestone.Counter) is { } label
            ? $"{label} {milestone.Threshold}.png"
            : entry.Upload is { } upload && PhotoPlaces.Of(upload) is { Length: > 0 } place
                ? $"{place} {time}.png"
                : $"{time}.png";
        foreach (var bad in Path.GetInvalidFileNameChars())
            file = file.Replace(bad, '-');
        return file;
    }

    public static string Folder(Config config) =>
        !string.IsNullOrEmpty(config.StudioFolder) && Directory.Exists(config.StudioFolder) ? config.StudioFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public static string? Save(IWin32Window? owner, Bitmap shot, RecordEntry entry, StudioEdit edit, StudioAssets? art, Config config, Action saveConfig, Logger log)
    {
        var folder = Folder(config);
        using var dialog = new SaveFileDialog
        {
            Filter = "PNG image (*.png)|*.png",
            DefaultExt = "png",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = folder,
            FileName = Name(entry)
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK)
            return null;
        var path = dialog.FileName;
        try
        {
            using var bitmap = StudioRender.Export(shot, edit, art, RecordPhoto.DateLine(entry), true);
            bitmap.Save(path, ImageFormat.Png);
            config.StudioFolder = Path.GetDirectoryName(path) ?? "";
            saveConfig();
            log.Write($"Studio: saved {bitmap.Width}×{bitmap.Height} to {path}");
            return $"Exported to {Path.GetFileName(path)}";
        }
        catch (Exception e)
        {
            log.Write($"Studio: could not save the photo to {path}: {e.GetType().Name}: {e.Message}");
            return "Couldn't export the photo.";
        }
    }

    public static string Copy(Bitmap shot, RecordEntry entry, StudioEdit edit, StudioAssets? art, Logger log)
    {
        try
        {
            using var bitmap = StudioRender.Export(shot, edit, art, RecordPhoto.DateLine(entry), true);
            Clipboard.SetImage(bitmap);
            log.Write($"Studio: copied {bitmap.Width}×{bitmap.Height} to the clipboard");
            return "Copied to the clipboard";
        }
        catch (Exception e)
        {
            log.Write($"Studio: could not copy the photo: {e.GetType().Name}: {e.Message}");
            return "Couldn't copy the photo.";
        }
    }
}
