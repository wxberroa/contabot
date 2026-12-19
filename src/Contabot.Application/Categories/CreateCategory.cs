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
            if (await categories.ExistsAsync(c.Name.Trim(), ct))
                return Error.Conflict("Ya existe la categoría «{0}».", c.Name.Trim());

            var category = Category.Create(c.Name, c.Color);
            categories.Add(category);
            await uow.SaveChangesAsync(ct);
            return category.Id;
        });
}
