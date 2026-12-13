using Contabot.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Infrastructure.Identity;

public static class IdentitySeeder
{
    internal static async Task EnsureRolesAsync(RoleManager<IdentityRole> roles)
    {
        foreach (var role in Enum.GetValues<AppRole>())
        {
            var name = AppRoles.Name(role);
            if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole(name));
        }
    }

    /// <summary>
    /// Crea los roles y da el de administrador a quien aún no tenga ninguno: así las instalaciones anteriores a los roles
    /// (donde el único usuario lo podía todo) siguen funcionando igual.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        await EnsureRolesAsync(roles);

        foreach (var user in await users.Users.ToListAsync())
        {
            if ((await users.GetRolesAsync(user)).Count == 0)
                await users.AddToRoleAsync(user, AppRoles.Name(AppRole.Admin));

            // Usuarios anteriores al nombre visible: se les da uno a partir del correo (lo que va antes de la @).
            if (string.IsNullOrWhiteSpace(user.DisplayName))
            {
                user.DisplayName = UserDirectory.NormalizeName(null, user.Email ?? user.UserName ?? string.Empty);
                await users.UpdateAsync(user);
            }
        }
    }
}
