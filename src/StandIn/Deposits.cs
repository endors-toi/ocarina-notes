using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record Deposit(DateTime Time, long Amount, long Balance);

public static class Deposits
{
    static readonly object Lock = new();

    public static void Record(Deposit deposit, Logger log)
    {
        var line = new JsonObject
        {
            ["time"] = deposit.Time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            ["amount"] = deposit.Amount,
            ["balance"] = deposit.Balance
        }.ToJsonString();
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(DataDir.SaveNotes);
                File.AppendAllText(DataDir.Deposits, line + "\n", new UTF8Encoding(false));
            }
        }
        catch (Exception e)
        {
            log.Write($"Deposits: the deposit of {deposit.Amount} rupees could not be kept: {e.Message}");
        }
    }

    public static IReadOnlyList<Deposit> Read()
    {
        var deposits = new List<Deposit>();
        try
        {
            lock (Lock)
            {
                if (!File.Exists(DataDir.Deposits))
                    return deposits;
                foreach (var line in File.ReadAllLines(DataDir.Deposits, Encoding.UTF8))
                {
                    if (line.Length == 0)
                        continue;
                    try
                    {
                        using var json = JsonDocument.Parse(line);
                        var root = json.RootElement;
                        deposits.Add(new Deposit(
                            DateTime.Parse(root.GetProperty("time").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToLocalTime(),
                            root.GetProperty("amount").GetInt64(),
                            root.GetProperty("balance").GetInt64()));
                    }
                    catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
                    {
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return deposits;
    }
}
