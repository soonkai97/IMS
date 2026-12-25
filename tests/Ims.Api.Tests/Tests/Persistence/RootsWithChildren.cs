using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Tests.Sales;
using Ims.Application.Features.Catalog;
using Ims.Application.Features.Documents;
using Ims.Application.Features.Purchasing;
using Ims.Application.Features.Roles;
using Ims.Application.Features.Sales;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// One aggregate of each <see cref="RootKind"/>, made and edited through the API with the header sent exactly as it was, so an edit changes children only. Every root starts with two children; a third
/// product (or permission) is kept for the edit that adds one. Both the sales and the purchasing module are on; the owner of the test calls <see cref="ResetAsync"/> at the end.
/// </summary>
public sealed class RootsWithChildren
{
    private static readonly string[] StartingGrants = [Permissions.StockRead, Permissions.DocumentCreate];

    private readonly SalesScenario _s;
    private string _name = Unique.Name("Touch");

    private RootsWithChildren(SalesScenario scenario, List<ProductDto> products)
    {
        _s = scenario;
        Products = products;
    }

    public IReadOnlyList<ProductDto> Products { get; }

    public static async Task<RootsWithChildren> CreateAsync(ApiFixture fixture)
    {
        var scenario = await SalesScenario.CreateAsync(fixture);
        await fixture.Database.ExecuteAsync("INSERT SystemSetting ([Key], [Value]) VALUES (N'Module.purchasing', N'true')");
        return new RootsWithChildren(scenario, [await scenario.NewProductAsync(), await scenario.NewProductAsync(), await scenario.NewProductAsync()]);
    }

    public static Task ResetAsync(ApiFixture fixture) => SalesScenario.ResetAsync(fixture);

    /// <summary>The public id and the token of a new root with two children.</summary>
    public async Task<(Guid Id, string Token)> NewAsync(RootKind kind)
    {
        (int, decimal)[] two = [(0, 10m), (1, 20m)];
        switch (kind)
        {
            case RootKind.StockDocument:
                var document = (await _s.Admin.Documents.CreateReceiptAsync(Document(two))).Data<DocumentDto>();
                return (document.Id, document.ConcurrencyToken);
            case RootKind.PurchaseOrder:
                var purchase = (await _s.Admin.PurchaseOrders.CreateAsync(Purchase(two))).Data<PurchaseOrderDto>();
                return (purchase.Id, purchase.ConcurrencyToken);
            case RootKind.SalesOrder:
                var sale = (await _s.Admin.SalesOrders.CreateAsync(Sale(two))).Data<SalesOrderDto>();
                return (sale.Id, sale.ConcurrencyToken);
            case RootKind.PriceList:
                var list = (await _s.Admin.PriceLists.CreateAsync(Prices(two))).Data<PriceListDto>();
                return (list.Id, list.ConcurrencyToken);
            case RootKind.Product:
                var product = await _s.Admin.Products.CreateAsync(Barcodes(two));
                return (product.Data<ProductDto>().Id, product.Header("ETag")?.Trim('"') ?? "none");
            default:
                var role = (await _s.Admin.CreateAsync(_name, StartingGrants)).Data<RoleDto>();
                return (role.Id, role.ConcurrencyToken);
        }
    }

    /// <summary>A second root of the kind, under a name of its own.</summary>
    public async Task<(Guid Id, string Token)> NewOtherAsync(RootKind kind)
    {
        var name = _name;
        _name = Unique.Name("Other");
        try
        {
            return await NewAsync(kind);
        }
        finally
        {
            _name = name;
        }
    }

    /// <summary>Saves the root with the same header and other children, sending <paramref name="token"/> as If-Match.</summary>
    public Task<ApiResponse> EditAsync(RootKind kind, Guid id, ChildEdit edit, string token) =>
        SaveAsync(kind, id, token, edit switch
        {
            ChildEdit.Add => [(0, 10m), (1, 20m), (2, 30m)],
            ChildEdit.Change => [(0, 11m), (1, 20m)],
            _ => [(0, 10m)]
        }, edit switch
        {
            ChildEdit.Add => [.. StartingGrants, Permissions.ReportsRead],
            ChildEdit.Change => [Permissions.StockRead, Permissions.ReportsRead], // a grant is never changed in place: the nearest edit revokes one and gives another
            _ => [Permissions.StockRead]
        });

    /// <summary>Saves the root with the children it was made with.</summary>
    public Task<ApiResponse> ResendAsync(RootKind kind, Guid id, string token) => SaveAsync(kind, id, token, [(0, 10m), (1, 20m)], StartingGrants);

    public async Task<ApiResponse> GetAsync(RootKind kind, Guid id) => kind switch
    {
        RootKind.StockDocument => await _s.Admin.Documents.GetAsync(id),
        RootKind.PurchaseOrder => await _s.Admin.PurchaseOrders.GetAsync(id),
        RootKind.SalesOrder => await _s.Admin.SalesOrders.GetAsync(id),
        RootKind.PriceList => await _s.Admin.PriceLists.GetAsync(id),
        RootKind.Product => await _s.Admin.Products.GetAsync(id),
        _ => await _s.Admin.GetAsync($"/api/roles/{id}")
    };

    private Task<ApiResponse> SaveAsync(RootKind kind, Guid id, string token, (int Product, decimal Figure)[] children, string[] grants) => kind switch
    {
        RootKind.StockDocument => _s.Admin.Documents.UpdateAsync(id, Document(children), token),
        RootKind.PurchaseOrder => _s.Admin.PurchaseOrders.UpdateAsync(id, Purchase(children), token),
        RootKind.SalesOrder => _s.Admin.SalesOrders.UpdateAsync(id, Sale(children), token),
        RootKind.PriceList => _s.Admin.PriceLists.UpdateAsync(id, Prices(children), token),
        RootKind.Product => _s.Admin.Products.UpdateAsync(id, Barcodes(children), token),
        _ => _s.Admin.SendAsync(HttpMethod.Put, $"/api/roles/{id}/permissions", new RolePermissionsRequest(grants), r => r.Headers.TryAddWithoutValidation("If-Match", $"\"{token}\""))
    };

    private DocumentSaveRequest Document((int Product, decimal Figure)[] lines) =>
        new DocumentBuilder(_s.Warehouse).WithPartner(_s.Reference.SupplierId).WithLines(lines.Select(l => new Line(Products[l.Product].Id, l.Figure, 1m)).ToArray()).Build();

    private PurchaseOrderSaveRequest Purchase((int Product, decimal Figure)[] lines) =>
        lines.Aggregate(new PurchaseOrderBuilder(_s.Warehouse, _s.Reference.SupplierId), (b, l) => b.WithLine(Products[l.Product].Id, l.Figure, 1m)).Build();

    private SalesOrderSaveRequest Sale((int Product, decimal Figure)[] lines) =>
        lines.Aggregate(new SalesOrderBuilder(_s.Warehouse, _s.Reference.CustomerId), (b, l) => b.WithLine(Products[l.Product].Id, l.Figure, 1m)).Build();

    private PriceListSaveRequest Prices((int Product, decimal Figure)[] items) =>
        items.Aggregate(_s.List(_name), (b, i) => b.WithItem(Products[i.Product].Id, i.Figure)).Build();

    /// <summary>A product whose children are its barcodes; another figure is another code.</summary>
    private ProductSaveRequest Barcodes((int Child, decimal Figure)[] codes) =>
        new ProductBuilder(_s.Reference).WithSku(_name).WithName(_name).WithBarcodes(codes.Select(c => $"{_name}-{c.Child}-{c.Figure}").ToArray()).Build();
}
