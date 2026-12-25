using Ims.Application.Features.Documents;
using Ims.Domain;
namespace Ims.Application.Features.Catalog;

public sealed class CreateProductHandler(IProductWriter writer, IReadRepository<Product> products, IDocumentVersion version) : ICommandHandler<CreateProductCommand, ProductDto>
{
    public async Task<ProductDto> HandleAsync(CreateProductCommand cmd, CancellationToken ct)
    {
        var id = await writer.SaveAsync(null, cmd.Data, null, ct);
        var product = await products.FirstOrDefaultAsync(new ProductDtoSpec(id), ct) ?? throw new NotFoundException(Messages.ProductNotFound);
        return product.WithToken(version);
    }
}
