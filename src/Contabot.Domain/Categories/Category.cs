using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Categories;

public readonly record struct CategoryId(Guid Value)
{
    public static CategoryId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

public sealed class Category : AggregateRoot<CategoryId>
{
    public string Name { get; private set; } = string.Empty;

    /// <summary>Color hexadecimal (#RRGGBB) para gráficos y etiquetas.</summary>
    public string? Color { get; private set; }

    private Category() { }

    public static Category Create(string name, string? color = null)
    {
        var category = new Category { Id = CategoryId.New() };
        category.Rename(name);
        category.Recolor(color);
        return category;
    }

    public const int MaxNameLength = 60;

    /// <summary>Color <c>#RRGGBB</c>; vacío = sin color propio.</summary>
    public void Recolor(string? color)
    {
        var clean = string.IsNullOrWhiteSpace(color) ? null : color.Trim();
        if (clean is not null && !System.Text.RegularExpressions.Regex.IsMatch(clean, "^#[0-9A-Fa-f]{6}$"))
            throw new DomainException("El color debe tener el formato #RRGGBB.");
        Color = clean;
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("La categoría necesita un nombre.");
        if (name.Trim().Length > MaxNameLength) throw new DomainException("El nombre de la categoría es demasiado largo.");
        Name = name.Trim();
    }
}

public interface ICategoryRepository
{
    Task<Category?> GetAsync(CategoryId id, CancellationToken ct = default);
    Task<bool> ExistsAsync(string name, CancellationToken ct = default);
    /// <summary>Por nombre, sin distinguir mayúsculas.</summary>
    Task<Category?> FindByNameAsync(string name, CancellationToken ct = default);
    Task<bool> AnyAsync(CancellationToken ct = default);
    void Add(Category category);
    void Remove(Category category);
}
