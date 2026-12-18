namespace OcarinaNotes;

public static class Prices
{
    public const string FreeWord = "Free";

    public static string Rupees(long amount, bool free) => free ? FreeWord : $"{amount} rupees";
}
