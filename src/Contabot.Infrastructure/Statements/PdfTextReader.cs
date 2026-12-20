using Contabot.Application.Statements;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace Contabot.Infrastructure.Statements;

/// <summary>Lee el texto de un PDF con PdfPig, en memoria. Soporta PDF cifrados cuando se da la contraseña.</summary>
internal sealed class PdfTextReader : IPdfTextReader
{
    private const int MaxPages = 60;

    public PdfReadResult Read(byte[] pdf, string? password)
    {
        try
        {
            var options = new ParsingOptions { Password = password ?? string.Empty, UseLenientParsing = true, SkipMissingFonts = true };
            using var document = PdfDocument.Open(pdf, options);
            var pages = new List<string>();
            foreach (var page in document.GetPages().Take(MaxPages))
                pages.Add(string.Join("\n", UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(page).Split('\n').Select(l => l.TrimEnd())));
            return new(PdfReadState.Ready, pages, null);
        }
        catch (PdfDocumentEncryptedException)
        {
            return PdfReadResult.Of(string.IsNullOrEmpty(password) ? PdfReadState.NeedsPassword : PdfReadState.WrongPassword);
        }
        catch (Exception)    // PdfPig lanza tipos muy variados ante un archivo dañado: para quien llama todos significan «no se pudo leer»
        {
            return PdfReadResult.Of(PdfReadState.Failed, "No se pudo leer el PDF: el archivo está dañado o no es un PDF.");
        }
    }
}
