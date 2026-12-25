using Ims.Application.Features.Documents;
using Ims.Domain;
namespace Ims.Application.Features.Catalog;

public sealed class UpdateProductHandler(IProductWriter writer, IReadRepository<Product> products, IDocumentVersion version, IUnitOfWork uow) : ICommandHandler<UpdateProductCommand, ProductDto>
{
    public async Task<ProductDto> HandleAsync(UpdateProductCommand cmd, CancellationToken ct)
    {
        // A save that loses a race on the ROW_VERSION is run again: it then meets the token check and is refused as stale, never merged.
        await uow.ExecuteAsync(() => writer.SaveAsync(cmd.Id, cmd.Data, cmd.IfMatch, ct), ct);
        var product = await products.FirstOrDefaultAsync(new ProductDtoSpec(cmd.Id), ct) ?? throw new NotFoundException(Messages.ProductNotFound);
        return product.WithToken(version);
    }
}
