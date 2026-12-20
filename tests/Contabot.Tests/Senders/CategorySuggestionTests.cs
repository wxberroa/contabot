using Contabot.Application.Ai;
using Contabot.Application.Queries;
using Contabot.Domain.Categories;

namespace Contabot.Tests.Senders;

public class CategorySuggestionTests
{
    private static readonly IReadOnlyList<CategoryDto> Categories =
    [
        new(CategoryId.New(), "Alimentación", null),
        new(CategoryId.New(), "Transporte", null),
    ];

    [Fact]
    public void Reads_the_json_even_inside_text_or_fences_and_ignores_accents_and_case()
    {
        var reply = "Claro:\n```json\n[{\"n\":1,\"categoria\":\"alimentacion\"},{\"n\":\"3\",\"categoria\":\"TRANSPORTE\"}]\n```";
        var result = CategorySuggestionParser.Parse(reply, Categories, 3);

        Assert.Equal("Alimentación", result[1].Name);
        Assert.Equal("Transporte", result[3].Name);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Drops_made_up_categories_and_numbers_out_of_range()
    {
        var reply = "[{\"n\":1,\"categoria\":\"Viajes\"},{\"n\":9,\"categoria\":\"Transporte\"},{\"n\":0,\"categoria\":\"Transporte\"},{\"n\":2}]";
        Assert.Empty(CategorySuggestionParser.Parse(reply, Categories, 3));
    }

    [Theory]
    [InlineData("no sé")]
    [InlineData("[{\"n\":1,")]
    [InlineData("{\"n\":1}")]
    [InlineData("")]
    public void Garbage_gives_no_suggestions_instead_of_failing(string reply) =>
        Assert.Empty(CategorySuggestionParser.Parse(reply, Categories, 3));
}
