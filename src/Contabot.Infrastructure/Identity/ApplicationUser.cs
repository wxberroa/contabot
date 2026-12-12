using Microsoft.AspNetCore.Identity;

namespace Contabot.Infrastructure.Identity;

/// <summary>Usuario del hogar. Vive aparte del dominio financiero: autenticación no es negocio.</summary>
public sealed class ApplicationUser : IdentityUser;
