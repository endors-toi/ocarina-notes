using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace OcarinaNotes;

public sealed record WorldIdentity(string InstallId, byte[] Key)
{
    static readonly object Lock = new();

    public string KeyText => Convert.ToBase64String(Key);

    public static WorldIdentity? Load(Logger log)
    {
        lock (Lock)
            return Read(log);
    }

    public static WorldIdentity Create(Logger log)
    {
        lock (Lock)
        {
            if (Read(log) is { } known)
                return known;
            var made = new WorldIdentity(SaveLibrary.NewId(), RandomNumberGenerator.GetBytes(32));
            var record = new JsonObject
            {
                ["install_id"] = made.InstallId,
                ["key"] = made.KeyText
            };
            AtomicFile.WriteUnique(DataDir.WorldIdentity, record.ToJsonString());
            log.Write($"World: this install's identity is made, {made.InstallId}");
            return made;
        }
    }

    public static void Forget(Logger log)
    {
        lock (Lock)
        {
            try
            {
                if (File.Exists(DataDir.WorldIdentity))
                    File.Delete(DataDir.WorldIdentity);
                log.Write("World: this install's identity is forgotten");
            }
            catch (Exception e)
            {
                log.Write($"World: the identity could not be forgotten: {e.Message}");
            }
        }
    }

    static WorldIdentity? Read(Logger log)
    {
        try
        {
            if (!File.Exists(DataDir.WorldIdentity))
                return null;
            var node = JsonNode.Parse(File.ReadAllText(DataDir.WorldIdentity))!.AsObject();
            var id = node["install_id"]!.GetValue<string>();
            var key = Convert.FromBase64String(node["key"]!.GetValue<string>());
            return id.Length == 26 && key.Length == 32 ? new WorldIdentity(id, key) : null;
        }
        catch (Exception e)
        {
            log.Write($"World: the identity could not be read: {e.Message}");
            return null;
        }
    }
}
