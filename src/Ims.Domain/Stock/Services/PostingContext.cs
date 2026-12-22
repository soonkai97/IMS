namespace Ims.Domain;

/// <summary>Inputs and outputs of one posting or reversal run.</summary>
public sealed class PostingContext(StockDocument document, SystemSettings settings, int userId, bool canOverrideNegative, DateTime now)
{
    public StockDocument Document { get; } = document;
    public SystemSettings Settings { get; } = settings;
    public int UserId { get; } = userId;
    public bool CanOverrideNegative { get; } = canOverrideNegative;
    /// <summary>Why the approver allowed stock to go below zero: recorded on the document at approval, never taken from the poster.</summary>
    public string? OverrideReason => Document.NegativeStockOverrideReason;
    public DateTime Now { get; } = now;

    /// <summary>Ledger entries produced by the run. The caller persists them.</summary>
    public List<StockLedgerEntry> Entries { get; } = [];

    /// <summary>True once a line took stock below zero under the approver's override (BR-03). Only a strategy sets it, through <see cref="NoteOverrideUsed"/>; the engine hands it to <see cref="StockDocument.MarkPosted"/>, whose event carries it to the audit row.</summary>
    public bool OverrideUsed { get; private set; }

    public void NoteOverrideUsed() => OverrideUsed = true;

    /// <param name="balanceAfter">What the product holds in the warehouse right after this movement: the balance AFTER the strategy applied the line. It is loaded under the (warehouse, product) lock and saved in the same transaction as the entry, so no other posting can slip in between.</param>
    public void AddEntry(StockDocumentLine line, Quantity qtyDelta, Quantity balanceAfter, UnitCost unitCost, LedgerReason reason) =>
        Entries.Add(StockLedgerEntry.Create(Document, line.ProductId, qtyDelta, balanceAfter, unitCost, reason, UserId, Now));
}
