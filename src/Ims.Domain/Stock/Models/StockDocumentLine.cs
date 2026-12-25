namespace Ims.Domain;

public sealed class StockDocumentLine : Entity
{
    private StockDocumentLine() { }

    public int DocumentId { get; private set; }
    public int ProductId { get; private set; }
    /// <summary>Quantity as entered, in <see cref="UomId"/>.</summary>
    public decimal Qty { get; private set; }
    public int UomId { get; private set; }
    /// <summary>Quantity converted to the product's base unit (BR-04). The ledger always uses this.</summary>
    public decimal BaseQty { get; private set; }
    /// <summary>
    /// Per BASE unit, with more places than money (an internal number: a carton price spread over 12 pieces). Receipts: purchase cost. Issues: filled with the average
    /// cost at posting. It values stock; it does not make the line amount (see <see cref="Amount"/>).
    /// </summary>
    [VisibleWith(Permissions.CostView)]
    public decimal UnitCost { get; private set; }
    public string? Remark { get; private set; }

    /// <summary>
    /// The line of the purchase order (<see cref="StockDocument.PurchaseOrderId"/>) that this receipt line receives: its <c>LineNo</c>, 1 to n inside the order. Not a foreign key: an Approved order's lines
    /// never change, so the number is stable, and the pair (order, line number) is checked when the receipt is saved. Null on every line of an unlinked document. Receipts match order lines by this
    /// number, never by product: one product may be on several lines of an order.
    /// </summary>
    public int? PurchaseOrderLineNo { get; private set; }

    /// <summary>The line of the sales order (<see cref="StockDocument.SalesOrderId"/>) that this delivery line delivers: its <c>LineNo</c>, 1 to n inside the order. Not a foreign key, as <see cref="PurchaseOrderLineNo"/>. Null on every line of an unlinked document. The delivery carries no price: it is valued at the average cost like every issue.</summary>
    public int? SalesOrderLineNo { get; private set; }
    /// <summary>
    /// The line of the document this one returns (<see cref="StockDocument.ReturnOfDocumentId"/>) that this line returns: its position, 1 to n over the original's lines in key order
    /// (<see cref="DocumentLinePositions"/>). Not a foreign key and not a row id: an original is Posted and its lines never change. Null on every line of a document that is not a return.
    /// </summary>
    public int? ReturnOfLineNo { get; private set; }

    /// <summary>The base quantity as a value, for the posting path: a movement, any sign, within the bound of a line.</summary>
    internal Quantity BaseQuantity => Quantity.Signed(BaseQty);

    /// <summary>The base quantity that leaves when this line is taken out (a receipt reversed, an issue posted).</summary>
    internal Quantity NegatedBaseQuantity => Quantity.Signed(-BaseQty);

    /// <summary>The cost per base unit as a value, for the posting path.</summary>
    internal UnitCost CostPerBaseUnit => Ims.Domain.UnitCost.Of(UnitCost);

    /// <summary>The average cost of the product just before this receipt line posted. Set at posting, only on receipt lines; null before that and for lines posted before it was recorded.</summary>
    [VisibleWith(Permissions.ValuationView)]
    public decimal? AvgCostBefore { get; private set; }
    /// <summary>The average cost this receipt line produced (kept for the audit trail and the repair query; a reversal looks at <see cref="PreviousLineId"/> and the balance's marker, not at this value).</summary>
    [VisibleWith(Permissions.ValuationView)]
    public decimal? AvgCostAfter { get; private set; }

    /// <summary>The line that was the balance's latest stock-in just before this one posted (see <see cref="StockBalance.LastReceiptLineId"/>); null if none or not recorded.</summary>
    public int? PreviousLineId { get; private set; }

    /// <summary>What this line did to the moving average when it posted, if that was recorded.</summary>
    public AverageCostChange? PostedAverage => AvgCostBefore is { } before && AvgCostAfter is { } after ? new AverageCostChange(before, after, PreviousLineId) : null;

    public StockDocument Document { get; private set; } = null!;
    public Product Product { get; private set; } = null!;
    public Uom Uom { get; private set; } = null!;

