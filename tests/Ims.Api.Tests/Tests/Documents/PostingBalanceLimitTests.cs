using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// DDD-21: a posting that would take a balance past what its column holds (<c>decimal(18,4)</c>) is a 400 with the quantity sentence, never a database overflow (a 500). The unit factor is only required to be above zero, so two
/// receipt lines that each pass the line limit can add up past the column: 2 x 1,000,000,000 cartons of 99,999 pieces. The ledger and the balance stay as they were.
/// </summary>
[Collection(ApiCollection.Name)]
public class PostingBalanceLimitTests(ApiFixture fixture)
{
    private Guid Warehouse => fixture.Reference.DefaultWarehouseId;

    [Fact]
    public async Task A_receipt_that_takes_a_balance_past_the_column_is_a_400_and_writes_no_ledger_row_and_leaves_the_balance()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var product = await s.NewProductAsync(customize: b => b.WithConversion(fixture.Reference.CartonUnitId, 99_999m));
        var carton = fixture.Reference.CartonUnitId;
        var draft = await s.DraftReceiptAsync(s.Admin, Warehouse, new Line(product.Id, 1_000_000_000m, 0m, carton), new Line(product.Id, 1_000_000_000m, 0m, carton));
        var submitted = await s.SubmitAsync(s.Admin, draft);

        var refused = await s.Admin.Documents.PostAsync(submitted.Id);

        Assert.Equal(Messages.QtyTooLarge, refused.ShouldBeProblem(HttpStatusCode.BadRequest).Detail);
        Assert.Equal(0, await fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM StockLedgerEntry l JOIN Product p ON p.Id = l.ProductId WHERE p.PublicId = @p", ("@p", product.Id)));
        Assert.Equal(0m, await s.OnHandAsync(product.Id, Warehouse));
        Assert.NotEqual(DocumentStatus.Posted, (await s.GetAsync(submitted.Id)).Status);
    }
}
