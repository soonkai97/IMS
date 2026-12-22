namespace Ims.Domain;

/// <summary>
/// Read model rebuilt from the ledger. Carries the moving weighted-average cost (BR-05). The stock value of a balance is always
/// quantity x average cost: nothing else is stored, so a value can never disagree with the pieces it is made of.
/// The average is an INTERNAL number (<see cref="Limits.CostDecimals"/> places, rounded half away from zero); an amount that reaches a person is money and follows the money rule.
/// </summary>
public sealed class StockBalance : AuditableEntity
{
    private StockBalance() { }

    public int ProductId { get; private set; }
    public int WarehouseId { get; private set; }
    public decimal QtyOnHand { get; private set; }
    public decimal QtyInTransit { get; private set; }
    [VisibleWith(Permissions.ValuationView)]
    public decimal AvgCost { get; private set; }

    /// <summary>
    /// The document line that brought stock in last (a receipt line, or the line of an issue that was reversed), set by EVERY stock-in, including one at the average
    /// that leaves the average unchanged. A receipt can only be taken back by restoring a recorded average while it is still this line: equal averages prove nothing,
    /// because a later receipt at the same cost leaves the average where it was. Null when unknown.
    /// </summary>
    public int? LastReceiptLineId { get; private set; }

    public Product Product { get; private set; } = null!;
    public Warehouse Warehouse { get; private set; } = null!;

    /// <summary>The stock on hand as a value: any sign, over the whole column (a balance may sit above the bound of a line).</summary>
    internal Quantity OnHand => Quantity.Balance(QtyOnHand);

    /// <summary>The moving average as a value (BR-05).</summary>
    internal UnitCost Average => UnitCost.Of(AvgCost);

    /// <summary>A zero balance for a product that has never been stocked in the warehouse.</summary>
    public static StockBalance OpenFor(int productId, int warehouseId) => new() { ProductId = productId, WarehouseId = warehouseId };

    /// <summary>Increase stock and update the moving weighted-average cost.</summary>
    /// <param name="sourceLineId">The document line the stock comes from; remembered as <see cref="LastReceiptLineId"/>.</param>
    public void Receive(Quantity qty, UnitCost unitCost, int? sourceLineId = null)
    {
        if (!qty.IsPositive) throw new DomainException(Messages.ReceiveQtyPositive);
        // BR-05: the moving average is the one rule of UnitCost.Blend (an empty or negative stock takes the new cost, stock coming in at the average leaves it); the balance still stores decimals.
        AvgCost = UnitCost.Blend(OnHand, Average, qty, unitCost).Value;
        QtyOnHand += qty.Value;
        LastReceiptLineId = sourceLineId is > 0 ? sourceLineId : null;
    }

    /// <summary>Decrease stock and return the unit cost to book (the current average).</summary>
    public UnitCost Issue(Quantity qty, bool allowNegative)
    {
        if (!qty.IsPositive) throw new DomainException(Messages.IssueQtyPositive);
        if (!allowNegative && QtyOnHand < qty.Value)
            throw new InsufficientStockException(ProductId, WarehouseId, QtyOnHand, qty.Value);
        QtyOnHand -= qty.Value;
        return Average;
    }

    /// <summary>
    /// Take a posted receipt line back out: <paramref name="qty"/> units leave, and the average is corrected so that the cost of the receipt leaves with them.
    /// <list type="number">
    /// <item>The line is still the latest stock-in of this balance (<see cref="LastReceiptLineId"/>): nothing but issues, which never change the average, came after it.
    /// The average goes back to the value it had BEFORE the receipt, exactly, however many units were issued in between, and the previous stock-in becomes the
    /// latest again. If that value is 0 (the product was never costed) and the reversal takes the quantity below zero, the last known cost is kept instead.</item>
    /// <item>Anything else came in after it, even at the same cost: the stock loses <c>qty x unitCost</c> of value and the remaining units share what is left.
    /// That is exact when nothing was issued since, so the value stays equal to the value of the movements. After a reversal that is not the latest, the recorded
    /// averages of the later receipts are stale, so no line is the latest any more and they are taken back the same way.</item>
    /// <item>Where that arithmetic has no sound answer (no stock is left, or later issues already used up more value than remains) the average stays as it is
    /// now: it is the last known cost, and the next receipt replaces it when stock is zero or negative. The result never exceeds <see cref="Limits.MaxCostPerBaseUnit"/>.</item>
    /// </list>
    /// Limit of rule 2 and 3: with issues in between, the average can end above every remaining receipt cost, because the issues were booked at the blended average.
    /// Documented in <c>docs/design/mvp-ux.md</c> (costing and reversal).
    /// </summary>
    /// <param name="lineId">The receipt line being taken back.</param>
    /// <param name="posted">What the receipt did to the average when it posted; null for a receipt posted before that was recorded.</param>
    public void Unreceive(Quantity qty, UnitCost unitCost, int lineId, AverageCostChange? posted, bool allowNegative)
    {
        if (!qty.IsPositive) throw new DomainException(Messages.ReceiveQtyPositive);
        if (!allowNegative && QtyOnHand < qty.Value)
            throw new InsufficientStockException(ProductId, WarehouseId, QtyOnHand, qty.Value);

        var remaining = QtyOnHand - qty.Value;
        if (lineId > 0 && LastReceiptLineId == lineId && posted is { } change)
        {
            AvgCost = change.Before == 0m && remaining < 0m ? AvgCost : change.Before;
            LastReceiptLineId = change.PreviousLineId;
        }
        else
        {
            AvgCost = AverageAfterUnreceive(qty.Value, unitCost.Value, remaining);
            LastReceiptLineId = null;
        }
        QtyOnHand = remaining;
    }

    private decimal AverageAfterUnreceive(decimal qty, decimal unitCost, decimal remaining)
    {
        if (remaining <= 0 || QtyOnHand <= 0) return AvgCost;
        var valueLeft = QtyOnHand * AvgCost - qty * unitCost;
        return valueLeft > 0 ? Math.Min(Math.Round(valueLeft / remaining, Limits.CostDecimals, Limits.CostRounding), Limits.MaxCostPerBaseUnit) : AvgCost;
    }
}
