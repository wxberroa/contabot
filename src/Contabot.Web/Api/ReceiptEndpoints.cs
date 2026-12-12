using Contabot.Application.Queries;
using Contabot.Domain.Receipts;

namespace Contabot.Web.Api;

public static class ReceiptEndpoints
{
    /// <summary>
    /// Sirve un comprobante a la sesión iniciada (política por defecto: la cookie, no los tokens de la API).
    /// El tipo de contenido sale de la cabecera real del archivo, validada al guardarlo; con «nosniff» el
    /// navegador no lo reinterpreta. Los formatos admitidos no ejecutan código (no hay SVG ni HTML).
    /// </summary>
    public static IEndpointRouteBuilder MapReceiptFiles(this IEndpointRouteBuilder app)
    {
        app.MapGet("/comprobantes/{id:guid}", async (Guid id, bool? descargar, HttpContext http, IReceiptQueries queries, CancellationToken ct) =>
        {
            var file = await queries.GetFileAsync(new ReceiptId(id), ct);
            if (file is null) return Results.NotFound();

            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.CacheControl = "private, max-age=86400"; // el archivo de un Id nunca cambia
            return Results.File(file.Content, file.ContentType,
                fileDownloadName: descargar == true ? file.FileName : null,
                enableRangeProcessing: true);
        });
        return app;
    }
}
