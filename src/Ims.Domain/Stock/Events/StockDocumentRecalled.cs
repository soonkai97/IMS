namespace Ims.Domain;

/// <summary>The submitter took a Submitted document back to Draft. Carries what the audit row of a recall prints (the before-state includes whether the document had waited for approval).</summary>
public sealed record StockDocumentRecalled(string No, DocumentStatus StatusBefore, bool RequiresApprovalBefore, DocumentStatus StatusAfter) : IDomainEvent;
