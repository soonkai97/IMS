namespace Ims.Domain;

/// <summary>A Submitted document was approved. Carries what the audit row of an approval prints: the status change and the reason the approver gave for letting stock go below zero (trimmed; null when the document needs none).</summary>
public sealed record StockDocumentApproved(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, string? NegativeStockOverrideReason) : IDomainEvent;
