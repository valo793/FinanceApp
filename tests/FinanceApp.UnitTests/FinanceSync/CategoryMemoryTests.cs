using FinanceApp.Infrastructure.FinanceSync;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.FinanceSync;

public sealed class CategoryMemoryTests
{
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Market = Guid.NewGuid();
    private static readonly Guid Tax = Guid.NewGuid();
    private static readonly Guid Games = Guid.NewGuid();

    [Theory]
    [InlineData("PADARIA  Exemplo")]
    [InlineData("Padaria Exemplo-0018")]
    [InlineData("Padaria Exemplo 77")]
    public void The_same_place_keeps_its_category(string text) =>
        new CategoryMemory([("Padaria Exemplo", Food)]).For(text).Should().Be(Food);

    [Fact]
    public void The_newest_choice_wins() =>
        new CategoryMemory([("Loja Exemplo", Market), ("Loja Exemplo", Food)]).For("loja exemplo").Should().Be(Market);

    [Fact]
    public void The_tax_of_a_purchase_is_not_the_purchase()
    {
        var memory = new CategoryMemory([("IOF de \"Jogos Exemplo\"", Tax), ("Jogos Exemplo", Games)]);
        memory.For("IOF de \"Outra Loja\"").Should().Be(Tax);
        memory.For("Jogos Exemplo").Should().Be(Games);
    }

    [Fact]
    public void A_first_word_counts_only_when_two_places_agree()
    {
        new CategoryMemory([("Posto Alfa", Food)]).For("Posto Gama").Should().BeNull();
        new CategoryMemory([("Posto Alfa", Food), ("Posto Beta", Food)]).For("Posto Gama").Should().Be(Food);
        new CategoryMemory([("Posto Alfa", Food), ("Posto Beta", Market)]).For("Posto Gama").Should().BeNull();
    }

    [Fact]
    public void An_unknown_place_stays_without_a_category() =>
        new CategoryMemory([("Padaria Exemplo", Food)]).For("Livraria Exemplo").Should().BeNull();
}
