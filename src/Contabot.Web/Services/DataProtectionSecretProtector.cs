using System.Security.Cryptography;
using Contabot.Application.Notifications;
using Microsoft.AspNetCore.DataProtection;

namespace Contabot.Web.Services;

/// <summary>
/// Cifra los secretos de los canales (contraseña SMTP, token de Telegram…) con las claves de protección de datos de la
/// aplicación: en la base de datos nunca quedan en claro. Si se pierden las claves (carpeta de claves borrada) los secretos
/// dejan de poder leerse y hay que volver a escribirlos.
/// </summary>
internal sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("Contabot.NotificationSecrets.v1");

    public string Protect(string plainText) => _protector.Protect(plainText);

    public string? Unprotect(string protectedText)
    {
        try { return _protector.Unprotect(protectedText); }
        catch (CryptographicException) { return null; }
    }
}
