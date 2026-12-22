using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using DomainMoney = Ims.Domain.Money;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (sales): which price columns carry a value object, said by the model. <c>PriceListItem.ListPrice</c> is a <see cref="Money"/> behind <see cref="MoneyConverter"/> on the column it always had; the two prices of
/// a sales-order line stay decimals, because the price-changed audit row prints the entered price in the scale it was entered with (<c>SalesMoneyScalePinTests</c>) and the amount is summed in SQL.
/// No database is opened: the model is only read.
/// </summary>
public class PriceListItemMoneyMappingTests
{
    private static AppDbContext Open() => SpikeContext.Production(@"Server=.;Database=NeverOpened");

    [Fact]
    public void The_list_price_is_a_money_behind_the_money_converter_on_the_same_column()
    {
        using var db = Open();

        var property = db.Model.FindEntityType(typeof(PriceListItem))!.FindProperty(nameof(PriceListItem.ListPrice))!;

        Assert.Equal(typeof(DomainMoney), property.ClrType);
        Assert.IsType<MoneyConverter>(property.GetValueConverter());
        Assert.Equal("decimal(18,2)", property.GetColumnType());
    }

    [Theory]
    [InlineData(nameof(SalesOrderLine.SellingPrice))]
    [InlineData(nameof(SalesOrderLine.SellingAmount))]
    [InlineData(nameof(SalesOrderLine.Qty))]
    [InlineData(nameof(SalesOrderLine.BaseQty))]
    public void The_columns_of_a_sales_order_line_stay_plain_decimals(string name)
    {
        using var db = Open();

        var property = db.Model.FindEntityType(typeof(SalesOrderLine))!.FindProperty(name)!;

        Assert.Equal(typeof(decimal), property.ClrType);
        Assert.Null(property.GetValueConverter());
    }
}
