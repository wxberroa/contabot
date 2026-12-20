using System.Text;
using System.Text.RegularExpressions;

namespace Contabot.Web.Services;

/// <summary>
/// Da formato a la respuesta del modelo sin dejar pasar HTML: primero se escapa todo y solo después se reconocen unas pocas marcas
/// (negrita, listas, títulos y párrafos). Las cifras se resaltan con tipografía tabular para poder compararlas de un vistazo.
/// </summary>
public static partial class ChatMarkup
{
    public static string ToHtml(string? text)
    {
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? list = null; // "ul" | "ol"

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            html.Append("<p>").Append(string.Join("<br>", paragraph.Select(Inline))).Append("</p>");
            paragraph.Clear();
        }
        void CloseList()
        {
            if (list is null) return;
            html.Append("</").Append(list).Append('>');
            list = null;
        }
        void Item(string kind, string content)
        {
            FlushParagraph();
            if (list != kind) { CloseList(); html.Append('<').Append(kind).Append('>'); list = kind; }
            html.Append("<li>").Append(Inline(content)).Append("</li>");
        }

        foreach (var raw in (text ?? string.Empty).Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) { FlushParagraph(); CloseList(); continue; }

            if (BulletRegex().Match(line) is { Success: true } bullet) Item("ul", bullet.Groups[1].Value);
            else if (NumberedRegex().Match(line) is { Success: true } numbered) Item("ol", numbered.Groups[1].Value);
            else if (HeadingRegex().Match(line) is { Success: true } heading)
            {
                FlushParagraph(); CloseList();
                html.Append("<h4>").Append(Inline(heading.Groups[1].Value)).Append("</h4>");
            }
            else { CloseList(); paragraph.Add(line); }
        }
        FlushParagraph();
        CloseList();
        return html.ToString();
    }

    private static string Inline(string text)
    {
        var escaped = Escape(text);
        escaped = BoldRegex().Replace(escaped, "<strong>$1</strong>");
        escaped = CodeRegex().Replace(escaped, "$1");
        return AmountRegex().Replace(escaped, "<span class=\"num\">$0</span>");
    }

    /// <summary>Solo lo que puede abrir una etiqueta o un atributo; las tildes y demás pasan tal cual.</summary>
    private static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    // Una cifra con su moneda o su %: no toca fechas (2026-12-18) ni números pegados a letras.
    [GeneratedRegex(@"(?<![\w\-.,#&])[-−]?\d(?:[\d.,]*\d)?(?:\s?(?:[A-Z]{3}\b|%|\$))?(?![\w\-])", RegexOptions.None, 250)]
    private static partial Regex AmountRegex();

    [GeneratedRegex(@"\*\*(.+?)\*\*", RegexOptions.None, 250)]
    private static partial Regex BoldRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.None, 250)]
    private static partial Regex CodeRegex();

    [GeneratedRegex(@"^[-*•]\s+(.+)$", RegexOptions.None, 250)]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"^\d{1,2}[.)]\s+(.+)$", RegexOptions.None, 250)]
    private static partial Regex NumberedRegex();

    [GeneratedRegex(@"^#{1,4}\s+(.+)$", RegexOptions.None, 250)]
    private static partial Regex HeadingRegex();
}
