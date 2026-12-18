using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using OcarinaNotes.Npln.Auth;

namespace OcarinaNotes;

public sealed class AuthService
{
    const string Service = "/nn.npln.auth.v1.Auth/";
    const string AppId = "0400486024dec000";
    const string ExtId = "0ca71a4e4f544501";
    static readonly TimeSpan Ttl = TimeSpan.FromSeconds(28800);

    readonly Logger _log;
    readonly Lazy<IdentityStore> _store;
    readonly Lazy<TokenSigner> _signer;

    public AuthService(Logger log)
    {
        _log = log;
        _store = new Lazy<IdentityStore>(() => IdentityStore.Load(log));
        _signer = new Lazy<TokenSigner>(() => TokenSigner.Load(log));
    }

    public void Register(Dispatch dispatch)
    {
        dispatch.Unary<IssuePrearrangedUserTokenRequest, IssuePrearrangedUserTokenResponse>(Service + "IssuePrearrangedUserToken", IssuePrearrangedUserToken);
        dispatch.Unary<RefreshTokenRequest, RefreshTokenResponse>(Service + "RefreshToken", RefreshToken);
        dispatch.Unary<Empty, Empty>(Service + "ValidateToken", ValidateToken);
    }

    IssuePrearrangedUserTokenResponse IssuePrearrangedUserToken(Call call, IssuePrearrangedUserTokenRequest request)
    {
        var tenantHeader = call.Header("npln-tenant-id");
        if (string.IsNullOrEmpty(tenantHeader) || request.Tenant != "tenants/" + tenantHeader)
            throw new Refusal($"tenant does not match npln-tenant-id header {Quote(tenantHeader)}: {Describe(request)}");
        if (request.ExternalIdToken is null || request.ExternalIdToken.TokenCase != ExternalIdToken.TokenOneofCase.NsaIdToken || request.ExternalIdToken.NsaIdToken.Length == 0)
            throw new Refusal($"external_id_token.nsa_id_token is missing: {Describe(request)}");
        if (request.UserIndex is < 0 or > 15)
            throw new Refusal($"user_index out of range: {Describe(request)}");
        var identity = _store.Value.For(request.Tenant, request.UserIndex);
        var now = DateTimeOffset.UtcNow;
        var token = Issue(identity, now);
        _log.Write($"Stand-in: issued a token for {identity.Name}");
        return new IssuePrearrangedUserTokenResponse
        {
            User = new User
            {
                Name = identity.Name,
                Account = "accounts/" + identity.Account,
                CreateTime = Timestamp.FromDateTime(DateTime.SpecifyKind(identity.Created, DateTimeKind.Utc)),
                LastLoginTime = Timestamp.FromDateTimeOffset(now),
                ShortId = identity.ShortId
            },
            Token = token
        };
    }

    RefreshTokenResponse RefreshToken(Call call, RefreshTokenRequest request)
    {
        var identity = _store.Value.ByName(request.User);
        if (identity is null)
            throw new Refusal($"user is not one the stand-in issued: {Describe(request)}");
        if (identity.RefreshToken is null || request.RefreshToken != identity.RefreshToken)
            throw new Refusal($"refresh_token is not the one last issued for {identity.Name}: {Describe(request)}");
        var token = Issue(identity, DateTimeOffset.UtcNow);
        _log.Write($"Stand-in: refreshed the token for {identity.Name}");
        return new RefreshTokenResponse { Token = token };
    }

    Empty ValidateToken(Call call, Empty request)
    {
        Authorize(call);
        return new Empty();
    }

    public Identity Authorize(Call call)
    {
        var authorization = call.Header("authorization");
        if (authorization is null || !authorization.StartsWith("bearer ", StringComparison.OrdinalIgnoreCase))
            throw new Refusal($"authorization header is {Quote(authorization)}, not a bearer token");
        var identity = _store.Value.ByAccessToken(authorization["bearer ".Length..]);
        if (identity is null)
            throw new Refusal("authorization bearer token is not the one the stand-in issued last");
        var uid = call.Header("uid");
        if (uid is not null && uid != identity.User)
            throw new Refusal($"uid header {Quote(uid)} is not the token's user {identity.User}");
        return identity;
    }

    Token Issue(Identity identity, DateTimeOffset now)
    {
        var header = new { alg = "ES256", jku = "jwkSets/nplnAccessToken", kid = _store.Value.Kid };
        var payload = new
        {
            exp = now.Add(Ttl).ToUnixTimeSeconds(),
            iat = now.ToUnixTimeSeconds(),
            iss = "default iss",
            sub = identity.User,
            npln = new
            {
                aid = identity.Account,
                app_id = AppId,
                authorization = new
                {
                    allow = new[] { "nn.npln.auth.**", "**" },
                    deny = Array.Empty<string>(),
                    nso_restricted = false
                },
                ext_id = ExtId,
                ext_id_type = 1,
                tid = identity.TenantId
            }
        };
        var accessToken = _signer.Value.Sign(header, payload);
        var refreshToken = Guid.NewGuid().ToString();
        _store.Value.Issued(identity, accessToken, refreshToken);
        return new Token
        {
            User = identity.Name,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            Ttl = Duration.FromTimeSpan(Ttl)
        };
    }

    static string Describe(IMessage message) => JsonFormatter.Default.Format(message);

    static string Quote(string? value) => value is null ? "(absent)" : $"\"{value}\"";
}
