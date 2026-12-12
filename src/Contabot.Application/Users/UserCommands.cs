using Contabot.Application.Abstractions;

namespace Contabot.Application.Users;

public sealed record UserDto(string Id, string Email, string DisplayName, AppRole Role);

/// <summary>Operaciones primitivas sobre los usuarios; las reglas de negocio (último administrador…) viven en los comandos.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyList<UserDto>> ListAsync(CancellationToken ct = default);
    Task<UserDto?> FindAsync(string id, CancellationToken ct = default);
    Task<int> CountAsync(AppRole role, CancellationToken ct = default);
    Task<Result<string>> CreateAsync(string displayName, string email, string password, AppRole role, CancellationToken ct = default);
    Task<Result> SetRoleAsync(string id, AppRole role, CancellationToken ct = default);
    Task<Result> SetPasswordAsync(string id, string password, CancellationToken ct = default);
    /// <summary>Cambio por la propia persona: exige la contraseña actual.</summary>
    Task<Result> ChangePasswordAsync(string id, string currentPassword, string newPassword, CancellationToken ct = default);
    Task<Result> DeleteAsync(string id, CancellationToken ct = default);
}

[RequiresRole(AppRole.Admin)]
public sealed record CreateUserCommand(string DisplayName, string Email, string Password, AppRole Role);

[RequiresRole(AppRole.Admin)]
public sealed record ChangeUserRoleCommand(string UserId, AppRole Role);

[RequiresRole(AppRole.Admin)]
public sealed record ResetUserPasswordCommand(string UserId, string Password);

[RequiresRole(AppRole.Admin)]
public sealed record DeleteUserCommand(string UserId);

/// <summary>Cualquier usuario cambia SU contraseña (la de otro solo la restablece un administrador).</summary>
[RequiresRole(AppRole.Viewer)]
public sealed record ChangeOwnPasswordCommand(string CurrentPassword, string NewPassword);

internal sealed class ChangeOwnPasswordHandler(IUserDirectory users, ICurrentActor actors) : ICommandHandler<ChangeOwnPasswordCommand, string>
{
    public async Task<Result<string>> HandleAsync(ChangeOwnPasswordCommand c, CancellationToken ct = default)
    {
        if ((await actors.GetAsync(ct)).UserId is not { } me) return Error.Unauthorized();
        var result = await users.ChangePasswordAsync(me, c.CurrentPassword, c.NewPassword, ct);
        return result.IsFailure ? result.Error! : me;
    }
}

internal sealed class CreateUserHandler(IUserDirectory users) : ICommandHandler<CreateUserCommand, string>
{
    public Task<Result<string>> HandleAsync(CreateUserCommand c, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(c.Email)
            ? Task.FromResult<Result<string>>(Error.Validation("Indica el correo."))
            : users.CreateAsync(c.DisplayName, c.Email, c.Password, c.Role, ct);
}

internal sealed class ChangeUserRoleHandler(IUserDirectory users)
    : ICommandHandler<ChangeUserRoleCommand, string>
{
    public async Task<Result<string>> HandleAsync(ChangeUserRoleCommand c, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(c.Role)) return Error.Validation("Rol no válido.");
        if (await users.FindAsync(c.UserId, ct) is not { } user) return Error.NotFound("El usuario no existe.");
        if (user.Role == c.Role) return c.UserId;

        // Siempre debe quedar al menos un administrador, o nadie podría gestionar el hogar.
        if (user.Role == AppRole.Admin && await users.CountAsync(AppRole.Admin, ct) <= 1)
            return Error.Conflict("Es el único administrador: nombra a otro antes de cambiarle el rol.");

        var result = await users.SetRoleAsync(c.UserId, c.Role, ct);
        return result.IsFailure ? result.Error! : c.UserId;
    }
}

internal sealed class ResetUserPasswordHandler(IUserDirectory users) : ICommandHandler<ResetUserPasswordCommand, string>
{
    public async Task<Result<string>> HandleAsync(ResetUserPasswordCommand c, CancellationToken ct = default)
    {
        if (await users.FindAsync(c.UserId, ct) is null) return Error.NotFound("El usuario no existe.");
        var result = await users.SetPasswordAsync(c.UserId, c.Password, ct);
        return result.IsFailure ? result.Error! : c.UserId;
    }
}

internal sealed class DeleteUserHandler(IUserDirectory users, ICurrentActor actors) : ICommandHandler<DeleteUserCommand, string>
{
    public async Task<Result<string>> HandleAsync(DeleteUserCommand c, CancellationToken ct = default)
    {
        if (await users.FindAsync(c.UserId, ct) is not { } user) return Error.NotFound("El usuario no existe.");
        if ((await actors.GetAsync(ct)).UserId == c.UserId) return Error.Conflict("No puedes eliminar tu propio usuario.");
        if (user.Role == AppRole.Admin && await users.CountAsync(AppRole.Admin, ct) <= 1)
            return Error.Conflict("Es el único administrador: no se puede eliminar.");

        var result = await users.DeleteAsync(c.UserId, ct);
        return result.IsFailure ? result.Error! : c.UserId;
    }
}
