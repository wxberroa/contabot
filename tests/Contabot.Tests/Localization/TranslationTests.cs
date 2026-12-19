using System.Text.RegularExpressions;
using Contabot.Web.Services;

namespace Contabot.Tests.Localization;

/// <summary>Vigila las traducciones: nada sin traducir, nada huérfano y los mismos huecos {0} en cada idioma.</summary>
public sealed partial class TranslationTests
{
    // T["texto"] y T.F("texto", …) y T.Html("<b>texto</b>", …).
    [GeneratedRegex(@"(?:\b(?:T(?:\.F\(|\.Html\(|\[)|Loc\.OfF?\(|Tr\.T\(|new DomainException\()|\bError\.(?:Validation|Conflict|NotFound|Forbidden)\()\s*""((?:[^""\\]|\\.)*)""")]
    private static partial Regex KeyPattern();

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Contabot.Web"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src");
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(SourceRoot(), "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor") || f.EndsWith(".cs"))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static string Unescape(string s) => Regex.Unescape(s);

    public static IEnumerable<object[]> Codes() =>
        Languages.All.Where(l => l.Code != Languages.Base).Select(l => new object[] { l.Code });

    [Theory, MemberData(nameof(Codes))]
    public void Every_text_in_the_views_has_a_translation(string code)
    {
        var table = Loc.TableOf(code);
        var missing = SourceFiles()
            .SelectMany(f => KeyPattern().Matches(File.ReadAllText(f)).Select(m => Unescape(m.Groups[1].Value)))
            .Distinct()
            .Where(k => !table.ContainsKey(k))
            .Order().ToList();

        Assert.True(missing.Count == 0, $"Faltan en Localization/{code}.json:\n" + string.Join("\n", missing));
    }

    [Theory, MemberData(nameof(Codes))]
    public void No_translation_is_orphaned_or_empty(string code)
    {
        var table = Loc.TableOf(code);
        var sources = string.Concat(SourceFiles().Select(File.ReadAllText));

        Assert.Empty(table.Where(kv => kv.Value.Length == 0).Select(kv => kv.Key));
        // La clave aparece tal cual en algún archivo (con las comillas escapadas).
        var orphans = table.Keys.Where(k => !sources.Contains(k.Replace("\"", "\\\""))).Order().ToList();
        Assert.True(orphans.Count == 0, $"Claves de {code}.json que ya no existen en el código:\n" + string.Join("\n", orphans));
    }

    [Theory, MemberData(nameof(Codes))]
    public void Placeholders_match_the_spanish_text(string code)
    {
        static string[] Holes(string s) => Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Order().ToArray();
        Assert.Empty(Loc.TableOf(code).Where(kv => !Holes(kv.Key).SequenceEqual(Holes(kv.Value))).Select(kv => kv.Key));
    }

    // Textos que viven en capas inferiores y la interfaz traduce al mostrarlos: T[AppRoles.Label(rol)].
    [Theory, MemberData(nameof(Codes))]
    public void Texts_coming_from_lower_layers_are_translated(string code)
    {
        var table = Loc.TableOf(code);
        var texts = Enum.GetValues<Contabot.Application.Abstractions.AppRole>()
            .SelectMany(r => new[] { Contabot.Application.Abstractions.AppRoles.Label(r), Contabot.Application.Abstractions.AppRoles.Description(r) })
            .Concat(Enum.GetValues<Contabot.Domain.Security.ApiScope>().Select(Contabot.Domain.Security.ApiScopeNames.Describe))
            .Where(t => !table.ContainsKey(t)).Distinct().Order().ToList();
        Assert.True(texts.Count == 0, $"Faltan en Localization/{code}.json:\n" + string.Join("\n", texts));
    }

    [Fact]
    public void Missing_translation_falls_back_to_spanish() =>
        Assert.Equal("Texto que no existe", Loc.Translate("Texto que no existe", "en"));

    [Fact]
    public void Translates_into_english() =>
        Assert.Equal("Accounts", Loc.Translate("Cuentas", "en"));
}
