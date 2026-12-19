namespace Contabot.Domain.SharedKernel;

/// <summary>
/// Se ha roto una invariante de negocio. El mensaje es apto para mostrarlo al usuario. Se escribe como plantilla
/// («El nombre admite como máximo {0} caracteres.», 60) para que la interfaz pueda traducirla sin perder los valores.
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string template, params object?[] args)
        : base(args.Length == 0 ? template : string.Format(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), template, args))
    {
        Template = template;
        Args = args;
    }

    /// <summary>Texto en español con huecos {0}; es la clave de traducción.</summary>
    public string Template { get; }

    public object?[] Args { get; }
}
