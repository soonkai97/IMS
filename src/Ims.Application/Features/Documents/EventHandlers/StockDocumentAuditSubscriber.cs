using Ims.Domain;
namespace Ims.Application.Features.Documents;

/// <summary>Red stub of DDD-16: subscribes to the six events and writes nothing yet.</summary>
public sealed class StockDocumentAuditSubscriber(IAuditTrail audit) : IAppService,
    IDomainEventHandler<StockDocumentCreated>, IDomainEventHandler<StockDocumentSubmitted>, IDomainEventHandler<StockDocumentApproved>,
    IDomainEventHandler<StockDocumentRejected>, IDomainEventHandler<StockDocumentRecalled>, IDomainEventHandler<StockDocumentCancelled>
{
    private readonly IAuditTrail _audit = audit;

    public Task HandleAsync(StockDocumentCreated domainEvent, CancellationToken ct) => Task.CompletedTask;
    public Task HandleAsync(StockDocumentSubmitted domainEvent, CancellationToken ct) => Task.CompletedTask;
    public Task HandleAsync(StockDocumentApproved domainEvent, CancellationToken ct) => Task.CompletedTask;
    public Task HandleAsync(StockDocumentRejected domainEvent, CancellationToken ct) => Task.CompletedTask;
    public Task HandleAsync(StockDocumentRecalled domainEvent, CancellationToken ct) => Task.CompletedTask;
    public Task HandleAsync(StockDocumentCancelled domainEvent, CancellationToken ct) => Task.CompletedTask;
}
