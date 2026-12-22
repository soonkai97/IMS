using System.Text.Json;
using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Support.MoneyMapping;
using Ims.Api.Tests.Tests.Sales;
using Ims.Application;
using Ims.Application.Features.Sales;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using DomainMoney = Ims.Domain.Money;

namespace Ims.Api.Tests.Tests.Persistence;

/// <summary>
/// DDD-18, the spike behind <c>docs/architecture/adr-value-objects-persistence.md</c>: how a value object (<see cref="DomainMoney"/>) maps onto <c>PriceListItem.ListPrice</c> without changing the database.
/// <c>PriceListItem</c> itself is NOT changed here (that is DDD-20); <see cref="MoneyPriceListItem"/> is the entity it would become, put into the real model by <see cref="SpikeModelCustomizer"/>, and the
/// tests run the chosen mapping (a value converter, <see cref="ConverterCustomizer"/>) against the real, migrated SQL Server database and against the last committed model snapshot. The other candidate
/// (an EF complex property) is pinned too, so the reasons for not choosing it stay checkable. Each statement of the ADR that says "proved" names one of these tests.
/// </summary>
[Collection(ApiCollection.Name)]
public class ValueObjectMappingSpikeTests(ApiFixture fixture) : IAsyncLifetime
{
    private SalesScenario _s = null!;

    public async Task InitializeAsync() => _s = await SalesScenario.CreateAsync(fixture);

    // The price lists the tests make are removed, like every price-list test does: the database is shared by all test classes.
    public Task DisposeAsync() => SalesScenario.ResetAsync(fixture);

    private string Connection => fixture.Database.ConnectionString;

    private AppDbContext Chosen(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) => SpikeContext.With<ConverterCustomizer>(Connection, interceptors);

    private AppDbContext Today(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) => SpikeContext.Production(Connection, interceptors);

    // ---------- the model and the column ----------

    [Fact]
    public void The_converter_mapping_needs_no_migration_and_the_control_proves_the_check_can_fail()
    {
        using var chosen = Chosen();
        using var wrong = SpikeContext.With<WrongPrecisionCustomizer>(Connection);

        Assert.Empty(ModelFacts.MigrationOperations(chosen));
        Assert.False(chosen.Database.HasPendingModelChanges());

        // Without this the check could be blind: the same mapping on a column that is not the real one must show up as a change of the column.
        var control = Assert.Single(ModelFacts.MigrationOperations(wrong));
        Assert.Equal("ListPrice", Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.AlterColumnOperation>(control).Name);
    }

    [Fact]
    public void The_converter_mapping_gives_the_table_exactly_the_columns_index_check_and_keys_it_has_today()
    {
        using var chosen = Chosen();
        using var today = Today();

        var facts = ModelFacts.TableFacts(chosen, "PriceListItem");

        Assert.Equal(ModelFacts.TableFacts(today, "PriceListItem"), facts);
        Assert.Contains("column ListPrice decimal(18,2) null=False default= computed= rowversion=False", facts);
        Assert.Contains(facts, f => f.StartsWith("index IX_PriceListItem_PriceListId_ProductId_UomId on (PriceListId, ProductId, UomId) unique=True", StringComparison.Ordinal) && f.EndsWith("include=(ListPrice)", StringComparison.Ordinal));
        Assert.Contains("check CK_PriceListItem_ListPrice: [ListPrice] > 0", facts);
    }

    [Fact]
    public void The_converter_mapping_writes_the_same_text_into_the_model_snapshot_as_the_committed_one_so_it_stays_byte_identical()
    {
        using var chosen = Chosen();
        using var today = Today();

        var spike = ModelFacts.SnapshotBlock(chosen, chosen.GetService<IDesignTimeModel>().Model, typeof(MoneyPriceListItem).FullName!, "Ims.Domain.PriceListItem");
        var snapshot = ModelFacts.SnapshotBlock(today, ModelFacts.CommittedSnapshot(today), "Ims.Domain.PriceListItem", "Ims.Domain.PriceListItem");

        Assert.Equal(snapshot, spike);
        Assert.Contains("b.Property<decimal>(\"ListPrice\")", spike); // the provider type: the snapshot never names the value object
    }

    // ---------- the alternative: an EF complex property ----------

