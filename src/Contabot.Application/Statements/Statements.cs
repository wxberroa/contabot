using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace Contabot.Application.Statements;

public enum PdfReadState { Ready, NeedsPassword, WrongPassword, Failed }

/// <param name="Pages">El texto de cada página, tal cual sale del PDF (sin ocultar nada todavía).</param>
public sealed record PdfReadResult(PdfReadState State, IReadOnlyList<string> Pages, string? Error)
{
    public static PdfReadResult Of(PdfReadState state, string? error = null) => new(state, [], error);
}

/// <summary>Lee el texto de un PDF. Implementada en infraestructura (la librería de PDF no entra en la capa de aplicación).</summary>
public interface IPdfTextReader
{
    /// <summary>Nunca lanza: un PDF cifrado sin contraseña (o con una errónea) o ilegible se devuelve como estado.</summary>
    PdfReadResult Read(byte[] pdf, string? password);
}

public enum StatementState { Ready, NeedsPassword, WrongPassword, Failed }

public sealed record StatementInfo(Guid Id, string FileName, StatementState State, int Chunks, string? Error);

/// <summary>
/// Estados de cuenta subidos, solo en memoria y por poco tiempo. Del PDF solo se guarda el TEXTO ya con los números largos
/// ocultos; los bytes y la contraseña se descartan en cuanto se lee. Nada se escribe en disco ni en la base de datos.
/// </summary>
public interface IStatementStore
{
    /// <summary>Guarda el PDF y lo intenta leer. Si está cifrado, queda pendiente de contraseña (<see cref="Unlock"/>).</summary>
    StatementInfo Add(string fileName, byte[] pdf);

    /// <summary>La contraseña solo se usa para abrir el PDF en este momento: no se guarda.</summary>
    StatementInfo Unlock(Guid id, string password);

    StatementInfo? Get(Guid id);

    /// <summary>Un fragmento (1…n) del texto del estado, ya sin números largos. Null si no existe o aún no se pudo leer.</summary>
    string? Chunk(Guid id, int number);

    void Remove(Guid id);
}

/// <summary>Oculta lo que el modelo no necesita para conciliar: números de tarjeta y de cuenta.</summary>
public static partial class StatementText
{
    /// <summary>
    /// «4111 1111 1111 4242» → «•••• 4242». Una secuencia de 9 o más dígitos (con espacios o guiones entre grupos) es un número
    /// de tarjeta o de cuenta; los importes llevan separadores de miles y decimales, y las fechas no pasan de 8 dígitos seguidos.
    /// </summary>
    public static string Mask(string text) => LongNumber().Replace(text, m =>
    {
        var digits = new string(m.Value.Where(char.IsDigit).ToArray());
        return digits.Length < 9 ? m.Value : "•••• " + digits[^4..];
    });

    [GeneratedRegex(@"(?<![\d.,])\d(?:[ -]?\d){8,}(?![\d])")]
    private static partial Regex LongNumber();
}

internal sealed class StatementStore(IPdfTextReader reader, TimeProvider clock) : IStatementStore
{
    public const int ChunkSize = 6000;
    public const int MaxBytes = Ai.FinanceChatLimits.MaxStatementBytes;
    public const int MaxDocuments = 20;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private sealed class Doc(Guid id, string name, DateTimeOffset expires)
    {
        public Guid Id { get; } = id;
        public string Name { get; } = name;
        public DateTimeOffset Expires { get; set; } = expires;
        public byte[]? Pdf { get; set; }
        public List<string> Chunks { get; } = [];
        public StatementState State { get; set; }
        public string? Error { get; set; }
        public StatementInfo Info => new(Id, Name, State, Chunks.Count, Error);
    }

    private readonly ConcurrentDictionary<Guid, Doc> _docs = new();

    public StatementInfo Add(string fileName, byte[] pdf)
    {
        Sweep();
        var name = Clean(fileName);
        if (pdf.Length == 0) return new(Guid.Empty, name, StatementState.Failed, 0, "El archivo está vacío.");
        if (pdf.Length > MaxBytes) return new(Guid.Empty, name, StatementState.Failed, 0, "El archivo pesa más de 8 MB.");
        if (_docs.Count >= MaxDocuments) return new(Guid.Empty, name, StatementState.Failed, 0, "Hay demasiados estados abiertos: espera unos minutos.");

        var doc = new Doc(Guid.NewGuid(), name, clock.GetUtcNow() + Lifetime) { Pdf = pdf };
        _docs[doc.Id] = doc;
        Apply(doc, reader.Read(pdf, null));
        return doc.Info;
    }

    public StatementInfo Unlock(Guid id, string password)
    {
        Sweep();
        if (!_docs.TryGetValue(id, out var doc) || doc.Pdf is null) return new(id, "", StatementState.Failed, 0, "El estado ya no está disponible: súbelo de nuevo.");
        Apply(doc, reader.Read(doc.Pdf, password));
        return doc.Info;
    }

    public StatementInfo? Get(Guid id)
    {
        Sweep();
        return _docs.TryGetValue(id, out var doc) ? doc.Info : null;
    }

    public string? Chunk(Guid id, int number)
    {
        Sweep();
        return _docs.TryGetValue(id, out var doc) && doc.State == StatementState.Ready && number >= 1 && number <= doc.Chunks.Count ? doc.Chunks[number - 1] : null;
    }

    public void Remove(Guid id) => _docs.TryRemove(id, out _);

    private static void Apply(Doc doc, PdfReadResult read)
    {
        switch (read.State)
        {
            case PdfReadState.Ready:
                doc.Chunks.Clear();
                doc.Chunks.AddRange(Split(string.Join("\n\n", read.Pages.Select(StatementText.Mask))));
                doc.Pdf = null;                                                // la contraseña ya no hace falta y el PDF tampoco
                doc.State = doc.Chunks.Count == 0 ? StatementState.Failed : StatementState.Ready;
                doc.Error = doc.Chunks.Count == 0 ? "El PDF no tiene texto que se pueda leer (¿es una foto o un escaneo?)." : null;
                break;
            case PdfReadState.NeedsPassword:
                doc.State = StatementState.NeedsPassword;
                break;
            case PdfReadState.WrongPassword:
                doc.State = StatementState.WrongPassword;
                break;
            default:
                doc.Pdf = null;
                doc.State = StatementState.Failed;
                doc.Error = read.Error ?? "No se pudo leer el PDF.";
                break;
        }
    }

    /// <summary>Trozos de unos 6000 caracteres cortados por líneas, para que cada uno quepa en una respuesta de herramienta.</summary>
    internal static IEnumerable<string> Split(string text)
    {
        var sb = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            if (sb.Length > 0 && sb.Length + line.Length + 1 > ChunkSize) { yield return sb.ToString().Trim(); sb.Clear(); }
            sb.AppendLine(line.Length > ChunkSize ? line[..ChunkSize] : line);
        }
        if (sb.ToString().Trim().Length > 0) yield return sb.ToString().Trim();
    }

    private void Sweep()
    {
        var now = clock.GetUtcNow();
        foreach (var (id, doc) in _docs) if (doc.Expires <= now) _docs.TryRemove(id, out _);
    }

    private static string Clean(string? name)
    {
        var n = Path.GetFileName((name ?? "estado.pdf").Replace('\\', '/')).Trim();
        if (n.Length == 0) return "estado.pdf";
        return n.Length > 80 ? n[..80] : n;
    }
}
