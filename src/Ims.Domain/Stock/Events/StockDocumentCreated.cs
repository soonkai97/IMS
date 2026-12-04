namespace Ims.Domain;

/// <summary>
/// A stock document was opened as a Draft: raised when its lines are in, because the audit row of a create names the number and counts the lines. Carries what that row prints as its after-state. A document created
/// from a purchase order, a sales order or another document also names it: <paramref name="LinkKind"/> says which kind of link it has and <paramref name="LinkedNo"/> the number of what it was made from (null when
/// <see cref="DocumentLinkKind.None"/>).
/// </summary>
public sealed record StockDocumentCreated(string No, DocumentType Type, int WarehouseId, int LineCount, DocumentLinkKind LinkKind, string? LinkedNo) : IDomainEvent;
