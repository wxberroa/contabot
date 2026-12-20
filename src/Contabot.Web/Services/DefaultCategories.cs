using Contabot.Application.Abstractions;
using Contabot.Application.Categories;

namespace Contabot.Web.Services;

/// <summary>
/// Categorías iniciales del hogar. Se crean al terminar (u omitir) la bienvenida, no al arrancar, para que nazcan ya en el idioma
/// que la persona eligió. Si el hogar ya tiene categorías no se toca nada.
/// </summary>
public static class DefaultCategories
{
    public static IReadOnlyList<DefaultCategory> For(Loc T) =>
    [
        new(T["Alimentación"], "#43A047"), new(T["Vivienda"], "#5E35B1"), new(T["Transporte"], "#1E88E5"),
        new(T["Ocio"], "#E53935"), new(T["Salud"], "#00ACC1"), new(T["Suscripciones"], "#FB8C00"),
        new(T["Ropa"], "#D81B60"), new(T["Educación"], "#6D4C41"), new(T["Intereses y comisiones"], "#757575"),
        new(T["Otros"], "#9E9E9E"),
    ];

    public static Task<Result<int>> SeedAsync(ICommandHandler<SeedDefaultCategoriesCommand, int> seed, Loc T) =>
        seed.HandleAsync(new SeedDefaultCategoriesCommand(For(T)));
}
