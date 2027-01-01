namespace OcarinaNotes;

public enum Support { On, Unavailable, Unchecked }

public sealed class PortSupport
{
    PortSupport(Port port, string? version, ProxyGroups? groups, string? otherGame)
    {
        Port = port;
        Version = version;
        Groups = groups;
        OtherGame = otherGame;
    }

    public Port Port { get; }

    public string? Version { get; }

    public ProxyGroups? Groups { get; }

    public string? OtherGame { get; }

    public static readonly (string Group, string Title)[] Features =
    {
        (ProxyGroups.Core, "Zelda Notes connection"),
        (ProxyGroups.Photo, "Photo on request"),
        (ProxyGroups.Saves, "Loaded save"),
        (ProxyGroups.Reader, "Card reader"),
        (ProxyGroups.Tab, "Pause tab")
    };

    public static IEnumerable<(string Group, string Title)> For(Port port) =>
        Features.Where(f => (port == Port.Triforce || f.Group is ProxyGroups.Core or ProxyGroups.Photo or ProxyGroups.Saves) && (OcarinaNotes.Features.PauseTab || f.Group != ProxyGroups.Tab));

    public static PortSupport Read(Config config) => Read(config.Selected, config.GameFolder);

    public static PortSupport Read(Port port, string folder)
    {
        var found = port.Matches(folder);
        ProxyGroups? groups = null;
        try
        {
            groups = ProxyLog.NewestSessionGroups(port);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return new PortSupport(port, found ? port.Version(folder) : null, groups, found ? port.OtherGame(folder) : null);
    }

    public bool Updated => Groups is { Version: { } ran } && Version is { } now && ran != now;

    public Support Of(string group)
    {
        if (Groups is null || Updated || Groups.Outcome(group) is not { } outcome || outcome == ProxyGroups.NotOffered)
            return Support.Unchecked;
        if (outcome == "installed")
            return Support.On;
        return Support.Unavailable;
    }

    public string Words(Support support) => support switch
    {
        Support.On => "On",
        Support.Unavailable => $"Not available on this {Port.Name} version",
        _ => "Checked when the game next starts"
    };

    public string Heading => Version is { } version ? $"{Port.Name} {version}" : Port.Name;

    public string? Note => OtherGame
        ?? (Updated ? $"{Port.Name} was updated to {Version}. Ocarina Notes checks what still works when the game next starts." : null);
}
