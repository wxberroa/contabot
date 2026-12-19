using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Contabot.Application.Abstractions;

namespace Contabot.Application.Respaldo;

/// <summary>
/// Copia completa de la base de datos: cada tabla como una lista JSON (finanzas, usuarios con sus contraseñas ya cifradas
/// por Identity, tokens de API, canales de notificación con sus secretos en claro —el archivo va cifrado—, ajustes…).
/// </summary>
public sealed record BackupSnapshot(int Format, DateTimeOffset CreatedAt, IReadOnlyList<string> Migrations, IReadOnlyDictionary<string, string> Tables)
{
    public const int CurrentFormat = 1;
}

public sealed record RestoreSummary(int Tables, int Rows);

/// <summary>Lee y reemplaza todo el contenido de la base de datos. La implementa la infraestructura.</summary>
public interface IBackupStore
{
    Task<BackupSnapshot> ReadAsync(CancellationToken ct = default);
    /// <summary>Borra todo lo que hay y carga la copia, en una sola transacción: o queda todo o no cambia nada.</summary>
    Task<Result<RestoreSummary>> ReplaceAllAsync(BackupSnapshot snapshot, CancellationToken ct = default);
}

/// <summary>Archivo de respaldo: JSON comprimido y cifrado con una contraseña (AES-256-GCM, clave por PBKDF2).</summary>
public static class BackupCodec
{
    public const int MinPassphraseLength = 10;
    private static readonly byte[] Magic = "CTBK"u8.ToArray();
    private const byte Version = 1;
    private const int Iterations = 600_000;

    public static byte[] Encode(BackupSnapshot snapshot, string passphrase)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(json);

        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var header = Header(salt, nonce);
        var plain = packed.ToArray();
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(Key(passphrase, salt), 16)) aes.Encrypt(nonce, plain, cipher, tag, header);

        return [.. header, .. tag, .. cipher];
    }

    public static Result<BackupSnapshot> Decode(byte[] file, string passphrase)
    {
        const int headerLength = 4 + 1 + 16 + 12;
        if (file.Length < headerLength + 16 || !file.AsSpan(0, 4).SequenceEqual(Magic) || file[4] != Version)
            return Error.Validation("El archivo no es un respaldo de Contabot (o es de una versión que no entiendo).");

        var salt = file.AsSpan(5, 16).ToArray();
        var nonce = file.AsSpan(21, 12).ToArray();
        var header = file.AsSpan(0, headerLength).ToArray();
        var tag = file.AsSpan(headerLength, 16).ToArray();
        var cipher = file.AsSpan(headerLength + 16).ToArray();
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(Key(passphrase, salt), 16);
            aes.Decrypt(nonce, cipher, tag, plain, header);

            using var gzip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
            var snapshot = JsonSerializer.Deserialize<BackupSnapshot>(gzip);
            return snapshot is null ? Error.Validation("El respaldo está vacío.") : snapshot;
        }
        catch (CryptographicException)
        {
            return Error.Validation("La contraseña no es correcta o el archivo está dañado.");
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            return Error.Validation("El respaldo está dañado.");
        }
    }

    private static byte[] Header(byte[] salt, byte[] nonce) => [.. Magic, Version, .. salt, .. nonce];

    private static byte[] Key(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, Iterations, HashAlgorithmName.SHA256, 32);
}

/// <summary>Genera el archivo de respaldo. Solo administradores: incluye usuarios, tokens y secretos.</summary>
[RequiresRole(AppRole.Admin)]
public sealed record CreateBackupCommand(string Passphrase);

/// <summary>Reemplaza TODO lo que hay por el contenido del respaldo. Solo administradores.</summary>
[RequiresRole(AppRole.Admin)]
public sealed record RestoreBackupCommand(byte[] File, string Passphrase);

internal sealed class CreateBackupHandler(IBackupStore store) : ICommandHandler<CreateBackupCommand, byte[]>
{
    public async Task<Result<byte[]>> HandleAsync(CreateBackupCommand c, CancellationToken ct = default)
    {
        if ((c.Passphrase ?? string.Empty).Length < BackupCodec.MinPassphraseLength)
            return Error.Validation("La contraseña del respaldo debe tener al menos {0} caracteres.", BackupCodec.MinPassphraseLength);
        return BackupCodec.Encode(await store.ReadAsync(ct), c.Passphrase!);
    }
}

internal sealed class RestoreBackupHandler(IBackupStore store) : ICommandHandler<RestoreBackupCommand, RestoreSummary>
{
    public async Task<Result<RestoreSummary>> HandleAsync(RestoreBackupCommand c, CancellationToken ct = default)
    {
        var snapshot = BackupCodec.Decode(c.File, c.Passphrase ?? string.Empty);
        if (snapshot.IsFailure) return snapshot.Error!;
        return await store.ReplaceAllAsync(snapshot.Value, ct);
    }
}