    /// <summary>
    /// The cost per ENTERED unit, in money (2 decimals): what the person typed for a receipt (1 carton at 10.00 is 10.00, whatever the carton holds), and for a line
    /// that took the average (an issue, a staff receipt) the average expressed per entered unit. Reading a draft and saving it again sends this value back, so a
    /// line in a non-base unit is never re-priced.
    /// </summary>
    [VisibleWith(Permissions.CostView)]
    public decimal EnteredUnitCost { get; private set; }

    /// <summary>
    /// The value of the line in money, STORED: for a receipt <c>round(entered quantity x entered unit cost, 2)</c> with no division in between (100,000 cartons at 10.00
    /// are 1,000,000.00 whatever the carton holds); for a line valued at the average <c>round(base quantity x average, 2)</c>. Rounded half away from zero
    /// (<see cref="Money.Rounding"/>). A document total is the sum of these.
    /// </summary>
    [VisibleWith(Permissions.CostView)]
    public decimal Amount { get; private set; }

    /// <summary>
    /// True when nobody typed this line's cost: it is valued at the average cost of the product (an issue always; a receipt saved by someone who may not enter
    /// cost, and a receipt line whose cost was left out of a draft that already had it taken from the average). Such a line has no cost to edit
    /// (<see cref="EnteredUnitCost"/> is only its average per entered unit, shown for information): saving the draft again keeps it at the average, so a Warehouse
    /// staff receipt is never re-priced by someone who opens and saves it. A cost typed on the line makes it a typed cost (false).
    /// </summary>
    public bool CostFromAverage { get; private set; }

    /// <summary>
    /// Builds a line: the product must be usable, quantities convert to the base unit, the entered cost (per entered unit, at most 2 decimals on a receipt) becomes a
    /// cost per base unit for stock valuation, and the line amount is computed once from the entered quantity and cost.
    /// </summary>
    /// <param name="qty">The quantity as entered, in <paramref name="uomId"/>: above zero, at most four decimals (the caller builds it with <see cref="Quantity.Positive"/>).</param>
    /// <param name="unitCost">The cost per ENTERED unit, in money: never negative, at most <see cref="Limits.MaxUnitCost"/>. Only a receipt takes it; an issue is valued at the average whatever it is given.</param>
    /// <param name="costFromAverage">The receipt line takes the average of the product (the cost is not typed): the caller values it afterwards with <see cref="StockDocument.ApplyKnownReceiptCosts"/>. An issue is always valued at the average.</param>
    /// <param name="purchaseOrderLineNo">The line of the purchase order this receipt line receives; the cost is then the order's price (typed by the caller of this method, never from the average).</param>
    /// <param name="salesOrderLineNo">The line of the sales order this delivery line delivers; an issue is valued at the average whatever the order says.</param>
    public static StockDocumentLine Create(Product product, DocumentType documentType, Quantity qty, int? uomId, Money? unitCost, string? remark, bool costFromAverage = false,
        int? purchaseOrderLineNo = null, int? salesOrderLineNo = null, int? returnOfLineNo = null)
    {
        product.EnsureUsableOnDocuments();
        var fromAverage = documentType != DocumentType.Receipt || costFromAverage;
        var typed = fromAverage ? null : unitCost;
        if (typed?.Value > Limits.MaxUnitCost) throw new DomainException(Messages.CostTooLarge);
        if (typed?.Value < 0) throw new DomainException(Messages.CostNegative);

        var uom = uomId ?? product.BaseUomId;
        var baseQty = Quantity.Signed(product.ToBaseQuantity(qty.Value, uom)); // within the line limit and four decimals already: the entered quantity is, and a conversion refuses what is not
        if (!baseQty.IsPositive) throw new DomainException(Messages.QtyTooSmall); // a fraction of the smallest step of the base unit rounds to nothing
        var enteredCost = typed ?? Money.Zero;
        return new StockDocumentLine
        {
            // Only the key is stored: the product may be a detached read copy, and assigning it as a navigation would make EF insert it again.
            ProductId = product.Id,
            Qty = qty.Value,
            UomId = uom,
            BaseQty = baseQty.Value,
            UnitCost = CostingPolicy.BaseUnitCost(documentType, typed, qty, baseQty).Value,
            Remark = remark,
            EnteredUnitCost = enteredCost.Value,
            Amount = Money.Of(qty.Value, enteredCost.Value).EnsureWithinLineLimit().Value, // round(entered quantity x entered cost, 2): no division in between
            CostFromAverage = fromAverage,
            PurchaseOrderLineNo = purchaseOrderLineNo,
            SalesOrderLineNo = salesOrderLineNo,
            ReturnOfLineNo = returnOfLineNo
        };
    }

