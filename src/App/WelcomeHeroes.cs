namespace OcarinaNotes;

public static class WelcomeHeroes
{
    const int Travelling = 46;
    const int Finished = 7;
    const int Own = 42;
    const int Around = 10;

    public static HeroCurveModel Model()
    {
        var random = new Random(1998);
        double Spread() => (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 1.4;
        var profiles = Enumerable.Range(0, Travelling).Select(i => Hero(3 + i * 95 / Travelling))
            .Concat(Enumerable.Range(0, Finished).Select(_ => Hero(100)))
            .ToList();
        var deviations = profiles.Select(_ => Spread()).ToList();
        return new HeroCurveModel(profiles, profiles.Count, Own, Own - Around, Own + Around, null, (_, _) => new ProfileCard("", "", [], []), deviations, 0.4);
    }

    static WorldProfile Hero(int percent) => new(percent, 0, new Dictionary<string, int>(), [], [], []);
}
