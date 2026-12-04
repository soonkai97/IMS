using Ims.Domain;
namespace Ims.Application.Features.Documents;

/// <summary>
/// The order part of posting a document that was created from an order, kept out of <c>PostDocumentHandler</c> so that a document that is not linked runs exactly the statements it ran before: for it no
/// implementation is asked at all. One implementation per <see cref="DocumentLinkKind"/> (a receipt from a purchase order, a delivery from a sales order); the handler picks the one that matches the
/// document's link. Lock order: the order's lock FIRST, then the stock locks (taken by the balance loader afterwards), never the other way.
/// </summary>
public interface IDocumentLinkPosting
{
    /// <summary>The link kind this implementation handles.</summary>
    DocumentLinkKind Kind { get; }

    /// <summary>Before the engine: takes the order's lock, reads the order and the posted quantities fresh (the lock is what makes them the truth) and refuses what the order does not allow. The state is handed to <see cref="AfterPost"/>.</summary>
    Task<LinkedPostingState?> BeforePostAsync(StockDocument document, CancellationToken ct);

    /// <summary>
    /// Whatever the order needs from this posting: closing it when everything is received or delivered, which the order decides from the facts <see cref="BeforePostAsync"/> read (the aggregate raises the event the audit
    /// row comes from). Does nothing for null. It runs BEFORE the engine moves the document to Posted, so that the order's close is raised before the document's posting and its audit row keeps the lower Id, as on
    /// <c>main</c>; it only changes tracked state in memory (no statement, no lock), so nothing about the lock order changes, and a posting the engine then refuses discards it with the rest of the transaction.
    /// </summary>
    /// <param name="postedAt">The moment of the posting (the context's clock reading, which becomes <c>PostedAt</c>).</param>
    void CloseOrder(LinkedPostingState? state, StockDocument document, DateTime postedAt);
}
