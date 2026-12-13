namespace Contabot.Application.Abstractions;

/// <summary>Si la configuración guiada del hogar (moneda, primeras cuentas) ya se completó u omitió.</summary>
public interface IOnboarding
{
    Task<bool> IsCompletedAsync(CancellationToken ct = default);
    Task CompleteAsync(CancellationToken ct = default);
}
