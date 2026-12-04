using Ims.Domain;
namespace Ims.Application.Features.Documents;

public sealed class CancelDocumentHandler(IRepository<StockDocument> documents, IDocumentAccess access, IDocumentReader reader, IDocumentVersion version, IUnitOfWork uow)
    : ICommandHandler<CancelDocumentCommand, DocumentDto>
{
    public async Task<DocumentDto> HandleAsync(CancelDocumentCommand cmd, CancellationToken ct)
    {
        var doc = await documents.FirstOrDefaultAsync(new DocumentForUpdateSpec(cmd.Id), ct) ?? throw new NotFoundException(Messages.DocumentNotFound);
        access.EnsureDocumentInScope(doc.WarehouseId);
        access.EnsureMayCancel(doc);
        version.EnsureCurrent(doc, cmd.IfMatch);
        doc.Cancel(cmd.Data.Reason);
        await uow.SaveChangesAsync(ct);
        return await reader.GetAsync(cmd.Id, ct);
    }
}
