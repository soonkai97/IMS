using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using DomainMoney = Ims.Domain.Money;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-20 (purchasing): which columns of a purchase-order line carry a value object, said by the model. <c>UnitPrice</c> is a <see cref="DomainMoney"/> behind <see cref="MoneyConverter"/> on the column it always had
/// (every text that shows a purchase price prints two places already, <c>PurchaseMoneyScalePinTests</c>); <c>Amount</c> and <c>BaseQty</c> are summed in SQL and <c>Qty</c> goes with them, so they stay plain decimals.
/// No database is opened: the model is only read.
/// </summary>
public class PurchaseOrderLineMoneyMappingTests
{
    private static AppDbContext Open() => SpikeContext.Production(@"Server=.;Database=NeverOpened");

    [Fact]
    public void The_unit_price_is_a_money_behind_the_money_converter_on_the_same_column()
    {
        using var db = Open();

        var property = db.Model.FindEntityType(typeof(PurchaseOrderLine))!.FindProperty(nameof(PurchaseOrderLine.UnitPrice))!;

        Assert.Equal(typeof(DomainMoney), property.ClrType);
        Assert.IsType<MoneyConverter>(property.GetValueConverter());
        Assert.Equal("decimal(18,2)", property.GetColumnType());
    }

    [Theory]
    [InlineData(nameof(PurchaseOrderLine.Amount))]
    [InlineData(nameof(PurchaseOrderLine.Qty))]
    [InlineData(nameof(PurchaseOrderLine.BaseQty))]
    public void The_summed_columns_of_a_purchase_order_line_stay_plain_decimals(string name)
    {
        using var db = Open();

        var property = db.Model.FindEntityType(typeof(PurchaseOrderLine))!.FindProperty(name)!;

        Assert.Equal(typeof(decimal), property.ClrType);
        Assert.Null(property.GetValueConverter());
    }
}
