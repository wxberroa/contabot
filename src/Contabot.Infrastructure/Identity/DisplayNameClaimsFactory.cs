using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Contabot.Infrastructure.Identity;

/// <summary>Añade el nombre visible a la sesión para saludar sin consultar la base de datos en cada pantalla.</summary>
internal sealed class DisplayNameClaimsFactory(
    UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(users, roles, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        var name = UserDirectory.NormalizeName(user.DisplayName, user.Email ?? user.UserName ?? string.Empty);
        identity.AddClaim(new Claim(ClaimTypes.GivenName, name));
        return identity;
    }
}