    [Fact]
    public void A_complex_property_cannot_keep_the_price_in_the_include_list_of_the_unique_index_so_the_model_does_not_build()
    {
        using var complex = SpikeContext.With<ComplexPropertyCustomizer>(Connection);

        var refused = Assert.Throws<InvalidOperationException>(() => complex.Database.HasPendingModelChanges());

        Assert.Contains("ListPrice.Value", refused.Message);
        Assert.Contains("was not found", refused.Message);
    }

    [Fact]
    public void A_complex_property_with_the_index_as_EF_allows_it_needs_a_migration_and_changes_the_snapshot_text()
    {
        using var complex = SpikeContext.With<ComplexPropertyWithoutTheIncludeCustomizer>(Connection);
        using var today = Today();

        Assert.True(complex.Database.HasPendingModelChanges());
        var operations = ModelFacts.MigrationOperations(complex);
        Assert.Contains(operations, o => o is Microsoft.EntityFrameworkCore.Migrations.Operations.DropIndexOperation { Name: "IX_PriceListItem_PriceListId_ProductId_UomId" });

        var block = ModelFacts.SnapshotBlock(complex, complex.GetService<IDesignTimeModel>().Model, typeof(MoneyPriceListItem).FullName!, "Ims.Domain.PriceListItem");
        Assert.NotEqual(ModelFacts.SnapshotBlock(today, ModelFacts.CommittedSnapshot(today), "Ims.Domain.PriceListItem", "Ims.Domain.PriceListItem"), block);
        Assert.Contains("ComplexProperty", block);
    }

    // ---------- the round trip through real SQL Server ----------

    private sealed record Seeded(int ListId, int ProductId, int UomId, int OtherProductId, int OtherUomId);

    private async Task<Seeded> SeedAsync(decimal price)
    {
        var product = await _s.NewProductAsync();
        var other = await _s.NewProductAsync();
        var list = await _s.NewListAsync(_s.List().Default().WithItem(product.Id, price));
        var listId = await fixture.Database.ScalarAsync<int>("SELECT Id FROM PriceList WHERE PublicId = @id", ("@id", list.Id));
        var productId = await fixture.Database.ScalarAsync<int>("SELECT Id FROM Product WHERE PublicId = @id", ("@id", product.Id));
        var otherId = await fixture.Database.ScalarAsync<int>("SELECT Id FROM Product WHERE PublicId = @id", ("@id", other.Id));
        return new Seeded(listId, productId, await fixture.Database.ScalarAsync<int>("SELECT BaseUomId FROM Product WHERE Id = @id", ("@id", productId)),
            otherId, await fixture.Database.ScalarAsync<int>("SELECT BaseUomId FROM Product WHERE Id = @id", ("@id", otherId)));
    }

    private Task<string> ColumnTextAsync(int listId, int productId) =>
        fixture.Database.ScalarAsync<string>("SELECT CAST(ListPrice AS varchar(40)) FROM PriceListItem WHERE PriceListId = @l AND ProductId = @p", ("@l", listId), ("@p", productId));

    private static int Scale(decimal value) => (decimal.GetBits(value)[3] >> 16) & 0xFF;

    [Theory]
    [InlineData("0.01", "0.01")]
    [InlineData("12.5", "12.50")]
    [InlineData("12.50", "12.50")]
    [InlineData("100", "100.00")]
    [InlineData("999999999.99", "999999999.99")]
    public async Task A_price_read_through_the_converter_is_the_stored_value_with_two_places(string price, string column)
    {
        var seeded = await SeedAsync(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture));
        await using var db = Chosen();

        var item = await db.Set<MoneyPriceListItem>().AsNoTracking().SingleAsync(i => i.PriceListId == seeded.ListId);

