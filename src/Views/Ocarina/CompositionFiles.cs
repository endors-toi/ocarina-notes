using System.Diagnostics;

namespace OcarinaNotes;

public sealed class CompositionFiles
{
    readonly Compositions _compositions;
    readonly Logger _log;
    readonly Func<IWin32Window?> _owner;

    public CompositionFiles(Compositions compositions, Logger log, Func<IWin32Window?> owner)
    {
        _compositions = compositions;
        _log = log;
        _owner = owner;
    }

    public void Rename(Melody melody)
    {
        if (melody.Id is not { } id)
            return;
        if (NameDialog.Ask(_owner(), "Rename this melody", melody.Title) is { } name && Compositions.Fit(name) is { Length: > 0 } fitted)
            _compositions.Rename(id, fitted);
    }

    public void Delete(Melody melody, Action leaving)
    {
        if (melody.Id is not { } id)
            return;
        if (!KitDialog.Show(_owner(), "Delete this melody?", $"\"{melody.Title}\" will be removed from Ocarina Notes. This cannot be undone.", "Delete"))
            return;
        leaving();
        _compositions.Delete(id);
    }

    public void Export(Melody melody)
    {
        if (melody.Id is not { } id || _compositions.Find(id) is not { } composition || !File.Exists(composition.Path))
            return;
        var file = Path.GetFileName(composition.Path);
        KitPrompt.Show(_owner(), $"Share \"{composition.Name}\"",
            $"This melody is kept as {file}. Send the file as it is: anyone with Ocarina Notes can import it.",
            "Close",
            ("Open recordings folder", _ =>
            {
                Reveal(composition.Path);
                return true;
            }),
            ("Copy to clipboard", prompt =>
            {
                prompt.Say(CopyFile(composition.Path) ? $"{file} is on the clipboard, ready to paste into a chat or a folder." : "The clipboard is busy. Try again.");
                return false;
            }));
    }

    public void Import()
    {
        KitPrompt.Show(_owner(), "Import songs",
            $"Choose {Compositions.Extension} files, or a folder holding them. Each song is copied into your recordings folder, {_compositions.Folder}, and the originals stay where they are.",
            "Close",
            ("Browse files…", prompt =>
            {
                using var dialog = new OpenFileDialog
                {
                    Title = "Choose songs to import",
                    Filter = $"Ocarina Notes songs (*{Compositions.Extension})|*{Compositions.Extension}|All files (*.*)|*.*",
                    Multiselect = true
                };
                if (dialog.ShowDialog(prompt) == DialogResult.OK)
                    Imported(prompt, _compositions.Import(dialog.FileNames));
                return false;
            }),
            ("Browse folder…", prompt =>
            {
                using var dialog = new FolderBrowserDialog
                {
                    Description = "Choose a folder of songs to import",
                    UseDescriptionForTitle = true
                };
                if (dialog.ShowDialog(prompt) == DialogResult.OK)
                    Imported(prompt, _compositions.Import(new[] { dialog.SelectedPath }));
                return false;
            }));
    }

    static void Imported(KitPrompt prompt, ImportResult result)
    {
        var parts = new List<string>();
        if (result.Imported > 0 || (result.Already == 0 && result.Unreadable == 0))
            parts.Add(result.Imported == 0 ? "No songs were found." : $"Imported {OcarinaView.Count(result.Imported, "song")}.");
        if (result.Already > 0)
            parts.Add($"{OcarinaView.Count(result.Already, "song")} {(result.Already == 1 ? "was" : "were")} already kept.");
        if (result.Unreadable > 0)
            parts.Add($"{OcarinaView.Count(result.Unreadable, "file")} {(result.Unreadable == 1 ? "is not a song" : "are not songs")}.");
        prompt.Say(string.Join(" ", parts));
        if (result.Imported > 0)
            prompt.CloseText("Done");
    }

    void Reveal(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not open the recordings folder: {e.Message}");
        }
    }

    bool CopyFile(string path)
    {
        try
        {
            var data = new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection { path });
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(1)));
            Clipboard.SetDataObject(data, true, 5, 100);
            return true;
        }
        catch (Exception e)
        {
            _log.Write($"Play Ocarina: could not copy {Path.GetFileName(path)} to the clipboard: {e.Message}");
            return false;
        }
    }
}
