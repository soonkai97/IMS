using Ims.Application.Features.Documents;
using Ims.Domain;
namespace Ims.Application.Features.Catalog;

public sealed class GetProductHandler(IReadRepository<Product> products, IDocumentVersion version) : IQueryHandler<GetProductQuery, ProductDto>
{
    public async Task<ProductDto> HandleAsync(GetProductQuery q, CancellationToken ct) =>
        (await products.FirstOrDefaultAsync(new ProductDtoSpec(q.Id), ct) ?? throw new NotFoundException(Messages.ProductNotFound)).WithToken(version);
}
