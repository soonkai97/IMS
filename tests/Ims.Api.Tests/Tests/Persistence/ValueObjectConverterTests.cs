using Ims.Domain;
using Ims.Infrastructure.Persistence;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-19: the converters of the value objects that production columns store (DDD-18's ADR, section 1; <c>ConversionFactorConverter</c> so far). A converter moves the value object to and from the column's decimal and changes nothing else: not the value, not the scale
/// (the row audit prints the scale), and it never refuses what the column holds (a read must not throw where the decimal loaded).
/// </summary>
public class ValueObjectConverterTests
{
    private readonly ConversionFactorConverter _factor = new();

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
    public void A_factor_the_column_holds_as_zero_loads_as_the_default_factor_instead_of_throwing()
    {
        // 0.0000004 is above zero when it is entered and 0.000000 in decimal(18,6): today the product loads with a zero factor and refuses to CONVERT with it (ConversionFactorInvalid), and so it does now.
        var back = (ConversionFactor)_factor.ConvertFromProvider(0.000000m)!;

        Assert.Equal(default, back);
        Assert.Equal(Messages.ConversionFactorInvalid, Assert.Throws<DomainException>(() => Quantity.Converted(1m, back.Value)).Message);
    }
}
