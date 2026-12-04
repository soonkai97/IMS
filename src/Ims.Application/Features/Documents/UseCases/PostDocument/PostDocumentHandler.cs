using Ims.Domain;
namespace Ims.Application.Features.Documents;

/// <summary>Posting: writes the ledger and updates balances in one transaction, retried on concurrent changes (BR-01, BR-12).</summary>
public sealed class PostDocumentHandler(IRepository<StockDocument> documents, IRepository<StockLedgerEntry> ledger, IBalanceLoader balances,
    IPostingEngine engine, IEnumerable<IDocumentLinkPosting> linkPostings, ISystemSettings settings, IDocumentAccess access, IDocumentReader reader, IDocumentVersion version,
    ICurrentUser current, IClock clock, IUnitOfWork uow) : ICommandHandler<PostDocumentCommand, DocumentDto>
{
    public async Task<DocumentDto> HandleAsync(PostDocumentCommand cmd, CancellationToken ct)
    {
        await uow.ExecuteAsync(async () =>
        {
            var doc = await documents.FirstOrDefaultAsync(new DocumentForUpdateSpec(cmd.Id), ct) ?? throw new NotFoundException(Messages.DocumentNotFound);
            access.EnsureDocumentInScope(doc.WarehouseId);
            version.EnsureCurrent(doc, cmd.IfMatch);
            var rights = current.Rights();
            if (doc.RequiresApproval && !PostingAuthority.MayPostApprovalRequiredDocument(rights))
                throw new ForbiddenException(Messages.NeedsApprovalNotForStaff);
            doc.EnsureCanPost();

            // A document created from an order takes the order's lock first (before any stock lock) and is checked against the order; any other document is not touched here.
            var linked = doc.Link.IsLinked ? linkPostings.First(p => p.Kind == doc.Link.Kind) : null;
            var linkedPosting = linked is null ? null : await linked.BeforePostAsync(doc, ct);
            var ctx = new PostingContext(doc, await settings.GetAsync(ct), current.UserId,
                canOverrideNegative: PostingAuthority.MayOverrideNegativeStock(rights), clock.UtcNow);
            // The order closes (in memory: no statement, no lock) BEFORE the document posts, so that its close is raised before the document's posting and the audit rows keep their order: the order's closed row, then the
            // delivery's or receipt's posted row. Both rows are written by the subscribers when the unit of work saves.
            linked?.CloseOrder(linkedPosting, doc, ctx.Now);
            engine.Post(doc, await balances.LoadForUpdateAsync(doc, ct), ctx);

            ledger.AddRange(ctx.Entries);
            await uow.SaveChangesAsync(ct);
            return doc.Id;
        }, ct);
        return await reader.GetAsync(cmd.Id, ct);
    }
}
