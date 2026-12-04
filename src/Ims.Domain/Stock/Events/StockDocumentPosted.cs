namespace Ims.Domain;

/// <summary>
/// A document was posted: it moved to Posted from Approved, or from Submitted when it needed no approval, and the stock moved with it. <see cref="OverrideUsed"/> says that a line took stock below zero under the
/// approver's override (BR-03); <see cref="Link"/> names the order or document it was made from, if any. Carries what the audit row of a posting prints (the link is not in the row, but a later subscriber may need it).
/// </summary>
public sealed record StockDocumentPosted(string No, DocumentStatus StatusBefore, DocumentStatus StatusAfter, bool OverrideUsed, DocumentLink Link) : IDomainEvent;
