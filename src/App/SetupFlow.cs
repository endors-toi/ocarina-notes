namespace OcarinaNotes;

public enum SetupAction { Install, Open, Update }

public sealed record SetupStep(string? Problem, string Exe, string[] Args);

public sealed class SetupFlow
{
    readonly Logger _log;
    readonly Installer _installer;
    readonly Port _target;

    public SetupFlow(Logger log, Installer installer, Port target)
    {
        _log = log;
        _installer = installer;
        _target = target;
    }

    public static string? OlderInstall()
    {
        if (Installation.Registered() is not { } exe || !File.Exists(exe) || Installation.VersionOf(exe) is not { } version || version >= Updater.Current)
            return null;
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(exe));
        return folder is not null && Port.Detect(folder) is not null ? folder.TrimEnd('\\') : null;
    }

    public static SetupAction ActionFor(string folder)
    {
        var exe = Installation.ExeIn(folder);
        if (!File.Exists(exe))
            return SetupAction.Install;
        return Installation.VersionOf(exe) is { } version && version < Updater.Current ? SetupAction.Update : SetupAction.Open;
    }

    public SetupStep Prepare(string folder)
    {
        var action = ActionFor(folder);
        var exe = Installation.ExeIn(folder);
        var before = Installation.VersionOf(exe)?.ToString(3);
        var problem = action switch
        {
            SetupAction.Install => Install(folder),
            SetupAction.Update => Update(folder),
            _ => null
        };
        var args = action switch
        {
            SetupAction.Install => new[] { TrayApp.SwitchFlag, Installation.InstalledFlag },
            SetupAction.Update => new[] { TrayApp.SwitchFlag, Updater.UpdatedFlag, before ?? "?" },
            _ => new[] { TrayApp.SwitchFlag }
        };
        return new SetupStep(problem, exe, args);
    }

    public string? HandOver(SetupStep step)
    {
        if (!Installation.Start(step.Exe, step.Args))
            return $"Ocarina Notes couldn't be started from {step.Exe}.";
        _log.Write($"Setup: handed over to {step.Exe}");
        return null;
    }

    string? Blocked(string folder, string doing)
    {
        if (!Installer.IsPort(folder))
            return Installer.NotAPort;
        if (_target.OtherGame(folder) is { } other)
            return other;
        return _installer.GameRunningAt(folder) ? $"{_target.Name} is running. Close the game before {doing}." : null;
    }

    string? Install(string folder)
    {
        if (Blocked(folder, "installing") is { } blocked)
            return blocked;
        var home = Installation.In(folder);
        var exe = Installation.ExeIn(folder);
        var created = !Directory.Exists(home);
        var copied = false;
        try
        {
            Directory.CreateDirectory(home);
            File.Copy(Installation.Exe, exe, false);
            copied = true;
            Installation.Register(exe);
            _log.Write($"Setup: installed Ocarina Notes {Updater.CurrentText} into {home}{(created ? "" : ", beside what it had collected")}");
            return null;
        }
        catch (Exception e)
        {
            try
            {
                if (copied && File.Exists(exe))
                    File.Delete(exe);
                if (created && Directory.Exists(home) && !Directory.EnumerateFileSystemEntries(home).Any())
                    Directory.Delete(home);
            }
            catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
            {
                _log.Write($"Setup: could not undo the install: {undo.Message}");
            }
            return $"Ocarina Notes couldn't be installed in {home}: {e.Message}";
        }
    }

    string? Update(string folder)
    {
        if (Blocked(folder, "updating") is { } blocked)
            return blocked;
        var exe = Installation.ExeIn(folder);
        var old = exe + ".old";
        try
        {
            if (File.Exists(old))
                File.Delete(old);
            File.Move(exe, old);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Couldn't update: {e.Message}";
        }
        try
        {
            File.Copy(Installation.Exe, exe, false);
            Installation.Register(exe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            try
            {
                if (File.Exists(exe))
                    File.Delete(exe);
                File.Move(old, exe);
            }
            catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
            {
                _log.Write($"Setup: could not put the installed copy back: {undo.Message}");
            }
            return $"Couldn't update: {e.Message}";
        }
        _log.Write($"Setup: updated the Ocarina Notes in {Installation.In(folder)} to {Updater.CurrentText}");
        return null;
    }
}
