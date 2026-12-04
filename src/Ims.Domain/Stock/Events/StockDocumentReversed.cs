namespace Ims.Domain;

/// <summary>A Posted document was reversed (BR-02). The reason is what the document stores, trimmed. Carries what the audit row of a reversal prints.</summary>
public sealed record StockDocumentReversed(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, string Reason) : IDomainEvent;
