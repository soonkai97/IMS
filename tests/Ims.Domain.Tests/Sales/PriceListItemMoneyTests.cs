using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Sales;

/// <summary>
/// DDD-20 (sales): the price of a price-list item is a <see cref="Money"/>. It has two places whatever scale the seller typed (12, 12.5 and 12.50 are one price), the order of the refusals of
/// <see cref="PriceListItem.Create"/> is the one it had with a <c>decimal</c> (zero or less, then too large, then a fraction of a cent: the value object is built only after the checks, so a price
/// the request carries with three decimals is still refused, never rounded), and saving the same price at another scale reprices nothing.
/// </summary>
public class PriceListItemMoneyTests
{
    private static PriceListItem Item(int productId, decimal price) =>
        PriceListItem.Create(NewProduct(id: productId, sku: $"SKU-{productId}", cartonFactor: 12m), null, price);

    [Theory]
    [InlineData("12", "12.00")]
    [InlineData("12.5", "12.50")]
    [InlineData("12.50", "12.50")]
    [InlineData("0.01", "0.01")]
    public void The_price_is_a_money_with_two_places_whatever_scale_it_was_entered_with(string entered, string text)
    {
        var item = Item(1, decimal.Parse(entered, CultureInfo.InvariantCulture));

        Assert.Equal(Money.Rounded(decimal.Parse(entered, CultureInfo.InvariantCulture)), item.ListPrice);
        Assert.Equal(text, item.ListPrice.Value.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_largest_price_the_limit_allows_is_kept()
    {
        Assert.Equal(Limits.MaxUnitCost, Item(1, Limits.MaxUnitCost).ListPrice.Value);
    }

    [Theory]
    [InlineData("0", Messages.PriceListItemPricePositive)]
    [InlineData("-1", Messages.PriceListItemPricePositive)]
    [InlineData("-1.234", Messages.PriceListItemPricePositive)]   // not above zero: said before the fraction of a cent
    [InlineData("0.001", Messages.PriceTooPrecise)]               // above zero, a fraction of a cent: refused, not rounded to 0.00
    [InlineData("12.505", Messages.PriceTooPrecise)]
    public void A_price_that_is_not_a_whole_number_of_cents_above_zero_is_refused_with_the_same_sentence_as_before(string entered, string sentence)
    {
        Assert.Equal(sentence, Assert.Throws<DomainException>(() => Item(1, decimal.Parse(entered, CultureInfo.InvariantCulture))).Message);
    }

    [Fact]
    public void A_price_above_the_limit_is_too_large_even_when_it_also_has_a_fraction_of_a_cent()
    {
        Assert.Equal(Messages.PriceTooLarge, Assert.Throws<DomainException>(() => Item(1, Limits.MaxUnitCost + 0.001m)).Message);
        Assert.Equal(Messages.PriceTooLarge, Assert.Throws<DomainException>(() => Item(1, Limits.MaxUnitCost + 1m)).Message);
    }

    [Fact]
    public void The_same_price_saved_at_another_scale_is_the_same_price_and_changes_nothing()
    {
        var list = PriceList.Create("x", false, null);
        list.ReplaceItems([Item(1, 12.5m), Item(2, 3m)]);
        var kept = list.Items[0];
        list.ClearDomainEvents();

        list.ReplaceItems([Item(1, 12.50m), Item(2, 3.00m)]);

        Assert.Same(kept, list.Items[0]);
        Assert.Equal(Money.Rounded(12.5m), kept.ListPrice);
        Assert.Empty(Assert.Single(list.DomainEvents.OfType<PriceListUpdated>()).Changes);
    }

    [Fact]
    public void A_kept_item_takes_the_new_price_and_the_event_has_the_old_one()
    {
        var list = PriceList.Create("x", false, null);
        list.ReplaceItems([Item(1, 12.5m)]);
        var kept = list.Items[0];
        list.ClearDomainEvents();

        list.ReplaceItems([Item(1, 13m)]);

        Assert.Equal(Money.Rounded(13m), kept.ListPrice);
        var change = Assert.Single(Assert.Single(list.DomainEvents.OfType<PriceListUpdated>()).Changes);
        Assert.Equal(new PriceChange(PriceChangeKind.Repriced, 1, PcsId, Money.Rounded(12.5m), Money.Rounded(13m)), change);
    }
}
