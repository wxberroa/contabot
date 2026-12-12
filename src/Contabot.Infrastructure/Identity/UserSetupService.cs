using Contabot.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Identity;

internal sealed class UserSetupService(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles) : IUserSetup
{
    // Serializa la creación del primer usuario dentro del proceso (la app corre como una sola instancia).
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public Task<bool> IsSetupRequiredAsync(CancellationToken ct = default) => users.Users.AnyAsync(ct).ContinueWith(t => !t.Result, ct);

    public async Task<Result> CreateFirstUserAsync(string displayName, string email, string password, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (!await IsSetupRequiredAsync(ct))
                return Error.Conflict("La configuración inicial ya se completó.");

            await IdentitySeeder.EnsureRolesAsync(roles);
            var clean = email.Trim();
            var user = new ApplicationUser
            {
                UserName = clean, Email = clean, EmailConfirmed = true,
                DisplayName = UserDirectory.NormalizeName(displayName, clean),
            };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded) return Error.Validation(UserDirectory.Describe(created));

            await users.AddToRoleAsync(user, AppRoles.Name(AppRole.Admin)); // el primero administra el hogar
            return Result.Success();
        }
        finally
        {
            Gate.Release();
        }
    }
}
