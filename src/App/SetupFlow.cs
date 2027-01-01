namespace OcarinaNotes;

public enum SetupAction { Install, Open, Update }

public sealed record SetupStep(string? Problem, string Exe, string[] Args);

public sealed class SetupFlow
{
    readonly Logger _log;
    readonly Installer _installer;

    public SetupFlow(Logger log, Installer installer)
    {
        _log = log;
        _installer = installer;
    }

    static string ExeOf(string home) => Path.Combine(home, Installation.ExeName);

    static string SettingsOf(string home) => Path.Combine(home, Path.GetFileName(DataDir.Config));

    public static (string Home, Dictionary<string, string> Ports)? Older()
    {
        if (Installation.Registered() is not { } exe || !File.Exists(exe) || Installation.VersionOf(exe) is not { } version || version >= Updater.Current)
            return null;
        var home = Path.GetDirectoryName(Path.GetFullPath(exe))!;
        var ports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Path.GetDirectoryName(home) is { } above && Port.Triforce.Matches(above))
            ports[Port.Triforce.Name] = above.TrimEnd('\\');
        try
        {
            if (File.Exists(SettingsOf(home)) && System.Text.Json.JsonSerializer.Deserialize<Config>(File.ReadAllText(SettingsOf(home))) is { } config)
                foreach (var port in Port.All)
                    if ((port == Port.Triforce ? config.TriforceFolder : config.PortFolders.GetValueOrDefault(port.Name, "")) is { Length: > 0 } folder && port.Matches(folder))
                        ports.TryAdd(port.Name, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
        }
        return ports.Count > 0 ? (home, ports) : null;
    }

    public static SetupAction ActionFor(string home)
    {
        var exe = ExeOf(home);
        if (!File.Exists(exe))
            return SetupAction.Install;
        return Installation.VersionOf(exe) is { } version && version < Updater.Current ? SetupAction.Update : SetupAction.Open;
    }

    public SetupStep Prepare(string home, bool own, IReadOnlyDictionary<string, string> found, IReadOnlyCollection<string> bridged)
    {
        var action = ActionFor(home);
        var exe = ExeOf(home);
        var before = Installation.VersionOf(exe)?.ToString(3);
        var problem = action switch
        {
            SetupAction.Install => Install(home, own, found, bridged),
            SetupAction.Update => Update(home, found),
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

    string? Blocked(IReadOnlyDictionary<string, string> ports, string doing)
    {
        foreach (var (name, folder) in ports)
        {
            var port = Port.ByName(name);
            if (!port.Matches(folder))
                return $"{port.Name} isn't in {folder} any more.";
            if (_installer.GameRunningAt(folder))
                return $"{port.Name} is running. Close the game before {doing}.";
        }
        return null;
    }

    string? Install(string home, bool own, IReadOnlyDictionary<string, string> found, IReadOnlyCollection<string> bridged)
    {
        var targets = found.Where(f => bridged.Contains(f.Key)).ToDictionary(f => f.Key, f => f.Value);
        if (Blocked(targets, "installing") is { } blocked)
            return blocked;
        if (own && Installation.Refused(home) is { } refused)
            return refused;
        var exe = ExeOf(home);
        var created = !Directory.Exists(home);
        var copied = false;
        var settings = SettingsOf(home);
        var kept = File.Exists(settings);
        try
        {
            Directory.CreateDirectory(home);
            File.Copy(Installation.Exe, exe, false);
            copied = true;
            var config = kept ? System.Text.Json.JsonSerializer.Deserialize<Config>(File.ReadAllText(settings)) ?? new Config() : new Config();
            foreach (var (name, folder) in found)
                if (own || name != Port.Triforce.Name)
                    config.SetFolder(Port.ByName(name), folder);
            config.SetupPorts = bridged.ToList();
            config.Save(settings);
            Installation.Register(exe);
            _log.Write($"Setup: installed Ocarina Notes {Updater.CurrentText} into {home}{(created ? "" : ", beside what was there")}, for {string.Join(", ", found.Keys)}");
            return null;
        }
        catch (Exception e)
        {
            try
            {
                if (copied && File.Exists(exe))
                    File.Delete(exe);
                if (copied && !kept && File.Exists(settings))
                    File.Delete(settings);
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

    string? Update(string home, IReadOnlyDictionary<string, string> found)
    {
        if (Blocked(found, "updating") is { } blocked)
            return blocked;
        var exe = ExeOf(home);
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
        _log.Write($"Setup: updated the Ocarina Notes in {home} to {Updater.CurrentText}");
        return null;
    }
}
