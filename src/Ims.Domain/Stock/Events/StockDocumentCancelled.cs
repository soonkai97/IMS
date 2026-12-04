namespace Ims.Domain;

/// <summary>A Draft, Submitted or Approved document was cancelled. The reason is what the document stores (trimmed for an Approved one, which must give it; null when none was given). Carries what the audit row of a cancellation prints.</summary>
public sealed record StockDocumentCancelled(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, string? Reason) : IDomainEvent;
