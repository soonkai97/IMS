using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Application.Features.Catalog;
using Ims.Application.Features.Import;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.MasterData;

/// <summary>
/// What a product save did before products had a concurrency token, and must go on doing: an identical save changes no row, a barcode or conversion edit writes the audit rows of those children only,
/// a taken SKU or barcode is a 409 with its own sentence and no code, and the import adds barcodes to a product without a token. Green on <c>main</c> first.
/// </summary>
[Collection(ApiCollection.Name)]
public class ProductSaveKeepsTests(ApiFixture fixture)
{
    private ReferenceData Ref => fixture.Reference;

    /// <summary>Every row of the product (itself, barcodes, conversions; deleted ones too) with its key and row version.</summary>
    private async Task<List<string>> RowsAsync(Guid id)
    {
        const string sql = """
            DECLARE @key int = (SELECT Id FROM Product WHERE PublicId = @id);
            SELECT CONCAT('P', Id, ':', CONVERT(varchar(20), CAST(ROW_VERSION AS binary(8)), 1)) FROM Product WHERE Id = @key
            UNION ALL SELECT CONCAT('B', Id, ':', CONVERT(varchar(20), CAST(ROW_VERSION AS binary(8)), 1)) FROM ProductBarcode WHERE ProductId = @key
            UNION ALL SELECT CONCAT('C', Id, ':', CONVERT(varchar(20), CAST(ROW_VERSION AS binary(8)), 1)) FROM UomConversion WHERE ProductId = @key
            """;
        return [.. (await StringsAsync(sql, "@id", id)).Order(StringComparer.Ordinal)];
    }

    private async Task<List<string>> StringsAsync(string sql, string name, object value)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue(name, value);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(reader.GetString(0));
        return rows;
    }

    [Fact]
    public async Task An_identical_save_keeps_every_row_and_its_row_version()
    {
        var admin = await fixture.AsAsync(Roles.Admin);
        var product = await new ProductBuilder(Ref).WithSafetyStock(2.5m).WithBarcodes(Unique.Barcode(), Unique.Barcode()).WithConversion(Ref.CartonUnitId, 12m).CreateAsync(admin);
        var before = await RowsAsync(product.Id);

        (await admin.Products.UpdateAsync(product.Id, ProductBuilder.From(Ref, product).Build())).ShouldBeOk();

        Assert.Equal(4, before.Count);
        Assert.Equal(before, await RowsAsync(product.Id));
    }

    [Fact]
    public async Task A_save_that_changes_only_barcodes_or_conversions_audits_those_rows_and_not_the_product()
    {
        var admin = await fixture.AsAsync(Roles.Admin);
        var product = await new ProductBuilder(Ref).WithBarcodes(Unique.Barcode()).CreateAsync(admin);
        var last = await fixture.Database.ScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM AuditLogs");

        (await admin.Products.UpdateAsync(product.Id, ProductBuilder.From(Ref, product).WithBarcodes(Unique.Barcode()).WithConversion(Ref.CartonUnitId, 12m).Build())).ShouldBeOk();

        var rows = await StringsAsync("SELECT EntityType + N' ' + Action FROM AuditLogs WHERE Id > @last", "@last", last);
        Assert.Equal(["ProductBarcode created", "ProductBarcode deleted", "UomConversion created"], rows.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_taken_sku_and_a_taken_barcode_are_409_with_their_own_sentence_and_no_code()
    {
        var admin = await fixture.AsAsync(Roles.Admin);
        var barcode = Unique.Barcode();
        var owner = await new ProductBuilder(Ref).WithBarcodes(barcode).CreateAsync(admin);
        var product = await new ProductBuilder(Ref).CreateAsync(admin);

        var sku = (await admin.Products.UpdateAsync(product.Id, ProductBuilder.From(Ref, product).WithSku(owner.Sku).Build())).ShouldBeProblem(HttpStatusCode.Conflict);
        var code = (await admin.Products.UpdateAsync(product.Id, ProductBuilder.From(Ref, product).WithBarcodes(barcode).Build())).ShouldBeProblem(HttpStatusCode.Conflict);

        Assert.Equal((Messages.SkuExists(owner.Sku), null), (sku.Detail, sku.Code));
        Assert.Equal((Messages.BarcodeTaken(barcode), null), (code.Detail, code.Code));
    }

    [Fact]
    public async Task An_import_adds_a_barcode_to_a_product_and_the_same_file_again_changes_no_row()
    {
        var admin = await fixture.AsAsync(Roles.Admin);
        var kept = Unique.Barcode();
        var added = Unique.Barcode();
        var product = await new ProductBuilder(Ref).WithBarcodes(kept).WithConversion(Ref.CartonUnitId, 12m).CreateAsync(admin);
        var file = Xlsx.Create("Products", ["SKU", "Name", "Category", "Unit", "SafetyStock", "Barcodes"], [product.Sku, product.Name, "General", "PCS", 0, added]);

        var first = (await admin.Import.ProductsAsync(file, commit: true)).Data<ImportResult>();
        var rows = await RowsAsync(product.Id);
        var again = (await admin.Import.ProductsAsync(file, commit: true)).Data<ImportResult>();

        Assert.Equal((0, 1, 0, 1), (first.Created, first.Updated, again.Created, again.Updated));
        Assert.Equal(rows, await RowsAsync(product.Id));
        var read = (await admin.Products.GetAsync(product.Id)).Data<ProductDto>();
        Assert.Equal(new[] { kept, added }.Order(), read.Barcodes.Order());
        Assert.Equal(12m, Assert.Single(read.Conversions).Factor);
    }
}
