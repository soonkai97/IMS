using Ims.Application.Features.Documents;
namespace Ims.Application.Features.Catalog;

/// <summary>
/// Fills in the token of a product that was just read. Every query that answers with a <see cref="ProductDto"/> ends here (the list and the lookup too: the row version comes with the same statement),
/// so no response carries an empty token.
/// </summary>
internal static class ProductTokens
{
    public static ProductDto WithToken(this ProductDto product, IDocumentVersion version) => product with { ConcurrencyToken = version.Token(product.Id, product.RowVersion) };
}
