namespace OcarinaNotes;

public sealed class GamePhoto : IDisposable
{
    readonly Logger _log;
    readonly string _name;
    EventWaitHandle? _request;

    public GamePhoto(Logger log, int port)
    {
        _log = log;
        _name = $@"Local\OcarinaNotes.Photo.{port}";
        try
        {
            _request = new EventWaitHandle(false, EventResetMode.AutoReset, _name);
        }
        catch (Exception e)
        {
            _log.Write($"Photo: could not open the photo request event ({_name}): {e.Message}");
        }
    }

    public bool Request()
    {
        try
        {
            return _request?.Set() == true;
        }
        catch (Exception e)
        {
            _log.Write($"Photo: could not signal the photo request event ({_name}): {e.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        _request?.Dispose();
        _request = null;
    }
}
