using Ims.Domain;
namespace Ims.Application.Features.Documents;

/// <summary>
/// Writes the audit row of every workflow change to a stock document except posting and reversal (DDD-16, docs/architecture/ddd-roadmap.md 2.4, 2.5; the twin of <c>PurchaseOrderAuditSubscriber</c>). It runs INSIDE the
/// transaction of the use case, before the unit of work saves, so the row is written by the same save as the change and commits or rolls back with it (AUTH-03). It reads ONLY the facts of the event (never an entity,
/// never a <c>REC_*</c> column) and stages the row through <see cref="IAuditTrail"/> as the handlers did before: the same action, entity type, entity id (the document number), the same Before and After keys in the same
/// order, the same <see cref="AuditFields"/> tag on the amount (so the scrubber still withholds it from a caller without <c>cost.view</c>), and the actor and the time are read from the current user and the clock at this
/// moment, as <c>AuditTrail.Record</c> does.
/// <para>
/// Not here: the rows of posting and reversal (<c>document.posted</c>, <c>document.reversed</c>) and of the opening-stock import, which the handlers still write themselves. The first two move with DDD-17.
/// </para>
/// </summary>
public sealed class StockDocumentAuditSubscriber(IAuditTrail audit) : IAppService,
    IDomainEventHandler<StockDocumentCreated>, IDomainEventHandler<StockDocumentSubmitted>, IDomainEventHandler<StockDocumentApproved>,
    IDomainEventHandler<StockDocumentRejected>, IDomainEventHandler<StockDocumentRecalled>, IDomainEventHandler<StockDocumentCancelled>
{
    public Task HandleAsync(StockDocumentCreated domainEvent, CancellationToken ct)
    {
        var after = new Dictionary<string, object?>
        {
            ["Type"] = domainEvent.Type,
            ["WarehouseId"] = domainEvent.WarehouseId,
            ["Lines"] = domainEvent.LineCount
        };
        if (LinkKey(domainEvent.LinkKind) is { } key) after[key] = domainEvent.LinkedNo;   // the link comes last, under the name the row always gave the order or document it was made from
        audit.Record(AuditActions.DocumentCreated, AuditEntities.StockDocument, domainEvent.No, after: after);
        return Task.CompletedTask;
    }

    public Task HandleAsync(StockDocumentSubmitted domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.DocumentSubmitted, AuditEntities.StockDocument, domainEvent.No, new { Status = domainEvent.StatusBefore },
            new Dictionary<string, object?>
            {
                ["Status"] = domainEvent.StatusAfter,
                ["RequiresApproval"] = domainEvent.RequiresApproval,
                ["IsLarge"] = domainEvent.IsLarge,
                ["RequiresOverride"] = domainEvent.RequiresOverride,
                [AuditFields.Amount] = domainEvent.Amount
            });
        return Task.CompletedTask;
    }

    public Task HandleAsync(StockDocumentApproved domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.DocumentApproved, AuditEntities.StockDocument, domainEvent.No, new { Status = domainEvent.StatusBefore }, new { Status = domainEvent.StatusAfter, domainEvent.NegativeStockOverrideReason });
        return Task.CompletedTask;
    }

    public Task HandleAsync(StockDocumentRejected domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.DocumentRejected, AuditEntities.StockDocument, domainEvent.No, new { Status = domainEvent.StatusBefore }, new { Status = domainEvent.StatusAfter, domainEvent.Reason });
        return Task.CompletedTask;
    }

    public Task HandleAsync(StockDocumentRecalled domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.DocumentRecalled, AuditEntities.StockDocument, domainEvent.No, new { Status = domainEvent.StatusBefore, RequiresApproval = domainEvent.RequiresApprovalBefore }, new { Status = domainEvent.StatusAfter });
        return Task.CompletedTask;
    }

    public Task HandleAsync(StockDocumentCancelled domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.DocumentCancelled, AuditEntities.StockDocument, domainEvent.No, new { Status = domainEvent.StatusBefore }, new { Status = domainEvent.StatusAfter, domainEvent.Reason });
        return Task.CompletedTask;
    }

    /// <summary>The key a create row gives the number of what the document was made from; none for a document with no link.</summary>
    private static string? LinkKey(DocumentLinkKind kind) => kind switch
    {
        DocumentLinkKind.None => null,
        DocumentLinkKind.PurchaseOrder => "PurchaseOrder",
        DocumentLinkKind.SalesOrder => "SalesOrder",
        DocumentLinkKind.Return => "ReturnOf",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
