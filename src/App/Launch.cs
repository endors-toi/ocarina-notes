using System.Diagnostics;

namespace OcarinaNotes;

public sealed class Launch : ApplicationContext
{
    static readonly TimeSpan SettledAfter = TimeSpan.FromSeconds(20);

    readonly Config _config;
    readonly Logger _log;
    readonly bool _tray;
    readonly string? _wanted;
    readonly bool _carried;
    TrayApp? _app;

    public Launch(Config config, Logger log, string[] args)
    {
        _config = config;
        _log = log;
        _tray = args.Contains(Autostart.TrayFlag);
        _wanted = Installation.Argument(args, TrayApp.PortFlag);
        Follow();
        var installing = Installation.Installed && args.Contains(Installation.InstalledFlag);
        _carried = installing && config.Welcomed;
        if (Installation.Installed && args.Contains(Installation.UninstallFlag))
        {
            Start(null, false);
            _app?.Uninstall(true);
        }
        else if (installing || !config.Selected.Matches(config.GameFolder) || !config.Welcomed)
            Scan();
        else if (_tray)
            Start(null, false);
        else
            Splash();
    }

    void Scan()
    {
        var screen = new ScanForm(_config, _log);
        screen.FormClosed += (_, _) =>
        {
            var art = screen.Art;
            var accepted = screen.DialogResult == DialogResult.OK;
            screen.Dispose();
            if (!accepted)
            {
                ExitThread();
                return;
            }
            Follow();
            _config.Save(DataDir.Config);
            Start(art, !_tray);
            if (_carried)
                _app?.CarriedOn();
        };
        screen.Show();
    }

    void Splash()
    {
        var art = new KitArt(_log, _config.Files);
        var crest = KitArt.CrestOf(_config.Files);
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        var thread = new Thread(() =>
        {
            try
            {
                using var splash = new SplashForm(crest);
                Application.Run(splash);
            }
            catch (Exception e)
            {
                _log.Write($"Splash: the splash could not be shown: {e.GetType().Name}: {e.Message}");
            }
            finally
            {
                crest?.Dispose();
                art.Loading.ContinueWith(_ => ui.Post(_ => _app?.ShowJournal(Shown), null));
            }
        }) { IsBackground = true, Name = "Splash" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Start(art, false);
    }

    void Shown()
    {
        using (var process = Process.GetCurrentProcess())
            _log.Write($"Startup: the Journal showed {(DateTime.Now - process.StartTime).TotalMilliseconds:0} ms after launch, with a peak working set of {process.PeakWorkingSet64 / 1048576} MB");
        Task.Delay(SettledAfter).ContinueWith(_ =>
        {
            using var process = Process.GetCurrentProcess();
            _log.Write($"Startup: {process.PrivateMemorySize64 / 1048576} MB private and a peak working set of {process.PeakWorkingSet64 / 1048576} MB, {SettledAfter.TotalSeconds:0} s after the Journal showed");
        });
    }

    void Follow()
    {
        try
        {
            Following.Adopt(_config);
            if (Following.Choose(_config, _wanted) is not { } followed)
                return;
            _config.Follow(followed);
            _log.Write($"Following {followed.Port.Name} at {followed.Folder}; the game's files are read from {_config.Files.Shown}");
            if (_config.LastPort == followed.Port.Name)
                return;
            _config.LastPort = followed.Port.Name;
            _config.Save(DataDir.Config);
        }
        catch (Exception e)
        {
            _log.Write($"The port to follow could not be worked out: {e.GetType().Name}: {e.Message}");
        }
    }

    void Start(KitArt? art, bool openJournal)
    {
        var installer = new Installer(_config, _log);
        var trail = new SaveTrail(_log, DataDir.ProxyLog, _config.Selected, () => installer.GameProcess(_config.GameFolder)?.Id);
        if (installer.GameProcess(_config.GameFolder) is { } game)
            Following.Learn(_config, game.Id);
        if (_config.OnTriforce)
            TriforceFiles.Playing(_config.GameFolder, RunWatch.FileOf(_config.GameFolder, trail, installer.GameProcess(_config.GameFolder)?.Id));
        var library = SaveLibrary.Open(_log, _config.Place, trail);
        _app = new TrayApp(_config, _log, openJournal, library, trail, art);
        _app.ThreadExit += (_, _) => ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _app?.Dispose();
        base.Dispose(disposing);
    }
}
