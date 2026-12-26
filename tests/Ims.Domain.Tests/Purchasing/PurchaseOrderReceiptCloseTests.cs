using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Purchasing;

/// <summary>
/// DDD-17: the twin of <c>SalesOrderDeliveryCloseTests</c>. The order decides that a receipt brings in its last quantity and closes (plan D5), from facts the caller reads under the order's lock. The comparison is in
/// the ORDER LINE'S OWN unit (<see cref="PurchaseOrderQuantities"/>); the aggregate raises <see cref="PurchaseOrderClosed"/> exactly when the order is done.
/// </summary>
public class PurchaseOrderReceiptCloseTests
{
    private const int Poster = 21;
    private const string Receipt = "RCV-WH1-2601-0007";

    private static PurchaseOrder Approved(params decimal[] ordered)
    {
        var order = PurchaseOrder.Create(NewWarehouse(), NewSupplier(), null, 11, Now);
        order.AssignNumber("PO-WH1-2601-0001");
        order.ReplaceLines(ordered.Select((qty, i) => PurchaseOrderLine.Create(NewProduct(i + 1, $"SKU-{i + 1}"), qty, null, 2m, null)));
        order.Submit(11, requiresApproval: false, isLarge: false, Now);
        order.ClearDomainEvents();
        return order;
    }

    private static Dictionary<int, ReceivedQuantity> Done(params (int LineNo, decimal Qty)[] received) =>
        received.ToDictionary(r => r.LineNo, r => new ReceivedQuantity(r.Qty, r.Qty));

    private static ReceiptQuantity[] This(params (int LineNo, decimal Qty)[] lines) => lines.Select(l => new ReceiptQuantity(l.LineNo, l.Qty, l.Qty)).ToArray();

    [Fact]
    public void A_receipt_that_brings_in_the_last_quantity_closes_the_order_as_received_and_raises_Closed_with_the_receipt()
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyReceived(Done((1, 6m)), This((1, 4m)), Poster, Receipt, Now);

        Assert.True(closed);
        Assert.Equal((PurchaseOrderStatus.Closed, PurchaseOrderCloseKind.Received, (int?)Poster, (DateTime?)Now, (string?)null), (order.Status, order.CloseKind, order.ClosedBy, order.ClosedAt, order.CloseReason));
        var raised = Assert.IsType<PurchaseOrderClosed>(Assert.Single(order.DomainEvents));
        Assert.Equal(new PurchaseOrderClosed("PO-WH1-2601-0001", PurchaseOrderStatus.Approved, PurchaseOrderStatus.Closed, PurchaseOrderCloseKind.Received, null, Receipt), raised);
    }

    [Fact]
    public void A_receipt_that_leaves_something_to_come_closes_nothing_and_raises_nothing()
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyReceived(Done((1, 6m)), This((1, 3m)), Poster, Receipt, Now);

        Assert.False(closed);
        Assert.Equal((PurchaseOrderStatus.Approved, (PurchaseOrderCloseKind?)null), (order.Status, order.CloseKind));
        Assert.Empty(order.DomainEvents);
    }

    [Fact]
    public void Every_line_must_be_done_and_lines_of_the_receipt_that_name_the_same_order_line_are_added_up()
    {
        var order = Approved(10m, 4m);

        Assert.False(order.CloseIfFullyReceived(Done((2, 1m)), This((1, 6m), (1, 4m)), Poster, Receipt, Now));
        Assert.True(order.CloseIfFullyReceived(Done((2, 4m)), This((1, 6m), (1, 4m)), Poster, Receipt, Now));
        Assert.Equal(PurchaseOrderStatus.Closed, order.Status);
    }

    [Theory]
    [InlineData("10", "9.9999", true)]   // all received, a rounding step short in base units
    [InlineData("9.5", "10", false)]     // half a unit to come, whatever the base figure says
    public void The_remainder_is_measured_in_the_unit_of_the_line_not_in_base_units(string qty, string baseQty, bool done)
    {
        var order = Approved(10m);

        var closed = order.CloseIfFullyReceived(new Dictionary<int, ReceivedQuantity> { [1] = new(decimal.Parse(qty), decimal.Parse(baseQty)) }, [], Poster, Receipt, Now);

        Assert.Equal(done, closed);
    }

    [Theory]
    [InlineData(PurchaseOrderStatus.Closed)]
    [InlineData(PurchaseOrderStatus.Cancelled)]
    public void An_order_that_is_not_Approved_refuses_the_close_even_when_everything_is_received_and_stays_as_it_was(PurchaseOrderStatus status)
    {
        var order = Approved(10m);
        if (status == PurchaseOrderStatus.Closed) order.CloseShort("supplier ships no more", Poster, Now);
        else order.Cancel("supplier withdrew the offer");
        order.ClearDomainEvents();

        var refusal = Assert.Throws<DomainException>(() => order.CloseIfFullyReceived(Done((1, 10m)), [], Poster, Receipt, Now));

        Assert.Equal(Messages.PurchaseOrderCannotClose(status), refusal.Message);
        Assert.Empty(order.DomainEvents);
    }

    [Fact]
    public void The_over_receipt_check_is_the_policys_asked_through_the_order()
    {
        var order = Approved(10m);
        var done = Done((1, 6m));
        var lines = This((1, 5m));

        var over = order.OverReceipts(done, lines);

        Assert.Equal(PurchaseOrderQuantities.OverReceipts(order.Lines, done, lines), over);
        Assert.Equal(new OverReceipt(1, Ordered: 10m, Received: 6m, Remaining: 4m, Requested: 5m), Assert.Single(over));
    }
}
