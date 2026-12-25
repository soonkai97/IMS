using System.Globalization;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Purchasing;

/// <summary>
/// DDD-20 (purchasing): the price of a purchase-order line is a <see cref="Money"/>. It has two places whatever scale the buyer typed (12, 12.5 and 12.50 are one price) and 0.00 is a draft price, and the order of the
/// refusals of <see cref="PurchaseOrderLine.Create"/> is the one it had with a <c>decimal</c> (quantity, then a negative price, then a price above the limit, then a fraction of a cent, then the unit): the value
/// object is built after the checks that come first, so a price the request carries with three decimals is still refused, never rounded. The amount stays a <c>decimal</c> (SQL sums it).
/// </summary>
public class PurchaseOrderLineMoneyTests
{
    private static PurchaseOrderLine Line(decimal qty, decimal price, int? uom = null) =>
        PurchaseOrderLine.Create(NewProduct(cartonFactor: 12m), qty, uom, price, null);

    [Theory]
    [InlineData("12", "12.00")]
    [InlineData("12.5", "12.50")]
    [InlineData("12.50", "12.50")]
    [InlineData("0.01", "0.01")]
    [InlineData("0", "0.00")]
    public void The_price_is_a_money_with_two_places_whatever_scale_it_was_entered_with(string entered, string text)
    {
        var line = Line(1m, decimal.Parse(entered, CultureInfo.InvariantCulture));

        Assert.Equal(Money.Rounded(decimal.Parse(entered, CultureInfo.InvariantCulture)), line.UnitPrice);
        Assert.Equal(text, line.UnitPrice.Value.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_largest_price_the_limit_allows_is_kept()
    {
        Assert.Equal(Limits.MaxUnitCost, Line(1m, Limits.MaxUnitCost).UnitPrice.Value);
    }

    [Theory]
    [InlineData("-1.234", Messages.PriceNegative)]            // negative and a fraction of a cent: said before the fraction
    [InlineData("-0.001", Messages.PriceNegative)]
    [InlineData("0.001", Messages.PriceTooPrecise)]           // not below zero, a fraction of a cent: refused, not rounded to 0.00 and accepted
    [InlineData("12.505", Messages.PriceTooPrecise)]
    public void A_price_that_is_negative_or_has_a_fraction_of_a_cent_is_refused_with_the_same_sentence_as_before(string entered, string sentence)
    {
        Assert.Equal(sentence, Assert.Throws<DomainException>(() => Line(1m, decimal.Parse(entered, CultureInfo.InvariantCulture))).Message);
    }

    [Fact]
    public void A_price_above_the_limit_is_too_large_even_when_it_also_has_a_fraction_of_a_cent()
    {
        Assert.Equal(Messages.PriceTooLarge, Assert.Throws<DomainException>(() => Line(1m, Limits.MaxUnitCost + 0.001m)).Message);
    }

    [Fact]
    public void The_quantity_is_judged_before_the_price_and_the_price_before_the_unit()
    {
        Assert.Equal(Messages.QtyPositive, Assert.Throws<DomainException>(() => Line(0m, -1.234m)).Message);
        Assert.Equal(Messages.PriceTooPrecise, Assert.Throws<DomainException>(() => Line(1m, 1.005m, uom: 99)).Message);
    }

    [Fact]
    public void The_amount_stays_a_decimal_rounded_from_the_entered_numbers_not_from_the_price_object()
    {
        var line = Line(0.5m, 0.01m);

        Assert.Equal(0.01m, line.Amount);
        Assert.IsType<decimal>(line.Amount);
    }
}
