using System.Globalization;
using System.Text;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Categories;

public readonly record struct CategoryRuleId(Guid Value)
{
    public static CategoryRuleId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// «Si el comercio o la descripción contiene <see cref="Pattern"/>, la categoría es X». Se aplica a los movimientos nuevos
/// (a mano, desde la API, desde la app o al importar) que llegan sin categoría. Se compara sin mayúsculas ni tildes.
/// </summary>
public sealed class CategoryRule : AggregateRoot<CategoryRuleId>
{
    public const int MinPatternLength = 3;
    public const int MaxPatternLength = 80;

    /// <summary>Texto a buscar, ya normalizado (minúsculas, sin tildes, espacios simples).</summary>
    public string Pattern { get; private set; } = string.Empty;
    public CategoryId CategoryId { get; private set; }

    private CategoryRule() { }

    public static CategoryRule Create(string? pattern, CategoryId categoryId)
    {
        var rule = new CategoryRule { Id = CategoryRuleId.New() };
        rule.Change(pattern, categoryId);
        return rule;
    }

    public void Change(string? pattern, CategoryId categoryId)
    {
        var normalized = Normalize(pattern);
        if (normalized.Length < MinPatternLength)
            throw new DomainException("El texto de la regla necesita al menos {0} letras: con menos coincidiría con casi todo.", MinPatternLength);
        if (normalized.Length > MaxPatternLength)
            throw new DomainException("El texto de la regla admite como máximo {0} caracteres.", MaxPatternLength);
        Pattern = normalized;
        CategoryId = categoryId;
    }

    public bool Matches(string? text) => Normalize(text).Contains(Pattern, StringComparison.Ordinal);

    /// <summary>Minúsculas, sin tildes y con los espacios colapsados: «  Supermercado  Nacional » → «supermercado nacional».</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastSpace = false;
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var space = char.IsWhiteSpace(ch);
            if (space && lastSpace) continue;
            sb.Append(space ? ' ' : ch);
            lastSpace = space;
        }
        return sb.ToString();
    }
}

public interface ICategoryRuleRepository
{
    Task<CategoryRule?> GetAsync(CategoryRuleId id, CancellationToken ct = default);
    Task<CategoryRule?> FindByPatternAsync(string normalizedPattern, CancellationToken ct = default);
    Task<IReadOnlyList<CategoryRule>> ListAsync(CancellationToken ct = default);
    void Add(CategoryRule rule);
    void Remove(CategoryRule rule);
}
