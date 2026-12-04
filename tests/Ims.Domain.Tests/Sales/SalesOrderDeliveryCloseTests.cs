using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Sales;

/// <summary>
/// DDD-17: the order decides for itself that a delivery takes out its last quantity and closes (plan D7), from facts the caller reads under the order's lock: what the Posted deliveries already took out per line and
/// what this delivery takes. Before, the link service computed "fully delivered" and then told the order to close; now the decision and the event that records it are the aggregate's. The arithmetic of
/// "remaining" stays in <see cref="SalesOrderQuantities"/> (PL3.7); this class proves the aggregate calls it and raises <see cref="SalesOrderClosed"/> exactly when the order is done.
/// </summary>
public class SalesOrderDeliveryCloseTests
{
    private const int Poster = 21;
    private const string Delivery = "DLV-WH1-2601-0007";

    /// <summary>An Approved order of the given line quantities (line numbers 1 to n), with the events of its creation cleared.</summary>
    private static SalesOrder Approved(params decimal[] ordered)
    {
        var order = SalesOrder.Create(NewWarehouse(), NewCustomer(), null, 11, Now);
        order.AssignNumber("SO-WH1-2601-0001");
        order.ReplaceLines(ordered.Select((qty, i) => SalesOrderLine.Create(NewProduct(i + 1, $"SKU-{i + 1}"), qty, null, 5m, null)));
        order.Submit(11, requiresApproval: false, isLarge: false, Now);
        order.ClearDomainEvents();
        return order;
    }

    private static Dictionary<int, DeliveredQuantity> Done(params (int LineNo, decimal Qty)[] delivered) =>
        delivered.ToDictionary(d => d.LineNo, d => new DeliveredQuantity(d.Qty, d.Qty));

    private static DeliveryQuantity[] This(params (int LineNo, decimal Qty)[] lines) => lines.Select(l => new DeliveryQuantity(l.LineNo, l.Qty, l.Qty)).ToArray();

    [Fact]
    public void A_delivery_that_takes_out_the_last_quantity_closes_the_order_as_delivered_and_raises_Closed_with_the_delivery()
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyDelivered(Done((1, 6m)), This((1, 4m)), Poster, Delivery, Now);

        Assert.True(closed);
        Assert.Equal((SalesOrderStatus.Closed, SalesOrderCloseKind.Delivered, (int?)Poster, (DateTime?)Now, (string?)null), (order.Status, order.CloseKind, order.ClosedBy, order.ClosedAt, order.CloseReason));
        var raised = Assert.IsType<SalesOrderClosed>(Assert.Single(order.DomainEvents));
        Assert.Equal(new SalesOrderClosed("SO-WH1-2601-0001", SalesOrderStatus.Approved, SalesOrderStatus.Closed, SalesOrderCloseKind.Delivered, null, Delivery), raised);
    }

    [Fact]
    public void A_delivery_that_leaves_something_to_deliver_closes_nothing_and_raises_nothing()
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyDelivered(Done((1, 6m)), This((1, 3m)), Poster, Delivery, Now);

        Assert.False(closed);
        Assert.Equal((SalesOrderStatus.Approved, (SalesOrderCloseKind?)null), (order.Status, order.CloseKind));
        Assert.Empty(order.DomainEvents);
    }

    [Fact]
    public void Every_line_must_be_done_so_a_delivery_of_one_line_of_two_does_not_close_the_order()
    {
        var order = Approved(10m, 4m);

        Assert.False(order.CloseIfFullyDelivered(Done((2, 1m)), This((1, 10m)), Poster, Delivery, Now));
        Assert.Empty(order.DomainEvents);
        Assert.True(order.CloseIfFullyDelivered(Done((2, 4m)), This((1, 10m)), Poster, Delivery, Now));
        Assert.Single(order.DomainEvents);
    }

    [Fact]
    public void Lines_of_the_delivery_that_name_the_same_order_line_are_added_up()
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyDelivered(Done(), This((1, 6m), (1, 4m)), Poster, Delivery, Now);

        Assert.True(closed);
        Assert.Equal(SalesOrderStatus.Closed, order.Status);
    }

    [Fact]
    public void Delivering_more_than_ordered_still_counts_as_done_because_the_remainder_never_goes_below_zero()
    {
        var order = Approved(10m);

        Assert.True(order.CloseIfFullyDelivered(Done((1, 12m)), This(), Poster, Delivery, Now));
    }

    [Theory]
    [InlineData(SalesOrderStatus.Closed)]
    [InlineData(SalesOrderStatus.Cancelled)]
    public void An_order_that_is_not_Approved_refuses_the_close_even_when_everything_is_delivered_and_stays_as_it_was(SalesOrderStatus status)
    {
        var order = Approved(10m);
        if (status == SalesOrderStatus.Closed) order.CloseShort("customer took less", Poster, Now);
        else order.Cancel("customer withdrew the order");
        order.ClearDomainEvents();

        var refusal = Assert.Throws<DomainException>(() => order.CloseIfFullyDelivered(Done((1, 10m)), This(), Poster, Delivery, Now));

        Assert.Equal(Messages.SalesOrderCannotClose(status), refusal.Message);
        Assert.Empty(order.DomainEvents);
    }

    [Fact]
    public void The_over_delivery_check_is_the_policys_asked_through_the_order()
    {
        var order = Approved(10m, 4m);
        var done = Done((1, 6m));
        var lines = This((1, 5m), (2, 4m));

        var over = order.OverDeliveries(done, lines);

        Assert.Equal(SalesOrderQuantities.OverDeliveries(order.Lines, done, lines), over);
        Assert.Equal(new OverDelivery(1, Ordered: 10m, Delivered: 6m, Remaining: 4m, Requested: 5m), Assert.Single(over));
    }
}
