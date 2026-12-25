using Ims.Application;
using Ims.Application.Features.Catalog;
using Ims.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace Ims.Api.Features.Catalog;

[Route(ApiRoutes.Products)]
public sealed class ProductsController(IDispatcher dispatcher) : ApiControllerBase(dispatcher)
{
    [HttpGet, Authorize(Policy = Permissions.MasterDataRead)]
    [ProducesResponseType<PagedResult<ProductDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List([FromQuery] ProductFilter filter) => SendOk(new ListProductsQuery(filter));

    [HttpGet(ApiRoutes.PublicId), Authorize(Policy = Permissions.MasterDataRead)]
    [ProducesResponseType<ProductDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid id) => SendProduct(new GetProductQuery(id));

    /// <summary>
    /// Barcode or SKU lookup for the line picker and scanning. Always 200: <c>found</c> says whether a product owns the code
    /// (<c>product</c> is null when it does not), because a scan that matches nothing is a normal outcome, not a failed request.
    /// </summary>
    [HttpGet(RouteSegments.Lookup), Authorize(Policy = Permissions.MasterDataRead)]
    [ProducesResponseType<ProductLookupResult>(StatusCodes.Status200OK)]
    public Task<IActionResult> Lookup([FromQuery] string code) => SendOk(new FindProductByCodeQuery(code));

    [HttpPost, Authorize(Policy = Permissions.MasterDataManage)]
    [ProducesResponseType<ProductDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Create([FromBody] ProductSaveRequest body) => SendProduct(new CreateProductCommand(body));

    /// <summary>Replaces the fields, barcodes and conversions of a product. <c>If-Match</c> is required (428 without, 409 with code <c>document_changed</c> when stale, also when only a barcode or a conversion changed since). A taken SKU or barcode is a 409 without a code.</summary>
    [HttpPut(ApiRoutes.PublicId), Authorize(Policy = Permissions.MasterDataManage)]
    [ProducesResponseType<ProductDto>(StatusCodes.Status200OK)]
    public Task<IActionResult> Update(Guid id, [FromBody] ProductSaveRequest body) => SendProduct(new UpdateProductCommand(id, body, IfMatchHeader.Read(Request, required: true)));

    private async Task<IActionResult> SendProduct(IRequest<ProductDto> request)
    {
        var product = await Send(request);
        Response.Headers[HeaderNames.ETag] = $"\"{product.ConcurrencyToken}\"";
        return Ok(product);
    }
}
