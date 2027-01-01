namespace OcarinaNotes;

public sealed class UninstallFlow
{
    readonly Config _config;
    readonly Logger _log;
    readonly Installer _installer;
    readonly WorldService _world;
    readonly Notices _notices;
    readonly Func<IWin32Window?> _owner;
    readonly Action _saveConfig;
    readonly Action _worldChanged;
    readonly Action _quit;
    bool _running;

    public bool Running => _running;

    public UninstallFlow(Config config, Logger log, Installer installer, WorldService world, Notices notices,
        Func<IWin32Window?> owner, Action saveConfig, Action worldChanged, Action quit)
    {
        _config = config;
        _log = log;
        _installer = installer;
        _world = world;
        _notices = notices;
        _owner = owner;
        _saveConfig = saveConfig;
        _worldChanged = worldChanged;
        _quit = quit;
    }

    public async Task<bool?> Run()
    {
        if (_running)
            return null;
        _running = true;
        try
        {
            return await Steps();
        }
        catch (Exception e)
        {
            _log.Write($"Uninstall: failed: {e.GetType().Name}: {e.Message}");
            KitDialog.Tell(_owner(), "Ocarina Notes couldn't uninstall", e.Message);
            return false;
        }
        finally
        {
            _running = false;
        }
    }

    bool GameClosed()
    {
        while (_installer.StillOpen() is { } open)
            if (!KitDialog.Show(_owner(), "Close the game first", open, "Try again"))
                return false;
        return true;
    }

    async Task<bool> Steps()
    {
        var delete = new KitCheckBox { Text = "Also delete what Ocarina Notes collected", AutoSize = true, Checked = false, Margin = new Padding(0) };
        var detail = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(16, 0, 16, 12)
        };
        detail.Controls.Add(delete);
        detail.Controls.Add(new KitLabel
        {
            Text = "Your Timeline, photos, records, the save library and its settings. Kept, they stay in Ocarina Notes' folder, and installing it again carries on from them.",
            AutoSize = true,
            MaximumSize = new Size(440, 0),
            ForeColor = Kit.Faint,
            Margin = new Padding(0, 4, 0, 0)
        });
        if (!KitDialog.Show(_owner(), "Uninstall Ocarina Notes",
                $"Ocarina Notes and its bridge are removed, and the folder of {string.Join(" and ", _installer.Bridged().Select(m => m.Port).DefaultIfEmpty(_config.Selected.Name).Distinct())} is proved as it was before the install. If ZELDA NOTES is on in the game's options, it is switched off, since the game may not start with it on without Ocarina Notes. Nothing else of the game's saves is touched.",
                "Uninstall", detail))
            return false;
        var everything = delete.Checked;
        if (!GameClosed())
            return false;
        if (everything && _world.Status() is { } status && (status.On || status.Withdrawing))
        {
            _log.Write("Uninstall: withdrawing what this install shared before deleting what it collected");
            _notices.Show(new Notice("Uninstall", "Withdrawing what this install shared…", null, Kit.Gold, false));
            var withdrawn = await _world.WithdrawNowAsync();
            _saveConfig();
            _worldChanged();
            if (!withdrawn)
            {
                _log.Write("Uninstall: the withdrawal could not be confirmed, so nothing collected is deleted");
                if (!KitDialog.Show(_owner(), "The withdrawal couldn't be confirmed",
                        "Ocarina Notes couldn't reach its service to withdraw what this install shared, so it can't delete what it collected yet: the key that withdraws it would be lost. Keep what it collected and uninstall? Installing Ocarina Notes again finishes the withdrawal on its own.",
                        "Keep it and uninstall"))
                    return false;
                everything = false;
            }
        }
        if (!GameClosed())
            return false;
        if (_installer.Bridged().Count > 0)
        {
            if (Installation.RemoveDeferring(_config.Triforce) is { } stays)
                _log.Write($"Uninstall: {stays}");
            var outcome = await Task.Run(_installer.UninstallEverywhere);
            if (!outcome.Ok)
            {
                KitDialog.Tell(_owner(), "Ocarina Notes couldn't uninstall", outcome.Message);
                return false;
            }
        }
        Installation.RemoveEmptied(_config.Triforce);
        var problems = new List<string>();
        foreach (var (what, act) in new (string, Action)[]
        {
            ("Start with Windows", () => Autostart.Apply(false)),
            ("the shortcuts", () => Shortcuts.Apply(false, false)),
            ("the Installed apps entry", Installation.Unregister)
        })
        {
            try
            {
                act();
            }
            catch (Exception e)
            {
                problems.Add($"{what}: {e.Message}");
            }
        }
        _log.Write(problems.Count == 0
            ? $"Uninstall: Windows' pointers to {Installation.Home} are removed; {(everything ? "what Ocarina Notes collected is deleted" : "what Ocarina Notes collected is kept")}"
            : $"Uninstall: some of Windows' pointers could not be removed: {string.Join("; ", problems)}");
        _quit();
        Installation.Clean(everything, _log);
        return true;
    }
}