        Assert.Equal(column, await ColumnTextAsync(seeded.ListId, seeded.ProductId));
        Assert.Equal(column, item.ListPrice.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(2, Scale(item.ListPrice.Value));
        Assert.Equal(DomainMoney.Rounded(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture)), item.ListPrice);
    }

    [Fact]
    public async Task A_price_saved_through_the_converter_lands_in_the_same_column_and_a_change_is_one_update_that_moves_the_row_version()
    {
        var seeded = await SeedAsync(10m);
        var log = new SqlStatementLog();
        await using (var db = Chosen(log))
        {
            db.Add(MoneyPriceListItem.Create(seeded.ListId, seeded.OtherProductId, seeded.OtherUomId, DomainMoney.Rounded(7.5m)));
            await db.SaveChangesAsync();
        }
        Assert.Equal("7.50", await ColumnTextAsync(seeded.ListId, seeded.OtherProductId));
        var before = await fixture.Database.ScalarAsync<string>("SELECT CONVERT(varchar(40), ROW_VERSION, 1) FROM PriceListItem WHERE PriceListId = @l AND ProductId = @p", ("@l", seeded.ListId), ("@p", seeded.OtherProductId));

        await using (var db = Chosen(log))
        {
            var item = await db.Set<MoneyPriceListItem>().SingleAsync(i => i.PriceListId == seeded.ListId && i.ProductId == seeded.OtherProductId);
            item.Reprice(DomainMoney.Rounded(7.50m));                       // the same amount (7.5 and 7.50 are one DomainMoney)
            Assert.Equal(EntityState.Unchanged, db.Entry(item).State);
            log.Clear();
            Assert.Equal(0, await db.SaveChangesAsync());
            Assert.Equal(0, log.WriteCount);

            item.Reprice(DomainMoney.Rounded(8.25m));
            Assert.Equal(EntityState.Modified, db.Entry(item).State);
            Assert.Contains(nameof(MoneyPriceListItem.ListPrice), db.Entry(item).Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name));
            log.Clear();
            await db.SaveChangesAsync();
            Assert.Equal(1, log.WriteCount);
        }

        Assert.Equal("8.25", await ColumnTextAsync(seeded.ListId, seeded.OtherProductId));
        Assert.NotEqual(before, await fixture.Database.ScalarAsync<string>("SELECT CONVERT(varchar(40), ROW_VERSION, 1) FROM PriceListItem WHERE PriceListId = @l AND ProductId = @p", ("@l", seeded.ListId), ("@p", seeded.OtherProductId)));
    }

    // ---------- the queries the application runs ----------

    [Fact]
    public async Task The_price_lookup_statement_is_the_same_text_with_the_converter_as_without_it()
    {
        var seeded = await SeedAsync(4m);
        var productIds = new List<int> { seeded.ProductId, seeded.OtherProductId };
        var listId = seeded.ListId;
        await using var chosen = Chosen();
        await using var today = Today();

        var spec = SpecificationEvaluator.Default.GetQuery(today.Set<PriceListItem>(), new PriceListItemPricesSpec(listId, productIds));
        var withDecimal = today.Set<PriceListItem>().Where(i => i.PriceListId == listId && productIds.Contains(i.ProductId)).AsNoTracking().Select(i => new PriceListItemPrice(i.ProductId, i.UomId, i.ListPrice.Value));
        // The row type of the lookup keeps its decimal (the wire and the callers do not change): the member is read from the object the converter made, in the last Select, which EF runs on the client.
        var withMoney = chosen.Set<MoneyPriceListItem>().Where(i => i.PriceListId == listId && productIds.Contains(i.ProductId)).AsNoTracking().Select(i => new PriceListItemPrice(i.ProductId, i.UomId, i.ListPrice.Value));

        Assert.Equal(ModelFacts.Statement(spec), ModelFacts.Statement(withDecimal)); // the hand-written query is the specification's
        Assert.Equal(ModelFacts.Statement(withDecimal), ModelFacts.Statement(withMoney));
        Assert.Contains("[p].[ListPrice]", ModelFacts.Statement(withMoney));

        var row = Assert.Single(await withMoney.ToListAsync());
        Assert.Equal(new PriceListItemPrice(seeded.ProductId, seeded.UomId, 4m), row);
        Assert.Equal(2, Scale(row.ListPrice));
    }

    [Fact]
    public async Task The_statement_that_reads_a_list_with_its_products_and_units_is_the_same_text_with_the_converter_as_without_it()
    {
        var seeded = await SeedAsync(4m);
        var listId = seeded.ListId;
        await using var chosen = Chosen();
        await using var today = Today();

        var withDecimal = today.Set<PriceListItem>().Where(i => i.PriceListId == listId).Include(i => i.Product).Include(i => i.Uom).AsNoTracking();
        var withMoney = chosen.Set<MoneyPriceListItem>().Where(i => i.PriceListId == listId).Include(i => i.Product).Include(i => i.Uom).AsNoTracking();

        Assert.Equal(ModelFacts.Statement(withDecimal), ModelFacts.Statement(withMoney));
        var item = Assert.Single(await withMoney.ToListAsync());
        Assert.Equal(DomainMoney.Rounded(4m), item.ListPrice);
    }

    [Fact]
    public async Task The_price_list_label_reader_never_touches_the_price_list_item_table_so_the_converter_cannot_reach_it()
    {
        var seeded = await SeedAsync(4m);
        var onChosen = new SqlStatementLog();
        var onToday = new SqlStatementLog();
        await using var chosen = Chosen(onChosen);
        await using var today = Today(onToday);

        var a = await new EfPriceListLabelReader(chosen).ReadAsync([seeded.ProductId], [seeded.UomId], CancellationToken.None);
        var b = await new EfPriceListLabelReader(today).ReadAsync([seeded.ProductId], [seeded.UomId], CancellationToken.None);

        Assert.Equal(b.Skus, a.Skus);
        Assert.Equal(b.UomCodes, a.UomCodes);
        Assert.Equal(onToday.Texts, onChosen.Texts);
        // The reader reads a product's SKU and a unit's code: no statement names the price list item table or its price, so there is nothing for a converter on the price to change.
        Assert.NotEmpty(onChosen.Texts);
        Assert.DoesNotContain(onChosen.Texts, t => t.Contains("PriceListItem", StringComparison.Ordinal) || t.Contains("ListPrice", StringComparison.Ordinal));
    }

    [Fact]
    public void What_translates_with_a_converter_and_what_does_not()
    {
        using var db = Chosen();
        var items = db.Set<MoneyPriceListItem>().AsNoTracking();
        var ten = DomainMoney.Rounded(10m);
        var wanted = new List<DomainMoney> { ten, DomainMoney.Rounded(20m) };

        // Translates: the column is compared, sorted, searched and aggregated as the decimal it is.
        Assert.Contains("ORDER BY [p].[ListPrice]", ModelFacts.Statement(items.OrderBy(i => i.ListPrice)));
        Assert.Contains("[p].[ListPrice] = @p", ModelFacts.Statement(items.Where(i => i.ListPrice == ten)));
        Assert.Contains("[p].[ListPrice] IN", ModelFacts.Statement(items.Where(i => wanted.Contains(i.ListPrice))));
        Assert.Contains("MAX([p].[ListPrice])", ModelFacts.Statement(items.GroupBy(i => i.PriceListId).Select(g => g.Max(i => i.ListPrice))));
        Assert.Contains("[p].[ListPrice] > @p", ModelFacts.Statement(items.Where(i => i.ListPrice > ten))); // the comparison operator of the struct becomes the SQL comparison of the column

        // Does not: a MEMBER of the value object cannot be turned into SQL, so no sum and no arithmetic on the converted property (a sum needs the decimal: .Value).
        Assert.Throws<InvalidOperationException>(() => ModelFacts.Statement(items.GroupBy(i => i.PriceListId).Select(g => g.Sum(i => i.ListPrice.Value))));
        Assert.Throws<InvalidOperationException>(() => ModelFacts.Statement(items.Where(i => i.ListPrice.Value > 10m)));
    }

    [Fact]
    public async Task A_comparison_an_order_a_contains_and_a_maximum_on_the_converted_property_answer_like_the_decimal_column()
    {
        var seeded = await SeedAsync(4m);
        await using (var add = Chosen())
        {
            add.Add(MoneyPriceListItem.Create(seeded.ListId, seeded.OtherProductId, seeded.OtherUomId, DomainMoney.Rounded(9.5m))); // a second row at another price, so an order and a maximum have something to decide
            await add.SaveChangesAsync();
        }
        await using var db = Chosen();
        var items = db.Set<MoneyPriceListItem>().AsNoTracking().Where(i => i.PriceListId == seeded.ListId);
        var three = DomainMoney.Rounded(3m);
        var five = DomainMoney.Rounded(5m);
        var wanted = new List<DomainMoney> { DomainMoney.Rounded(9.50m), DomainMoney.Rounded(1m) };

        Assert.Equal(2, await items.CountAsync(i => i.ListPrice > three));
        Assert.Equal(1, await items.CountAsync(i => i.ListPrice > five));
        Assert.Equal(0, await items.CountAsync(i => i.ListPrice > DomainMoney.Rounded(10m)));
        Assert.Equal(1, await items.CountAsync(i => i.ListPrice == DomainMoney.Rounded(4.00m)));
        Assert.Equal([DomainMoney.Rounded(4m), DomainMoney.Rounded(9.5m)], (await items.OrderBy(i => i.ListPrice).ToListAsync()).Select(i => i.ListPrice));
        Assert.Equal([DomainMoney.Rounded(9.5m), DomainMoney.Rounded(4m)], (await items.OrderByDescending(i => i.ListPrice).ToListAsync()).Select(i => i.ListPrice));
        Assert.Equal(seeded.OtherProductId, await items.Where(i => wanted.Contains(i.ListPrice)).Select(i => i.ProductId).SingleAsync()); // Contains over a list of the value object, executed
        Assert.Equal(DomainMoney.Rounded(9.5m), await items.MaxAsync(i => i.ListPrice));
    }

    [Fact]
    public void A_parameter_that_is_sent_as_another_type_shows_in_the_statement()
    {
        var ten = DomainMoney.Rounded(10m);
        using var chosen = Chosen();
        using var wrong = SpikeContext.With<WrongPrecisionCustomizer>(Connection);

        var onChosen = ModelFacts.Statement(chosen.Set<MoneyPriceListItem>().Where(i => i.ListPrice == ten));
        var onWrong = ModelFacts.Statement(wrong.Set<MoneyPriceListItem>().Where(i => i.ListPrice == ten));

        Assert.Contains("DECLARE @p decimal(18,2);", onChosen);
        Assert.Contains("DECLARE @p decimal(18,4);", onWrong);
        Assert.NotEqual(onChosen, onWrong);
    }

    // ---------- the audit payload ----------

    [Fact]
    public async Task The_row_audit_must_write_the_column_value_not_the_object_so_a_payload_keeps_its_shape_and_the_scrubber_still_withholds_by_name()
    {
        var seeded = await SeedAsync(12.5m);
        await using var db = Chosen();
        var entry = db.Entry(await db.Set<MoneyPriceListItem>().SingleAsync(i => i.PriceListId == seeded.ListId));
        var property = entry.Property(nameof(MoneyPriceListItem.ListPrice));
        var audit = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never }; // the options of AppDbContext's row audit

        // What the row audit reads today for any property (AppDbContext.CollectAudit: Property.CurrentValue) is the object ...
        var asObject = JsonSerializer.Serialize(new Dictionary<string, object?> { [property.Metadata.Name] = property.CurrentValue }, audit);
        // ... and what the column holds, and every audit row written so far holds, is what the converter says to the provider.
        var asColumn = JsonSerializer.Serialize(new Dictionary<string, object?> { [property.Metadata.Name] = property.Metadata.GetValueConverter()!.ConvertToProvider(property.CurrentValue) }, audit);

        Assert.Equal("""{"ListPrice":12.50}""", asColumn);
        Assert.StartsWith("""{"ListPrice":{"Value":12.50,""", asObject); // a nested object: a different payload, so DDD-19 serializes the provider value
        Assert.NotEqual(asColumn, asObject);

        // The scrubber works by the NAME of a key and the tag stays on the property of the same name, so a value object changes nothing there: the key is withheld as before, in either shape.
        Assert.Equal(DomainPermissionsOfListPrice, AuditPayloadScrubber.RestrictedNames["ListPrice"]);
        foreach (var payload in new[] { asColumn, asObject })
        {
            Assert.Equal("{}", AuditPayloadScrubber.Scrub(payload, _ => false));
            Assert.Equal(payload, AuditPayloadScrubber.Scrub(payload, p => p == Permissions.PricelistManage));
        }
    }

    private static readonly string[] DomainPermissionsOfListPrice = [Permissions.PricelistManage];
}
