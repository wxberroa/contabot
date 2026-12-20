using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Categories;

namespace Contabot.Application.Categories;

public sealed record CreateCategoryCommand(string Name, string? Color = null);

internal sealed class CreateCategoryHandler(ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<CreateCategoryCommand, CategoryId>
{
    public Task<Result<CategoryId>> HandleAsync(CreateCategoryCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<CategoryId>(async () =>
        {
            if (await categories.FindByNameAsync(c.Name, ct) is not null)
                return Error.Conflict("Ya existe la categoría «{0}».", c.Name.Trim());

            var category = Category.Create(c.Name, c.Color);
            categories.Add(category);
            await uow.SaveChangesAsync(ct);
            return category.Id;
        });
}

public sealed record UpdateCategoryCommand(CategoryId Id, string Name, string? Color);

/// <summary>Borra la categoría: sus movimientos quedan «sin categoría» y se van sus presupuestos y reglas.</summary>
public sealed record DeleteCategoryCommand(CategoryId Id);

public sealed record DefaultCategory(string Name, string Color);

/// <summary>
/// Crea las categorías iniciales (con los nombres ya en el idioma de la persona) si el hogar aún no tiene ninguna.
/// Devuelve cuántas creó; si ya había categorías no toca nada.
/// </summary>
public sealed record SeedDefaultCategoriesCommand(IReadOnlyList<DefaultCategory> Categories);

internal sealed class UpdateCategoryHandler(ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<UpdateCategoryCommand, CategoryId>
{
    public Task<Result<CategoryId>> HandleAsync(UpdateCategoryCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<CategoryId>(async () =>
        {
            if (await categories.GetAsync(c.Id, ct) is not { } category) return Error.NotFound("La categoría no existe.");
            if (await categories.FindByNameAsync(c.Name, ct) is { } other && other.Id != c.Id)
                return Error.Conflict("Ya existe la categoría «{0}».", c.Name.Trim());

            category.Rename(c.Name);
            category.Recolor(c.Color);
            await uow.SaveChangesAsync(ct);
            return c.Id;
        });
}

internal sealed class DeleteCategoryHandler(ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<DeleteCategoryCommand, CategoryId>
{
    public async Task<Result<CategoryId>> HandleAsync(DeleteCategoryCommand c, CancellationToken ct = default)
    {
        if (await categories.GetAsync(c.Id, ct) is not { } category) return Error.NotFound("La categoría no existe.");
        categories.Remove(category);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class SeedDefaultCategoriesHandler(ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<SeedDefaultCategoriesCommand, int>
{
    public Task<Result<int>> HandleAsync(SeedDefaultCategoriesCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (await categories.AnyAsync(ct)) return 0;
            var created = 0;
            foreach (var d in c.Categories)
            {
                if (await categories.FindByNameAsync(d.Name, ct) is not null) continue;
                categories.Add(Category.Create(d.Name, d.Color));
                created++;
            }
            await uow.SaveChangesAsync(ct);
            return created;
        });
}
