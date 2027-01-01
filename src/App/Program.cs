namespace OcarinaNotes;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (Installation.Elsewhere() is { } own && Installation.Defer(own, args))
            return;

        using var mutex = new Mutex(true, @"Local\OcarinaNotes", out var owned);
        if (!owned && args.Contains(TrayApp.SwitchFlag))
        {
            try
            {
                owned = mutex.WaitOne(TimeSpan.FromSeconds(30));
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }
        }
        if (!owned)
        {
            var signal = args.Contains(Installation.UninstallFlag) ? Installation.UninstallEvent
                : args.Contains(Autostart.TrayFlag) ? null
                : TrayApp.ShowEvent;
            if (signal is not null && EventWaitHandle.TryOpenExisting(signal, out var show))
                using (show)
                    show.Set();
            return;
        }

        if (Installation.Setup && HandOff(args))
            return;

        ApplicationConfiguration.Initialize();

        var root = Installation.Setup ? Installation.SetupData : AppContext.BaseDirectory;
        Config config;
        try
        {
            Directory.CreateDirectory(root);
            DataDir.Use(root);
            config = Config.Load(DataDir.Config);
            DataDir.Create();
        }
        catch (Exception e)
        {
            MessageBox.Show(
                $"Ocarina Notes couldn't read or create its settings file in {root}:\n\n{e.Message}",
                "Ocarina Notes", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (Installation.Installed)
            TakeSetupLog();
        var log = new Logger(DataDir.Log, DataDir.PreviousLog);
        if (Installation.Installed)
            Task.Run(() => Installation.Repoint(config, log));
        SynchronizationContext.SetSynchronizationContext(null);
        Application.Run(new Launch(config, log, args));
    }

    static bool HandOff(string[] args)
    {
        if (Installation.Registered() is not { } installed || !File.Exists(installed)
            || string.Equals(Path.GetFullPath(installed), Path.GetFullPath(Installation.Exe), StringComparison.OrdinalIgnoreCase))
            return false;
        if (Installation.VersionOf(installed) is not { } theirs || theirs < Updater.Current)
            return false;
        return Installation.Start(installed, args.Where(a => a != TrayApp.SwitchFlag).Prepend(TrayApp.SwitchFlag));
    }

    static void TakeSetupLog()
    {
        var setup = Installation.SetupData;
        try
        {
            var log = Path.Combine(setup, Path.GetFileName(DataDir.Log));
            if (File.Exists(log))
                File.AppendAllText(DataDir.Log, File.ReadAllText(log));
            if (Directory.Exists(setup))
                Directory.Delete(setup, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
