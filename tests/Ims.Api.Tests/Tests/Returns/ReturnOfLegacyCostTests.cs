using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application.Features.Documents;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Returns;

/// <summary>
/// A stored cost per base unit can be above <see cref="Limits.MaxCostPerBaseUnit"/> (the column <c>decimal(22,10)</c> is wider than the limit: a legacy row). Making a return of such a line behaves as it always did:
/// a supplier return takes the average, so the original's cost is never looked at; a customer return takes the cost the goods left at AS IT IS STORED (the draft is made, the amount capped; the refusal, if any, is
/// at posting). DDD-22 reads the stored cost with <see cref="UnitCost.FromStored"/> so the value object does not turn a stored value into a refusal.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReturnOfLegacyCostTests(ApiFixture fixture) : IAsyncLifetime
{
    private const decimal Legacy = 999_999_999_999.5m;
    private StockScenario _s = null!;

    public async Task InitializeAsync()
    {
        await Sales.SalesScenario.ResetAsync(fixture);
        foreach (var module in new[] { "purchasing", "sales", "returns" })
            await fixture.Database.ExecuteAsync("INSERT SystemSetting ([Key], [Value]) VALUES (@k, N'true')", ("@k", $"Module.{module}"));
        _s = await StockScenario.CreateAsync(fixture);
    }

    public Task DisposeAsync() => Sales.SalesScenario.ResetAsync(fixture);

    private Task MakeLegacyAsync(DocumentDto document) =>
        fixture.Database.ExecuteAsync("UPDATE StockDocumentLine SET UnitCost = @cost WHERE DocumentId = (SELECT Id FROM StockDocument WHERE PublicId = @id)", ("@cost", Legacy), ("@id", document.Id));

    private static DocumentSaveRequest Resave(DocumentDto d) =>
        new(d.WarehouseId, d.PartnerId, d.Purpose, d.Remark, d.Lines.Select(l => new DocumentLineInput(l.ProductId, l.Qty, l.UomId, null, l.Remark, ReturnOfLineNo: l.ReturnOfLineNo)).ToList());

    [Fact]
    public async Task A_supplier_return_of_a_receipt_whose_stored_cost_is_above_the_limit_is_drafted_and_saved_again_as_it_always_was()
    {
        var warehouse = _s.Reference.DefaultWarehouseId;
        var product = await _s.NewProductAsync();
        var receipt = await _s.ReceiveAsync(warehouse, new Line(product.Id, 20m, 3m));
        await MakeLegacyAsync(receipt);

        var draft = (await _s.Supervisor.Returns.CreateAsync(receipt.Id)).Data<DocumentDto>();                       // the return handler
        var saved = (await _s.Supervisor.Documents.UpdateAsync(draft.Id, Resave(draft), draft.ConcurrencyToken)).Data<DocumentDto>(); // the line builder

        Assert.All(new[] { draft, saved }, d => Assert.Equal((DocumentType.Issue, 20m, true), (d.Type, Assert.Single(d.Lines).Qty, d.Lines[0].CostFromAverage)));
    }

    [Fact]
    public async Task A_customer_return_of_a_sale_whose_stored_cost_is_above_the_limit_is_drafted_at_that_cost_with_the_amount_capped()
    {
        var warehouse = _s.Reference.DefaultWarehouseId;
        var product = await _s.NewProductAsync();
        await _s.ReceiveAsync(warehouse, new Line(product.Id, 20m, 3m));
        var sale = await _s.IssueAsync(warehouse, new Line(product.Id, 8m));
        await MakeLegacyAsync(sale);

        var draft = (await _s.Supervisor.Returns.CreateAsync(sale.Id)).Data<DocumentDto>();

        Assert.Equal(DocumentType.Receipt, draft.Type);
        Assert.Equal(Legacy, await fixture.Database.ScalarAsync<decimal>("SELECT UnitCost FROM StockDocumentLine WHERE DocumentId = (SELECT Id FROM StockDocument WHERE PublicId = @id)", ("@id", draft.Id)));
        var saved = (await _s.Supervisor.Documents.UpdateAsync(draft.Id, Resave(draft), draft.ConcurrencyToken)).Data<DocumentDto>();
        Assert.Equal(Legacy, await fixture.Database.ScalarAsync<decimal>("SELECT UnitCost FROM StockDocumentLine WHERE DocumentId = (SELECT Id FROM StockDocument WHERE PublicId = @id)", ("@id", saved.Id)));
    }
}
