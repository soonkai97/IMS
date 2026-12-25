using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application.Features.Documents;
using Ims.Domain;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// The sentence an entered quantity gets is the same on create and on save again, whichever of the request validator and the domain judges it (DDD-22 moved the check to the value object the line builder makes): a fifth decimal is
/// the validator's "too large or too many decimal places" (never the domain's "smaller than the smallest step"), and a quantity that rounds to nothing in the base unit is the domain's "smallest step". These answers were pinned on <c>main</c> first.
/// </summary>
[Collection(ApiCollection.Name)]
public class EnteredQuantityAnswerTests(ApiFixture fixture)
{
    private Guid Warehouse => fixture.Reference.DefaultWarehouseId;

    [Fact]
    public async Task A_fifth_decimal_is_the_validators_answer_on_create_and_on_save_again()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var product = await s.NewProductAsync();
        var draft = await s.DraftReceiptAsync(s.Admin, Warehouse, new Line(product.Id, 1m, 1m));

        var created = (await s.Admin.Documents.CreateReceiptAsync(new DocumentBuilder(Warehouse).WithLines(new Line(product.Id, 0.00001m, 1m)).Build())).ShouldBeProblem(HttpStatusCode.BadRequest);
        var saved = (await s.Admin.Documents.UpdateAsync(draft.Id, new DocumentSaveRequest(Warehouse, null, null, null, [new DocumentLineInput(product.Id, 0.00001m, null, 1m, null)]), draft.ConcurrencyToken)).ShouldBeProblem(HttpStatusCode.BadRequest);

        Assert.All(new[] { created, saved }, problem =>
        {
            Assert.Equal([Messages.QtyTooLarge], problem.ErrorsFor("lines[0].qty"));
            Assert.Equal(Messages.QtyTooLarge, problem.Detail);
        });
    }

    [Fact]
    public async Task A_quantity_that_is_nothing_in_the_base_unit_is_the_domains_smallest_step_on_create_and_on_save_again()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var tiny = await s.NewProductAsync(customize: b => b.WithConversion(fixture.Reference.CartonUnitId, 0.001m)); // 0.0001 of a carton is 0.0000001 piece: nothing
        var draft = await s.DraftReceiptAsync(s.Admin, Warehouse, new Line(tiny.Id, 1m, 1m));

        var created = (await s.Admin.Documents.CreateReceiptAsync(new DocumentBuilder(Warehouse).WithLines(new Line(tiny.Id, 0.0001m, 1m, fixture.Reference.CartonUnitId)).Build())).ShouldBeProblem(HttpStatusCode.BadRequest);
        var saved = (await s.Admin.Documents.UpdateAsync(draft.Id, new DocumentSaveRequest(Warehouse, null, null, null, [new DocumentLineInput(tiny.Id, 0.0001m, fixture.Reference.CartonUnitId, 1m, null)]), draft.ConcurrencyToken)).ShouldBeProblem(HttpStatusCode.BadRequest);

        Assert.All(new[] { created, saved }, problem => Assert.Equal(Messages.QtyTooSmall, problem.Detail));
    }

    [Fact]
    public async Task An_inactive_product_with_a_zero_quantity_is_the_validators_zero_quantity_answer_not_the_products()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var product = await s.NewProductAsync();
        await fixture.Database.ExecuteAsync("UPDATE Product SET IsActive = 0 WHERE PublicId = @id", ("@id", product.Id));

        var problem = (await s.Admin.Documents.CreateReceiptAsync(new DocumentBuilder(Warehouse).WithLines(new Line(product.Id, 0m, 1m)).Build())).ShouldBeProblem(HttpStatusCode.BadRequest);

        Assert.Equal(Messages.QtyPositive, problem.Detail); // the request is judged before the product is loaded, as on main
    }

    [Fact]
    public async Task An_inactive_product_with_a_cost_of_a_fraction_of_a_cent_is_the_cost_answer_not_the_products()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var product = await s.NewProductAsync();
        await fixture.Database.ExecuteAsync("UPDATE Product SET IsActive = 0 WHERE PublicId = @id", ("@id", product.Id));

        var problem = (await s.Admin.Documents.CreateReceiptAsync(new DocumentBuilder(Warehouse).WithLines(new Line(product.Id, 1m, 12.505m)).Build())).ShouldBeProblem(HttpStatusCode.BadRequest);

        Assert.Equal(Messages.CostTooPrecise, problem.Detail); // the costs are judged before the products are loaded, as on main
    }

    [Fact]
    public async Task An_inactive_product_with_a_good_quantity_and_cost_is_named()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var product = await s.NewProductAsync();
        await fixture.Database.ExecuteAsync("UPDATE Product SET IsActive = 0 WHERE PublicId = @id", ("@id", product.Id));

        var problem = (await s.Admin.Documents.CreateReceiptAsync(new DocumentBuilder(Warehouse).WithLines(new Line(product.Id, 1m, 1m)).Build())).ShouldBeProblem(HttpStatusCode.BadRequest);

        Assert.Equal(Messages.ProductInactive(product.Sku), problem.Detail);
    }
}
