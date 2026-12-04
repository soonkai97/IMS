namespace Ims.Domain;

/// <summary>A reviewer sent a Submitted document back to Draft with a reason (trimmed). Carries what the audit row of a rejection prints.</summary>
public sealed record StockDocumentRejected(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, string Reason) : IDomainEvent;
