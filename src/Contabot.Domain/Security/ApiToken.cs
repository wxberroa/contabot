using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Security;

public readonly record struct ApiTokenId(Guid Value)
{
    public static ApiTokenId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

public sealed record ApiTokenIssued(ApiTokenId TokenId, string OwnerId, string Name, ApiScopes Scopes, DateTimeOffset? ExpiresAt)
    : IDomainEvent;

public sealed record ApiTokenRevoked(ApiTokenId TokenId, string OwnerId, string Name) : IDomainEvent;

/// <summary>El token en claro, que solo existe en el momento de crearlo. No se puede volver a obtener.</summary>
public sealed record IssuedApiToken(ApiToken Token, string PlainText);

/// <summary>
/// Raíz del agregado Token de API para integraciones. Formato: <c>ctb_{idPúblico}_{secreto}</c>.
/// <list type="bullet">
/// <item>El secreto tiene 256 bits aleatorios y NUNCA se guarda: solo su hash SHA-256.</item>
/// <item>El id público permite localizar el token sin comparar secretos en la base de datos.</item>
/// <item>El prefijo <c>ctb_</c> facilita detectarlos si se filtran en un repositorio.</item>
/// </list>
/// </summary>
public sealed class ApiToken : AggregateRoot<ApiTokenId>
{
    public const string Prefix = "ctb";
    public const int MaxNameLength = 80;
    /// <summary>Máximo de caducidad habitual; "sin caducidad" es una decisión explícita (<c>lifetime: null</c>).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(365);
    /// <summary>Para no escribir en base de datos en cada petición, el "último uso" se refresca como mucho cada tanto.</summary>
    private static readonly TimeSpan UsageResolution = TimeSpan.FromMinutes(5);

    public string OwnerId { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string PublicId { get; private set; } = string.Empty;
    public byte[] SecretHash { get; private set; } = [];
    public ApiScopes Scopes { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset? LastUsedAt { get; private set; }
    public string? LastUsedIp { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    private ApiToken() { }

    /// <param name="lifetime">Vigencia. <c>null</c> = no caduca (se desaconseja).</param>
    public static IssuedApiToken Issue(string ownerId, string name, ApiScopes scopes, TimeSpan? lifetime, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(ownerId)) throw new DomainException("El token necesita un propietario.");
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Ponle un nombre al token para reconocerlo después.");
        if (name.Trim().Length > MaxNameLength) throw new DomainException("El nombre admite como máximo {0} caracteres.", MaxNameLength);
        if (lifetime is { } l && (l <= TimeSpan.Zero || l > MaxLifetime))
            throw new DomainException("La vigencia debe estar entre 1 día y 365 días, o ser «sin caducidad».");

        var publicId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

        var token = new ApiToken
        {
            Id = ApiTokenId.New(),
            OwnerId = ownerId,
            Name = name.Trim(),
            PublicId = publicId,
            SecretHash = Hash(secret),
            Scopes = scopes,
            CreatedAt = now,
            ExpiresAt = lifetime is null ? null : now + lifetime,
        };
        token.Raise(new ApiTokenIssued(token.Id, ownerId, token.Name, scopes, token.ExpiresAt));
        return new IssuedApiToken(token, $"{Prefix}_{publicId}_{secret}");
    }

    /// <summary>Separa un token presentado en (idPúblico, secreto). Devuelve false si no tiene el formato esperado.</summary>
    public static bool TryParse(string? presented, out string publicId, out string secret)
    {
        publicId = secret = string.Empty;
        if (string.IsNullOrEmpty(presented) || presented.Length > 200) return false;

        // El secreto es base64url y puede contener '_': solo se parte en los dos primeros guiones bajos.
        var parts = presented.Split('_', 3);
        if (parts.Length != 3 || parts[0] != Prefix || parts[1].Length != 16 || parts[2].Length == 0) return false;

        publicId = parts[1];
        secret = parts[2];
        return true;
    }

    public bool IsRevoked => RevokedAt is not null;
    public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } e && now >= e;
    public bool IsUsable(DateTimeOffset now) => !IsRevoked && !IsExpired(now);

    /// <summary>Comparación en tiempo constante del secreto presentado contra el hash guardado.</summary>
    public bool Matches(string secret) =>
        CryptographicOperations.FixedTimeEquals(Hash(secret), SecretHash);

    public void Revoke(DateTimeOffset now)
    {
        if (IsRevoked) return;
        RevokedAt = now;
        Raise(new ApiTokenRevoked(Id, OwnerId, Name));
    }

    /// <returns>true si cambió algo que haya que guardar.</returns>
    public bool RecordUse(DateTimeOffset now, string? ip)
    {
        var stale = LastUsedAt is null || now - LastUsedAt >= UsageResolution;
        var newIp = ip is not null && ip != LastUsedIp;
        if (!stale && !newIp) return false;

        LastUsedAt = now;
        LastUsedIp = ip is { Length: > 45 } ? ip[..45] : ip;
        return true;
    }

    private static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));
}

public interface IApiTokenRepository
{
    Task<ApiToken?> GetAsync(ApiTokenId id, CancellationToken ct = default);
    Task<ApiToken?> FindByPublicIdAsync(string publicId, CancellationToken ct = default);
    Task<int> CountActiveAsync(string ownerId, DateTimeOffset now, CancellationToken ct = default);
    void Add(ApiToken token);
}

/// <summary>Confirma los cambios de seguridad (usuarios y tokens viven en su propio almacén, aparte de las finanzas).</summary>
public interface ISecurityUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
