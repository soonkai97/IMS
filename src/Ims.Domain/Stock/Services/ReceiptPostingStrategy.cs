namespace Ims.Domain;

public sealed class ReceiptPostingStrategy : IPostingStrategy
{
    public DocumentType Type => DocumentType.Receipt;

    public void Post(StockDocumentLine line, StockBalance balance, PostingContext ctx)
    {
        var averageBefore = balance.Average;
        var previousLine = balance.LastReceiptLineId;
        balance.Receive(line.BaseQuantity, line.CostPerBaseUnit, line.Id);
        // Remember what this line did to the average and which stock-in came before it, so reversing the receipt can put the average back (StockBalance.Unreceive).
        line.RecordAverageChange(averageBefore, balance.Average, previousLine);
        ctx.AddEntry(line, line.BaseQuantity, balance.OnHand, line.CostPerBaseUnit, LedgerReason.Receipt);
    }

    /// <summary>Undo a receipt: take the same quantity out again at the cost it came in.</summary>
    public Quantity StockChangeOnReverse(StockDocumentLine line) => line.NegatedBaseQuantity;

    /// <summary>The quantity leaves at the cost it came in at, and the average cost goes back with it (see <see cref="StockBalance.Unreceive"/>).</summary>
    public void Reverse(StockDocumentLine line, StockBalance balance, PostingContext ctx)
    {
        balance.Unreceive(line.BaseQuantity, line.CostPerBaseUnit, line.Id, line.PostedAverage, ctx.Settings.AllowNegativeStock);
        ctx.AddEntry(line, line.NegatedBaseQuantity, balance.OnHand, line.CostPerBaseUnit, LedgerReason.Reversal);
    }
}
