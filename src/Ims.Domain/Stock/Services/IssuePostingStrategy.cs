namespace Ims.Domain;

public sealed class IssuePostingStrategy : IPostingStrategy
{
    public DocumentType Type => DocumentType.Issue;

    public void Post(StockDocumentLine line, StockBalance balance, PostingContext ctx)
    {
        if (balance.QtyOnHand < line.BaseQty)
        {
            // BR-03: below-zero stock needs the setting, a supervisor to post and the reason the approver recorded.
            if (!ctx.Settings.AllowNegativeStock)
                throw new InsufficientStockException(balance.ProductId, balance.WarehouseId, balance.QtyOnHand, line.BaseQty);
            if (!ctx.CanOverrideNegative)
                throw new DomainException(Messages.NegativeNeedsSupervisor);
            BusinessRules.Ensure(new ReasonRequiredRule(ctx.OverrideReason, Messages.NegativeNeedsReason));
            ctx.NoteOverrideUsed();
        }

        var cost = balance.Issue(line.BaseQuantity, allowNegative: true);
        line.BookIssueCost(cost.Value);
        ctx.AddEntry(line, line.NegatedBaseQuantity, balance.OnHand, cost, LedgerReason.Issue);
    }

    /// <summary>Undo an issue: put the stock back at the cost it left at.</summary>
    public Quantity StockChangeOnReverse(StockDocumentLine line) => line.BaseQuantity;

    public void Reverse(StockDocumentLine line, StockBalance balance, PostingContext ctx)
    {
        balance.Receive(line.BaseQuantity, line.CostPerBaseUnit, line.Id); // stock in: no earlier receipt is the latest one any more
        ctx.AddEntry(line, line.BaseQuantity, balance.OnHand, line.CostPerBaseUnit, LedgerReason.Reversal);
    }
}
