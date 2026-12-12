using Microsoft.AspNetCore.Identity;

namespace Contabot.Infrastructure.Identity;

/// <summary>Usuario del hogar. Vive aparte del dominio financiero: autenticación no es negocio.</summary>
public sealed class ApplicationUser : IdentityUser
{
    public const int MaxDisplayNameLength = 60;

    /// <summary>Cómo se le llama en la aplicación («Hola, Ana»). Si falta, se usa lo que va antes de la @ del correo.</summary>
    public string DisplayName { get; set; } = string.Empty;
}
