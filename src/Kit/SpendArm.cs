using System.Globalization;

namespace OcarinaNotes;

public sealed class SpendArm : IDisposable
{
    public static readonly TimeSpan For = TimeSpan.FromSeconds(6);

    readonly Config _config;
    readonly System.Windows.Forms.Timer _timer;
    object? _key;

    public SpendArm(Config config)
    {
        _config = config;
        _timer = new System.Windows.Forms.Timer { Interval = (int)For.TotalMilliseconds };
        _timer.Tick += (_, _) => Disarm();
    }

    public event Action? Changed;

    public bool Armed(object key) => _key is not null && _key.Equals(key);

    public bool Press(object key)
    {
        if (!_config.ConfirmSpending || Armed(key))
        {
            Disarm();
            return true;
        }
        _key = key;
        _timer.Stop();
        _timer.Start();
        Changed?.Invoke();
        return false;
    }

    public void Disarm()
    {
        _timer.Stop();
        if (_key is null)
            return;
        _key = null;
        Changed?.Invoke();
    }

    public string Label(object key, string action, long amount) => Armed(key) ? Asking(amount, _config.CheatMode) : Rest(action, amount, _config.CheatMode);

    public static string Rest(string action, long amount, bool free) => free || amount <= 0
        ? $"Take it · {Prices.FreeWord}"
        : $"{action} · {Amount(amount)}";

    public static string Asking(long amount, bool free) => free || amount <= 0
        ? "Take it?"
        : $"Spend {Amount(amount)}?";

    static string Amount(long amount) => $"{amount.ToString("#,0", CultureInfo.CurrentCulture)} {(amount == 1 ? "rupee" : "rupees")}";

    public void Dispose() => _timer.Dispose();
}
