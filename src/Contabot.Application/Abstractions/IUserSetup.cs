namespace Contabot.Application.Abstractions;

/// <summary>
/// Alta del acceso al hogar. La aplicación es de un solo hogar: el primer usuario se crea en la
/// configuración inicial y después el registro público queda cerrado.
/// </summary>
public interface IUserSetup
{
    Task<bool> IsSetupRequiredAsync(CancellationToken ct = default);
    Task<Result> CreateFirstUserAsync(string email, string password, CancellationToken ct = default);
}
