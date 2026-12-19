using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Abstractions;

/// <summary>Fallo esperable de un caso de uso (validación, no encontrado, conflicto…).</summary>
public sealed record Error(string Code, string Message, string? Template = null, object?[]? Args = null)
{
    /// <summary>
    /// El mensaje se escribe como plantilla en español («Ya existe la cuenta «{0}».», nombre): <see cref="Message"/> es el
    /// texto ya formateado y <see cref="Template"/>/<see cref="Args"/> permiten a la interfaz y a la API traducirlo.
    /// </summary>
    private static Error Make(string code, string template, object?[] args) =>
        new(code, args.Length == 0 ? template : string.Format(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), template, args), template, args);

    public static Error Validation(string template, params object?[] args) => Make("validation", template, args);
    public static Error NotFound(string template, params object?[] args) => Make("not_found", template, args);
    public static Error Conflict(string template, params object?[] args) => Make("conflict", template, args);
    /// <summary>Código «duplicate»: el movimiento se parece mucho a uno que ya existe. Un cliente puede insistir si de verdad es otro.</summary>
    public static Error Duplicate(string template, params object?[] args) => Make("duplicate", template, args);
    public static Error Unauthorized() => Make("unauthorized", "Credenciales no válidas.", []);
    public static Error Forbidden(string template, params object?[] args) => Make("forbidden", template, args);

    public static Error FromDomain(DomainException e) => new("validation", e.Message, e.Template, e.Args);
}

/// <summary>Resultado explícito: evita usar excepciones como flujo de control en la capa de aplicación.</summary>
public class Result
{
    public bool IsSuccess { get; }
    public Error? Error { get; }
    public bool IsFailure => !IsSuccess;

    protected Result(bool isSuccess, Error? error)
    {
        IsSuccess = isSuccess;
        Error = error;
    }

    public static Result Success() => new(true, null);
    public static Result<T> Success<T>(T value) => new(value, true, null);
    public static Result Failure(Error error) => new(false, error);
    public static Result<T> Failure<T>(Error error) => new(default, false, error);

    public static implicit operator Result(Error error) => Failure(error);
}

public sealed class Result<T> : Result
{
    private readonly T? _value;

    internal Result(T? value, bool isSuccess, Error? error) : base(isSuccess, error) => _value = value;

    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("No se puede leer el valor de un resultado fallido.");

    public static implicit operator Result<T>(T value) => Success(value);
    public static implicit operator Result<T>(Error error) => Failure<T>(error);
}
