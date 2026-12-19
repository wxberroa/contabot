using System.Globalization;

namespace Contabot.Application.Abstractions;

/// <summary>
/// Traducción de los textos que genera la propia aplicación (avisos, lecturas de estadísticas, errores de importación).
/// El texto en español es la clave; la capa web enchufa el traductor real. Usa el idioma de la cultura actual, que es el de la
/// petición o, en los procesos en segundo plano, el que fije quien los lanza.
/// </summary>
public static class Tr
{
    /// <summary>Sin traductor (pruebas, otras herramientas) los textos salen en español.</summary>
    public static Func<string, object?[], string> Provider { get; set; } = (text, args) =>
        args.Length == 0 ? text : string.Format(CultureInfo.CurrentCulture, text, args);

    public static string T(string text, params object?[] args) => Provider(text, args);
}
