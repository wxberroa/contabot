using Contabot.Application.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Identity;

internal sealed class UserSetupService(UserManager<ApplicationUser> users) : IUserSetup
{
    // Serializa la creación del primer usuario dentro del proceso (la app corre como una sola instancia).
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public Task<bool> IsSetupRequiredAsync(CancellationToken ct = default) => users.Users.AnyAsync(ct).ContinueWith(t => !t.Result, ct);

    public async Task<Result> CreateFirstUserAsync(string email, string password, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (!await IsSetupRequiredAsync(ct))
                return Error.Conflict("La configuración inicial ya se completó.");

            var user = new ApplicationUser { UserName = email.Trim(), Email = email.Trim(), EmailConfirmed = true };
            var created = await users.CreateAsync(user, password);
            return created.Succeeded
                ? Result.Success()
                : Error.Validation(string.Join(" ", created.Errors.Select(e => e.Description)));
        }
        finally
        {
            Gate.Release();
        }
    }
}
