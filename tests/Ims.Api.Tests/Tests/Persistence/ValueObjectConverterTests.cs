using Ims.Domain;
using Ims.Infrastructure.Persistence;
using DomainMoney = Ims.Domain.Money;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-19 and DDD-20: the converters of the value objects that production columns store (DDD-18's ADR, section 1; <c>ConversionFactorConverter</c> and <c>MoneyConverter</c> so far). A converter moves the value object to and from the column's decimal and changes nothing else: not the value, not the scale
/// (the row audit prints the scale), and it never refuses what the column holds (a read must not throw where the decimal loaded).
/// </summary>
public class ValueObjectConverterTests
{
    private readonly ConversionFactorConverter _factor = new();
    private readonly MoneyConverter _money = new();

    [Theory]
    [InlineData("12")]
    [InlineData("12.5")]
    [InlineData("12.50")]
    [InlineData("0.000001")]
    [InlineData("12.123457")]
    public void A_conversion_factor_goes_to_the_column_and_back_with_the_same_value_and_the_same_scale(string text)
    {
        var factor = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        var toColumn = (decimal)_factor.ConvertToProvider(ConversionFactor.Of(factor))!;
        var back = (ConversionFactor)_factor.ConvertFromProvider(toColumn)!;

        Assert.Equal(text, toColumn.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(ConversionFactor.Of(factor), back);
        Assert.Equal(text, back.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_factor_the_column_holds_as_zero_loads_with_its_scale_instead_of_throwing()
    {
        // 0.0000004 is above zero when it is entered and 0.000000 in decimal(18,6): today the product loads with that decimal (its text is 0.000000, which the audit and the JSON print) and refuses to CONVERT
        // with it (ConversionFactorInvalid), and so it does now. Equality ignores the scale of a decimal, so the text is what is compared.
        var back = (ConversionFactor)_factor.ConvertFromProvider(0.000000m)!;

        Assert.Equal(default, back);
        Assert.Equal("0.000000", back.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(Messages.ConversionFactorInvalid, Assert.Throws<DomainException>(() => Quantity.Converted(1m, back.Value)).Message);
    }

    [Theory]
    [InlineData("12", "12.00")]
    [InlineData("12.5", "12.50")]
    [InlineData("12.50", "12.50")]
    [InlineData("0.01", "0.01")]
    [InlineData("999999999.99", "999999999.99")]
    public void A_money_goes_to_the_column_with_two_places_and_comes_back_as_the_same_value(string text, string column)
    {
        var price = DomainMoney.Rounded(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture));

        var toColumn = (decimal)_money.ConvertToProvider(price)!;
        var back = (DomainMoney)_money.ConvertFromProvider(toColumn)!;

        Assert.Equal(column, toColumn.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(price, back);
        Assert.Equal(column, back.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("12.345", "12.35")]      // half away from zero, as SQL Server converts into decimal(18,2)
    [InlineData("-0.005", "-0.01")]
    [InlineData("0", "0.00")]            // a column that holds zero (the CHECK on a price refuses it, a hand-written row may not) loads
    [InlineData("-1.5", "-1.50")]        // and so does a negative one: a read never throws where the decimal loaded
    [InlineData("99999999999999.99", "99999999999999.99")]
    public void A_column_value_loads_as_a_money_rounded_to_a_cent_and_never_throws(string stored, string text)
    {
        var back = (DomainMoney)_money.ConvertFromProvider(decimal.Parse(stored, System.Globalization.CultureInfo.InvariantCulture))!;

        Assert.Equal(text, back.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
