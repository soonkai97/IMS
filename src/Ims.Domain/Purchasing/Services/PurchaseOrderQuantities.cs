namespace Ims.Domain;

/// <summary>
/// The arithmetic of receiving against a purchase order, in one place (plan D4). Received quantity is COMPUTED, never stored: the sum over the Posted receipts linked to the order, per
/// order line number (never per product: one product may be on several lines). A Draft, Submitted, Approved, Cancelled or Reversed receipt counts as nothing, so a reversal frees its
/// quantity without any code. The check is made in the ORDER LINE'S OWN UNIT, as for a sales order (<see cref="SalesOrderQuantities"/>): a receipt line must use that unit, so its quantity is exact, while a base
/// quantity is a rounded product (a factor of 0.333333 turns three receipts of 1 into 0.9999 against an order of 1.0000). The base quantities are booked and shown, never compared.
/// </summary>
public static class PurchaseOrderQuantities
{
    /// <summary>What is left of an ordered quantity: never below zero (a receipt posted before the check existed, or an order line reduced, cannot make it negative).</summary>
    public static decimal Remaining(decimal ordered, decimal received) => Math.Max(ordered - received, 0m);

    /// <summary>What is left of an order line in its own unit: the measure of every decision.</summary>
    public static decimal RemainingQty(PurchaseOrderLine line, ReceivedQuantity received) => Remaining(line.Qty, received.Qty);

    /// <summary>
    /// The order lines a receipt asks too much of. Lines of the receipt that name the same order line are added up first, so splitting a quantity over two lines does not get past the check.
    /// A line number the order does not have is not judged here (the caller refuses it with its own sentence). Nothing is stored or locked: the check at posting is the authoritative one (PL2.5).
    /// </summary>
    public static IReadOnlyList<OverReceipt> OverReceipts(IReadOnlyList<PurchaseOrderLine> orderLines, IReadOnlyDictionary<int, ReceivedQuantity> received,
        IEnumerable<ReceiptQuantity> receiptLines)
    {
        var over = new List<OverReceipt>();
        foreach (var group in receiptLines.GroupBy(l => l.LineNo).OrderBy(g => g.Key))
        {
            var line = orderLines.FirstOrDefault(l => l.LineNo == group.Key);
            if (line is null) continue;
            var already = received.GetValueOrDefault(line.LineNo);
            if (group.Sum(l => l.Qty) <= RemainingQty(line, already)) continue;
            over.Add(new OverReceipt(line.LineNo, line.Qty, already.Qty, RemainingQty(line, already), group.Sum(l => l.Qty)));
        }
        return over;
    }

    /// <summary>True when nothing is left to receive on any line once what the Posted receipts brought in AND this receipt's lines are counted (plan D5): the order is done. The measure is the same as the over-receipt check.</summary>
    public static bool IsFullyReceived(IReadOnlyList<PurchaseOrderLine> orderLines, IReadOnlyDictionary<int, ReceivedQuantity> received, IEnumerable<ReceiptQuantity> receiptLines)
    {
        var thisReceipt = receiptLines.ToList();
        return orderLines.All(line => Remaining(line.Qty, received.GetValueOrDefault(line.LineNo).Qty + thisReceipt.Where(q => q.LineNo == line.LineNo).Sum(q => q.Qty)) == 0m);
    }
}
