namespace OcarinaNotes;

public enum JournalPage
{
    Overview,
    Map,
    Timeline,
    Studio,
    Hall,
    PlayData,
    World,
    Threads,
    Ocarina,
    Jukebox,
    Gossip,
    Amiibo,
    Quiz,
    Playground,
#if DEBUG
    Bench,
#endif
    Saves,
    Settings
}

public abstract class JournalPageView : Control
{
    protected JournalPageView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Kit.Body;
        ForeColor = Kit.Text;
    }

    protected int S(int value) => LogicalToDeviceUnits(value);

    public virtual void Entering()
    {
    }

    public virtual void Leaving()
    {
    }

    public virtual bool Ticking => Visible;

    public virtual void Tick()
    {
    }

    public virtual void RefreshView()
    {
    }

    public virtual void CatalogReady()
    {
    }

    public virtual void EntriesChanged(IReadOnlyList<RecordEntry> entries)
    {
    }

    public virtual void ArtChanged()
    {
    }
}
