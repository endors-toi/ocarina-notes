using System.Globalization;

namespace OcarinaNotes;

public sealed class ThreadsView : JournalPageView
{
    readonly MapSync _sync;
    readonly MessageNames _names;
    readonly Config _config;
    readonly Logger _log;
    readonly KitCard _card;
    readonly QuestsView _quests;
    object? _shown;

    public ThreadsView(MapSync sync, MessageNames names, Config config, Logger log)
    {
        _sync = sync;
        _names = names;
        _config = config;
        _log = log;
        _quests = new QuestsView();
        _card = new KitCard("Quests", _quests) { Dock = DockStyle.Fill };
        Controls.Add(_card);
    }

    public override void Entering() => Tick();

    public override void Tick()
    {
        if (IsDisposed)
            return;
        var version = (GameProgress.Version(_sync), _config.SpoilerSteps);
        if (Equals(version, _shown))
            return;
        _shown = version;
        _quests.HideNext(_config.SpoilerSteps);
        try
        {
            var lists = GameProgress.Lists(_sync);
            if (lists is null)
            {
                _quests.Show(null, false, "", "");
                return;
            }
            var episode = lists.List(Quests.List);
            if (episode is null || episode.Length != MapSync.ListBytes(Quests.List))
            {
                _quests.Show(null, true, "", "");
                return;
            }
            _quests.Show(Quests.Read(episode, _names, _log), true, Quests.UnopenedTitle(_names), Quests.FinishedText(_names));
        }
        catch (Exception e)
        {
            _log.Write($"Threads of Time: could not read the story: {e.GetType().Name}: {e.Message}");
        }
    }
}