    /// <summary>
    /// Builds a line of a return, in the unit of the original line (so the quantity is exact). A SUPPLIER return is an issue like any other: valued at the average when it posts. A CUSTOMER return is a receipt
    /// that takes back the goods at the cost they left at: the cost per base unit of the original issue line, whoever saves it; <c>CostFromAverage</c> is false, so nothing re-prices it (a staff save, a typed
    /// cost, the known-cost defaults). The entered cost and the amount follow the average rules (capped at the line limit), so a full return gives back exactly the original amount.
    /// </summary>
    public static StockDocumentLine CreateReturn(Product product, DocumentType documentType, Quantity qty, int? uomId, string? remark, int returnOfLineNo, UnitCost originalUnitCost)
    {
        var line = Create(product, documentType, qty, uomId, unitCost: null, remark, costFromAverage: true, returnOfLineNo: returnOfLineNo);
        if (documentType != DocumentType.Receipt) return line;
        line.ValueAtAverage(originalUnitCost.Value);
        line.CostFromAverage = false;
        return line;
    }

    /// <summary>
    /// A return line takes another base quantity: the last pieces of an original line, or the share the original has left. Each line converts its own quantity and rounds to four decimals, so returns of
    /// a unit with a factor like 0.666667 can add up to a base quantity a little above the original's (three returns of 1 against an issue of 3 = 2.0001 against 2.0000); <see cref="ReturnBaseAlignment"/> gives the
    /// line that completes the original line the remainder and never lets the sum pass it. A customer return is valued again at its fixed cost.
    /// </summary>
    internal void RebaseTo(decimal baseQty)
    {
        if (ReturnOfLineNo is null || baseQty <= 0m || baseQty == BaseQty) return;
        BaseQty = baseQty;
        if (!CostFromAverage) ValueAtAverage(UnitCost);
    }

    /// <summary>The current average cost, kept on an unposted issue so its value can be shown and tested against approval rules. Posting replaces it.</summary>
    internal void EstimateIssueCost(decimal averageCost) => ValueAtAverage(averageCost);

    /// <summary>The cost a receipt line takes when whoever saved it may not enter a cost: the last known (average) cost per base unit.</summary>
    internal void SetKnownCost(decimal costPerBaseUnit) => ValueAtAverage(costPerBaseUnit);

    /// <summary>Issues are booked at the average cost in force when they post (BR-05).</summary>
    internal void BookIssueCost(UnitCost averageCost) => ValueAtAverage(averageCost.Value);

    /// <summary>
    /// The line takes a cost per base unit (the average): the amount is the base quantity times it, and the entered-unit cost is the same cost per entered unit.
    /// Both are CAPPED at <see cref="Limits.MaxLineAmount"/>, never refused: the average is hidden from some callers (Warehouse staff), and a 400 that depends on it
    /// would tell them its size.
    /// </summary>
    private void ValueAtAverage(decimal costPerBaseUnit)
    {
        UnitCost = costPerBaseUnit;
        Amount = Math.Min(Money.Amount(BaseQty, costPerBaseUnit), Limits.MaxLineAmount);
        EnteredUnitCost = Qty > 0 ? Math.Min(Money.Round(costPerBaseUnit * BaseQty / Qty), Limits.MaxLineAmount) : 0m;
    }

    /// <summary>Remembers what posting this receipt line did to the moving average, so reversing it can put the average back.</summary>
    internal void RecordAverageChange(UnitCost before, UnitCost after, int? previousLineId)
    {
        AvgCostBefore = before.Value;
        AvgCostAfter = after.Value;
        PreviousLineId = previousLineId;
    }
}
