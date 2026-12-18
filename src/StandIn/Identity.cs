using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OcarinaNotes;

public sealed class Identity
{
    [JsonPropertyName("tenant")]
    public string Tenant { get; set; } = "";

    [JsonPropertyName("user_index")]
    public int UserIndex { get; set; }

    [JsonPropertyName("user")]
    public string User { get; set; } = "";

    [JsonPropertyName("account")]
    public string Account { get; set; } = "";

    [JsonPropertyName("short_id")]
    public long ShortId { get; set; }

    [JsonPropertyName("created")]
    public DateTime Created { get; set; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    [JsonIgnore]
    public string Name => $"{Tenant}/users/{User}";

    [JsonIgnore]
    public string TenantId => Tenant.StartsWith("tenants/", StringComparison.Ordinal) ? Tenant["tenants/".Length..] : Tenant;
}

public sealed class IdentityStore
{
    const string Alphabet = "abcdefghijklmnopqrstuvwxyz234567";
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    sealed class Contents
    {
        [JsonPropertyName("kid")]
        public string Kid { get; set; } = "";

        [JsonPropertyName("identities")]
        public List<Identity> Identities { get; set; } = new();
    }

    readonly object _lock = new();
    readonly Contents _contents;

    IdentityStore(Contents contents) => _contents = contents;

    public static IdentityStore Load(Logger log)
    {
        Directory.CreateDirectory(DataDir.Standin);
        if (File.Exists(DataDir.Identity))
        {
            var loaded = JsonSerializer.Deserialize<Contents>(File.ReadAllText(DataDir.Identity));
            if (loaded is not null && loaded.Kid.Length > 0)
                return new IdentityStore(loaded);
        }
        var store = new IdentityStore(new Contents { Kid = Guid.NewGuid().ToString() });
        store.Save();
        log.Write($"Created the stand-in identity store (kid {store.Kid})");
        return store;
    }

    public string Kid => _contents.Kid;

    public Identity For(string tenant, int userIndex)
    {
        lock (_lock)
        {
            var existing = _contents.Identities.FirstOrDefault(i => i.Tenant == tenant && i.UserIndex == userIndex);
            if (existing is not null)
                return existing;
            var identity = new Identity
            {
                Tenant = tenant,
                UserIndex = userIndex,
                User = "u-" + Random20(),
                Account = "a-" + Random20(),
                ShortId = RandomNumberGenerator.GetInt32(1, int.MaxValue),
                Created = DateTime.UtcNow
            };
            _contents.Identities.Add(identity);
            Save();
            return identity;
        }
    }

    public Identity? ByName(string name)
    {
        lock (_lock)
            return _contents.Identities.FirstOrDefault(i => i.Name == name);
    }

    public Identity? ByAccessToken(string accessToken)
    {
        lock (_lock)
            return _contents.Identities.FirstOrDefault(i => i.AccessToken == accessToken);
    }

    public void Issued(Identity identity, string accessToken, string refreshToken)
    {
        lock (_lock)
        {
            identity.AccessToken = accessToken;
            identity.RefreshToken = refreshToken;
            Save();
        }
    }

    void Save() => File.WriteAllText(DataDir.Identity, JsonSerializer.Serialize(_contents, Options));

    static string Random20()
    {
        var bytes = RandomNumberGenerator.GetBytes(20);
        var chars = new char[20];
        for (var i = 0; i < 20; i++)
            chars[i] = Alphabet[bytes[i] & 31];
        return new string(chars);
    }
}
