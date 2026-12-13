using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Abstractions;

/// <summary>Rol de un usuario del hogar. El orden importa: cada rol incluye lo que puede el anterior.</summary>
public enum AppRole
{
    /// <summary>Solo consulta: ve cuentas, movimientos, presupuestos… pero no cambia nada.</summary>
    Viewer = 0,
    /// <summary>Registra y edita las finanzas del hogar (cuentas, movimientos, presupuestos, importaciones).</summary>
    Member = 1,
    /// <summary>Además gestiona usuarios y roles, las monedas y la configuración.</summary>
    Admin = 2,
}

public static class AppRoles
{
    public static string Name(AppRole role) => role.ToString();

    public static bool TryParse(string? name, out AppRole role) =>
        Enum.TryParse(name, ignoreCase: true, out role) && Enum.IsDefined(role);

    public static string Label(AppRole role) => role switch
    {
        AppRole.Admin => "Administrador",
        AppRole.Member => "Miembro",
        _ => "Solo lectura",
    };

    public static string Description(AppRole role) => role switch
    {
        AppRole.Admin => "Todo: finanzas, usuarios, monedas y ajustes.",
        AppRole.Member => "Registra y edita cuentas, movimientos, presupuestos e importaciones.",
        _ => "Puede ver todo, pero no cambiar nada.",
    };
}

/// <summary>Rol mínimo que exige un comando. Sin atributo se exige <see cref="AppRole.Member"/>: por defecto, escribir es de miembros.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class RequiresRoleAttribute(AppRole role) : Attribute
{
    public AppRole Role { get; } = role;
}

/// <summary>El comando se ejecuta antes de saber quién es la persona (p. ej. validar un token de API).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class AllowAnonymousCommandAttribute : Attribute;

/// <summary>Quién ejecuta el caso de uso. <see cref="IsSystem"/> es un proceso interno (recurrentes), no una persona.</summary>
public sealed record Actor(bool IsSystem, string? UserId, AppRole? Role)
{
    public static Actor System { get; } = new(true, null, null);
    public static Actor Anonymous { get; } = new(false, null, null);
    public static Actor User(string id, AppRole role) => new(false, id, role);
}

public interface ICurrentActor
{
    Task<Actor> GetAsync(CancellationToken ct = default);
}

/// <summary>Comprueba el rol antes de ejecutar cualquier comando: la autorización vive en el servidor, no en lo que muestre la pantalla.</summary>
internal sealed class AuthorizedCommandHandler<TCommand, TResponse>(
    ICommandHandler<TCommand, TResponse> inner, ICurrentActor actors)
    : ICommandHandler<TCommand, TResponse>
{
    private static readonly AppRole? Required = Requirement();

    private static AppRole? Requirement()
    {
        var type = typeof(TCommand);
        if (Attribute.IsDefined(type, typeof(AllowAnonymousCommandAttribute))) return null;
        return ((RequiresRoleAttribute?)Attribute.GetCustomAttribute(type, typeof(RequiresRoleAttribute)))?.Role ?? AppRole.Member;
    }

    public async Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct = default)
    {
        if (Required is not { } required) return await inner.HandleAsync(command, ct);

        var actor = await actors.GetAsync(ct);
        if (actor.IsSystem) return await inner.HandleAsync(command, ct);
        if (actor.Role is not { } role) return Error.Unauthorized();
        if (role < required)
            return Error.Forbidden(required == AppRole.Admin
                ? "Solo un administrador puede hacer esto."
                : "Tu usuario es de solo lectura: no puede hacer cambios.");

        return await inner.HandleAsync(command, ct);
    }
}
