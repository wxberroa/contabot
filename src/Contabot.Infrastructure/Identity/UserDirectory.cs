using Contabot.Application.Abstractions;
using Contabot.Application.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Identity;

internal sealed class UserDirectory(UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, AppIdentityDbContext db) : IUserDirectory
{
    private const string UserNotFound = "El usuario no existe.";

    // Serializa las altas, cambios de rol y bajas: con un solo proceso basta para no quedarse sin administrador por una carrera.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken ct = default)
    {
        var all = await users.Users.AsNoTracking().OrderBy(u => u.Email).ToListAsync(ct);
        var result = new List<UserDto>(all.Count);
        foreach (var u in all) result.Add(await ToDtoAsync(u));
        return result;
    }

    public async Task<UserDto?> FindAsync(string id, CancellationToken ct = default) =>
        await users.FindByIdAsync(id) is { } user ? await ToDtoAsync(user) : null;

    public async Task<int> CountAsync(AppRole role, CancellationToken ct = default) =>
        (await users.GetUsersInRoleAsync(AppRoles.Name(role))).Count;

    public async Task<Result<string>> CreateAsync(string displayName, string email, string password, AppRole role, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(role)) return Error.Validation("Rol no válido.");
        await Gate.WaitAsync(ct);
        try
        {
            await IdentitySeeder.EnsureRolesAsync(roles);
            var clean = email.Trim();
            var user = new ApplicationUser
            {
                UserName = clean, Email = clean, EmailConfirmed = true,
                DisplayName = NormalizeName(displayName, clean),
            };

            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded) return Error.Validation(Describe(created));

            var assigned = await users.AddToRoleAsync(user, AppRoles.Name(role));
            if (assigned.Succeeded) return user.Id;

            await users.DeleteAsync(user); // no se deja un usuario sin rol
            return Error.Validation(Describe(assigned));
        }
        finally { Gate.Release(); }
    }

    public async Task<Result> SetRoleAsync(string id, AppRole role, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (await users.FindByIdAsync(id) is not { } user) return Error.NotFound(UserNotFound);
            await IdentitySeeder.EnsureRolesAsync(roles);

            var current = await users.GetRolesAsync(user);
            if (current.Count > 0) await users.RemoveFromRolesAsync(user, current);
            var result = await users.AddToRoleAsync(user, AppRoles.Name(role));
            if (!result.Succeeded) return Error.Validation(Describe(result));

            // Invalida las sesiones abiertas de esa persona: al volver a entrar tendrá el rol nuevo.
            await users.UpdateSecurityStampAsync(user);
            return Result.Success();
        }
        finally { Gate.Release(); }
    }

    public async Task<Result> SetPasswordAsync(string id, string password, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(id) is not { } user) return Error.NotFound(UserNotFound);

        var validators = users.PasswordValidators;
        foreach (var validator in validators)
        {
            var valid = await validator.ValidateAsync(users, user, password);
            if (!valid.Succeeded) return Error.Validation(Describe(valid));
        }

        // Sin tokens de recuperación (no hay correo): el administrador fija la contraseña directamente.
        var removed = await users.RemovePasswordAsync(user);
        if (!removed.Succeeded) return Error.Validation(Describe(removed));
        var added = await users.AddPasswordAsync(user, password);
        if (!added.Succeeded) return Error.Validation(Describe(added));

        await users.UpdateSecurityStampAsync(user); // cierra sus sesiones abiertas
        await users.ResetAccessFailedCountAsync(user);
        return Result.Success();
    }

    public async Task<Result> ChangePasswordAsync(string id, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        if (await users.FindByIdAsync(id) is not { } user) return Error.NotFound(UserNotFound);
        if (!await users.CheckPasswordAsync(user, currentPassword)) return Error.Validation("La contraseña actual no es correcta.");

        var changed = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!changed.Succeeded) return Error.Validation(Describe(changed));

        await users.UpdateSecurityStampAsync(user); // cierra las demás sesiones abiertas
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(string id, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (await users.FindByIdAsync(id) is not { } user) return Error.NotFound(UserNotFound);
            // Sus tokens de API se van con él: un token no puede sobrevivir a su dueño.
            await db.ApiTokens.Where(t => t.OwnerId == id).ExecuteDeleteAsync(ct);
            // Si alguno estaba cargado en este contexto, ya no existe: que el siguiente guardado no intente actualizarlo.
            foreach (var stale in db.ChangeTracker.Entries<Contabot.Domain.Security.ApiToken>().Where(e => e.Entity.OwnerId == id).ToList())
                stale.State = EntityState.Detached;
            var deleted = await users.DeleteAsync(user);
            return deleted.Succeeded ? Result.Success() : Error.Validation(Describe(deleted));
        }
        finally { Gate.Release(); }
    }

    private async Task<UserDto> ToDtoAsync(ApplicationUser user)
    {
        var names = await users.GetRolesAsync(user);
        var role = names.Select(n => AppRoles.TryParse(n, out var r) ? r : AppRole.Viewer).DefaultIfEmpty(AppRole.Viewer).Max();
        var email = user.Email ?? user.UserName ?? string.Empty;
        return new UserDto(user.Id, email, NormalizeName(user.DisplayName, email), role);
    }

    internal static string NormalizeName(string? displayName, string email)
    {
        var name = (displayName ?? string.Empty).Trim();
        if (name.Length == 0) name = email.Split('@')[0];
        return name.Length > ApplicationUser.MaxDisplayNameLength ? name[..ApplicationUser.MaxDisplayNameLength] : name;
    }

    internal static string Describe(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(e => Translate(e)));

    /// <summary>Los mensajes de Identity vienen en inglés: se traducen los habituales.</summary>
    private static string Translate(IdentityError e) => e.Code switch
    {
        "DuplicateUserName" or "DuplicateEmail" => Tr.T("Ya existe un usuario con ese correo."),
        "InvalidEmail" or "InvalidUserName" => Tr.T("El correo no es válido."),
        "PasswordTooShort" => Tr.T("La contraseña es demasiado corta (mínimo 10 caracteres)."),
        "PasswordRequiresDigit" => Tr.T("La contraseña necesita un número."),
        "PasswordRequiresLower" or "PasswordRequiresUpper" or "PasswordRequiresNonAlphanumeric" => Tr.T("La contraseña no cumple los requisitos."),
        _ => e.Description,
    };
}
