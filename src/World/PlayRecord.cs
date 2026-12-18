using System.Reflection;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using OcarinaNotes.Play;

namespace OcarinaNotes;

public static class PlayRecord
{
    public const uint Schema = 2;
    public const uint CompletionDefinition = 1;
    const int VersionLimit = 32;

    public static string CompanionVersion { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";

    public static Submission Build(WorldIdentity install, string saveId, uint? playId, string port, string name, RunInfo run, WorldPending pending, DateTime sent)
    {
        var submission = new Submission
        {
            Schema = Schema,
            InstallId = install.InstallId,
            SaveId = saveId,
            PlayId = playId is { } play ? RunInfo.Id(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"play\n{play}")) : "",
            Port = port,
            CompanionVersion = CompanionVersion,
            Sent = Stamp(sent),
            DisplayName = name,
            Run = RunOf(run)
        };
        submission.Snapshots.AddRange(pending.Snapshots);
        submission.Hall.AddRange(pending.Hall);
        return submission;
    }

    public static Run RunOf(RunInfo info) => new()
    {
        Kind = info.Kind switch
        {
            RunKind.Vanilla => Run.Types.Kind.Vanilla,
            RunKind.Seeded => Run.Types.Kind.Seeded,
            _ => Run.Types.Kind.Modded
        },
        SettingsId = info.SettingsId ?? "",
        SeedId = info.SeedId ?? "",
        Ootrr = info.Kind == RunKind.Seeded ? Version(info.Ootrr) : ""
    };

    static string Version(string? text) =>
        new string((text ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+').Take(VersionLimit).ToArray());

    public static Timestamp Stamp(DateTime time) => Timestamp.FromDateTime(time.ToUniversalTime());

    public static Snapshot Snapshot(int percent, DateTime time, string slotHash, bool session, IEnumerable<KeyValuePair<string, byte[]>> lists, TotalsReading? totals)
    {
        var snapshot = new Snapshot
        {
            Percent = (uint)percent,
            CompletionDefinition = CompletionDefinition,
            Time = Stamp(time),
            SlotHash = slotHash,
            Source = session ? Source.Session : Source.Save
        };
        foreach (var (key, bytes) in lists)
            snapshot.Lists[key] = ByteString.CopyFrom(bytes);
        if (totals is not null)
        {
            foreach (var (key, value) in totals.Values)
                snapshot.Totals[key] = value;
            snapshot.TotalsSaved = Stamp(totals.Saved);
        }
        return snapshot;
    }

    public static History History(HistoryRow row) => new()
    {
        Time = Stamp(row.Time),
        Type = row.Type,
        H1 = row.H1,
        H2 = row.H2,
        I1 = row.I1,
        I2 = row.I2,
        Secs = row.Secs
    };
}
