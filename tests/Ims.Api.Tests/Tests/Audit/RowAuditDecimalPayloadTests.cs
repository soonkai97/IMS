using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ardalis.Specification.EntityFrameworkCore;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Tests.PublicIds;
using Ims.Application.Features.Catalog;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Ims.Api.Tests.Tests.Audit;

/// <summary>
/// DDD-19 first test, written on <c>main</c> and green there: the TEXT of every audited decimal in a row-audit payload. The row audit prints a decimal at the scale it has in memory: what a caller entered
/// (12, 12.5 and 12.50 are three different texts) in the after-image, and what the column holds (<c>1000.00</c>, <c>7.0000</c>, <c>12.000000</c>) in the before-image of a loaded row. A property that becomes
/// a value object (<c>Money</c>, <c>Quantity</c>, <c>ConversionFactor</c>, DDD-19 to DDD-22) must keep every one of these texts, so this class is the net for each of them.
/// The audited decimals are <c>ApprovalRule.AmountThreshold</c> and <c>QtyThreshold</c>, <c>Product.SafetyStock</c> and <c>UomConversion.Factor</c>. Real SQL Server, a throw-away database.
/// </summary>
public class RowAuditDecimalPayloadTests(PublicIdDatabase fixture) : IClassFixture<PublicIdDatabase>
{
    private static readonly DateTime At = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
    private readonly FixedUser _actor = new(1, Unique.Username("auditor"));

    private AppDbContext Db() => fixture.NewContext(user: _actor, clock: new FrozenClock(At));

    private async Task<List<AuditLog>> RowsAsync(string entityType, string entityId)
    {
        await using var db = fixture.NewContext();
        return await db.Set<AuditLog>().Where(a => a.EntityType == entityType && a.EntityId == entityId).OrderBy(a => a.Id).ToListAsync();
    }

    /// <summary>The characters of a key's value in a payload, exactly as they were written: <c>12.50</c>, <c>null</c>, <c>"Issue"</c>. Null when the key is not in the payload.</summary>
    private static string? Raw(string? payload, string key)
    {
        var match = Regex.Match(payload ?? "", "\"" + key + "\":([^,}]+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static decimal D(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    // ---------- ApprovalRule.AmountThreshold and QtyThreshold ----------

    public static TheoryData<string, string, string, string> RuleTexts => new()
    {
        { "12", "5", "12", "5" },
        { "12.5", "5.5", "12.5", "5.5" },
        { "12.50", "5.50", "12.50", "5.50" },
        { "1000", "0.0001", "1000", "0.0001" },
        { "12", "1.23456", "12", "1.23456" },   // a fifth decimal is accepted and printed as entered (the column keeps 1.2346): why QtyThreshold is not a Quantity yet, ADR section 10
    };

    [Theory]
    [MemberData(nameof(RuleTexts))]
    public async Task A_new_rule_prints_both_thresholds_as_they_were_entered(string amount, string qty, string amountText, string qtyText)
    {
        await using var db = Db();
        var rule = ApprovalRule.Create(DocumentType.Issue, D(amount), D(qty), ApproverTier.Standard);
        db.Add(rule);
        await db.SaveChangesAsync();

        var row = Assert.Single(await RowsAsync(nameof(ApprovalRule), rule.PublicId.ToString()));

        Assert.Equal(AuditActions.RowCreated, row.Action);
        Assert.Null(row.Before);
        Assert.Equal(amountText, Raw(row.After, "AmountThreshold"));
        Assert.Equal(qtyText, Raw(row.After, "QtyThreshold"));
    }

    [Fact]
    public async Task A_rule_without_a_threshold_prints_null()
    {
        await using var db = Db();
        var rule = ApprovalRule.Create(DocumentType.Receipt, null, 8m, ApproverTier.Large);
        db.Add(rule);
        await db.SaveChangesAsync();

        var row = Assert.Single(await RowsAsync(nameof(ApprovalRule), rule.PublicId.ToString()));

        Assert.Equal("null", Raw(row.After, "AmountThreshold"));
        Assert.Equal("8", Raw(row.After, "QtyThreshold"));
    }

    [Theory]
    [MemberData(nameof(RuleTexts))]
    public async Task A_changed_rule_prints_the_before_image_as_the_column_holds_it_and_the_after_image_as_entered(string amount, string qty, string amountText, string qtyText)
    {
        Guid id;
        await using (var create = Db())
        {
            var rule = ApprovalRule.Create(DocumentType.Issue, 2000m, 7m, ApproverTier.Standard);
            create.Add(rule);
            await create.SaveChangesAsync();
            id = rule.PublicId;
        }

        await using (var edit = Db())
        {
            var rule = await edit.Set<ApprovalRule>().SingleAsync(r => r.PublicId == id);
            rule.Update(DocumentType.Issue, D(amount), D(qty), ApproverTier.Standard, true);
            await edit.SaveChangesAsync();
        }

        var rows = await RowsAsync(nameof(ApprovalRule), id.ToString());
        var update = Assert.Single(rows, r => r.Action == AuditActions.RowUpdated);
        Assert.Equal("2000.00", Raw(update.Before, "AmountThreshold")); // decimal(18,2)
        Assert.Equal("7.0000", Raw(update.Before, "QtyThreshold"));     // decimal(18,4)
        Assert.Equal(amountText, Raw(update.After, "AmountThreshold"));
        Assert.Equal(qtyText, Raw(update.After, "QtyThreshold"));
    }

    [Fact]
    public async Task Another_scale_of_the_same_threshold_is_no_change_and_writes_no_row()
    {
        Guid id;
        await using (var create = Db())
        {
            var rule = ApprovalRule.Create(DocumentType.Issue, 2000m, 7m, ApproverTier.Standard);
            create.Add(rule);
            await create.SaveChangesAsync();
            id = rule.PublicId;
        }

        await using (var edit = Db())
        {
            var rule = await edit.Set<ApprovalRule>().SingleAsync(r => r.PublicId == id);
            rule.Update(DocumentType.Issue, 2000.00m, 7.0m, ApproverTier.Standard, true);
            await edit.SaveChangesAsync();
        }

        Assert.Equal([AuditActions.RowCreated], (await RowsAsync(nameof(ApprovalRule), id.ToString())).Select(r => r.Action));
    }

    [Fact]
    public async Task A_deleted_rule_prints_its_thresholds_as_the_column_holds_them()
    {
        Guid id;
        await using (var create = Db())
        {
            var rule = ApprovalRule.Create(DocumentType.Issue, 12.5m, 5.5m, ApproverTier.Standard);
            create.Add(rule);
            await create.SaveChangesAsync();
            id = rule.PublicId;
        }

        await using (var delete = Db())
        {
            delete.Remove(await delete.Set<ApprovalRule>().SingleAsync(r => r.PublicId == id));
            await delete.SaveChangesAsync();
        }

        var row = Assert.Single(await RowsAsync(nameof(ApprovalRule), id.ToString()), r => r.Action == AuditActions.RowDeleted);
        Assert.Equal("12.50", Raw(row.Before, "AmountThreshold"));
        Assert.Equal("5.5000", Raw(row.Before, "QtyThreshold"));
        Assert.Null(row.After);
    }

    // ---------- Product.SafetyStock ----------

    public static TheoryData<string> SafetyStockTexts => ["0", "5", "5.5", "5.50", "0.0001", "12.1234"];

    private async Task<(Product Product, Uom Base)> NewProductAsync(decimal safetyStock)
    {
        await using var db = Db();
        var category = Category.Create(Unique.Name("Cat"));
        var unit = Uom.Create(Unique.Code("U"));
        db.AddRange(category, unit);
        await db.SaveChangesAsync();
        var product = Product.Create(Unique.Sku(), Unique.Name("Product"), category, unit, safetyStock);
        db.Add(product);
        await db.SaveChangesAsync();
        return (product, unit);
    }

    [Theory]
    [MemberData(nameof(SafetyStockTexts))]
    public async Task A_new_product_prints_the_safety_stock_as_it_was_entered(string safety)
    {
        var (product, _) = await NewProductAsync(D(safety));

        var row = Assert.Single(await RowsAsync(nameof(Product), product.PublicId.ToString()));

        Assert.Equal(safety, Raw(row.After, "SafetyStock"));
    }

    [Theory]
    [MemberData(nameof(SafetyStockTexts))]
    public async Task A_product_update_prints_the_before_image_as_the_column_holds_it_and_the_after_image_as_entered(string safety)
    {
        var (product, _) = await NewProductAsync(9m);

        await using (var edit = Db())
        {
            var loaded = await edit.Set<Product>().Include(p => p.Category).SingleAsync(p => p.Id == product.Id);
            loaded.Update(loaded.Sku, loaded.Name, loaded.Category, D(safety), loaded.IsActive);
            await edit.SaveChangesAsync();
        }

        var update = Assert.Single(await RowsAsync(nameof(Product), product.PublicId.ToString()), r => r.Action == AuditActions.RowUpdated);
        Assert.Equal("9.0000", Raw(update.Before, "SafetyStock")); // decimal(18,4)
        Assert.Equal(safety, Raw(update.After, "SafetyStock"));
    }

    // ---------- UomConversion.Factor ----------

    public static TheoryData<string> FactorTexts => ["12", "12.5", "12.50", "0.000001", "12.1234567"];

    [Theory]
    [MemberData(nameof(FactorTexts))]
    public async Task A_new_conversion_prints_the_factor_as_it_was_entered(string factor)
    {
        var (product, unit, box) = await ProductWithConversionAsync(D(factor));

        var conversion = await ConversionIdAsync(product.Id);
        var row = Assert.Single(await RowsAsync(nameof(UomConversion), conversion.ToString()));

        Assert.Equal(AuditActions.RowCreated, row.Action);
        Assert.Equal(factor, Raw(row.After, "Factor"));
        Assert.NotEqual(unit.Id, box.Id);
    }

    [Theory]
    [InlineData("15", "15")]
    [InlineData("15.5", "15.5")]
    [InlineData("15.50", "15.50")]
    [InlineData("15.1234567", "15.1234567")]
    public async Task A_changed_conversion_prints_the_before_image_as_the_column_holds_it_and_the_after_image_as_entered(string factor, string text)
    {
        var (product, unit, box) = await ProductWithConversionAsync(12m);
        var conversion = await ConversionIdAsync(product.Id);

        await using (var edit = Db())
        {
            var loaded = await edit.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.Id == product.Id);
            loaded.SetConversions([new ConversionDefinition(box.Id, unit.Id, D(factor))]);
            await edit.SaveChangesAsync();
        }

        var update = Assert.Single(await RowsAsync(nameof(UomConversion), conversion.ToString()), r => r.Action == AuditActions.RowUpdated);
        Assert.Equal("12.000000", Raw(update.Before, "Factor")); // decimal(18,6)
        Assert.Equal(text, Raw(update.After, "Factor"));
    }

    [Fact]
    public async Task The_same_factor_at_the_stored_scale_writes_no_row()
    {
        var (product, unit, box) = await ProductWithConversionAsync(12m);
        var conversion = await ConversionIdAsync(product.Id);

        await using (var edit = Db())
        {
            var loaded = await edit.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.Id == product.Id);
            loaded.SetConversions([new ConversionDefinition(box.Id, unit.Id, 12.0000004m)]); // equal to 12 at the six places of the column
            await edit.SaveChangesAsync();
        }

        Assert.Equal([AuditActions.RowCreated], (await RowsAsync(nameof(UomConversion), conversion.ToString())).Select(r => r.Action));
    }

    [Fact]
    public async Task A_conversion_whose_factor_the_column_holds_as_zero_prints_it_as_0_000000_before_and_loads_and_refuses_to_convert()
    {
        // 0.0000004 is above zero for the domain and the validator and is 0.000000 in decimal(18,6). Today the row loads with that decimal, its before-image says 0.000000 and the product JSON says 0.000000.
        var (product, unit, box) = await ProductWithConversionAsync(0.0000004m);
        var conversion = await ConversionIdAsync(product.Id);

        await using (var read = fixture.NewContext())
        {
            var loaded = await read.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.Id == product.Id);
            Assert.Equal(Messages.ConversionFactorInvalid, Assert.Throws<DomainException>(() => loaded.ToBaseQuantity(1m, box.Id)).Message);

            var dto = await SpecificationEvaluator.Default.GetQuery(read.Set<Product>(), new ProductDtoSpec(product.PublicId)).SingleAsync();
            Assert.Contains("\"Factor\":0.000000", JsonSerializer.Serialize(dto.Conversions));
        }

        await using (var edit = Db())
        {
            var loaded = await edit.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.Id == product.Id);
            loaded.SetConversions([new ConversionDefinition(box.Id, unit.Id, 12m)]);
            await edit.SaveChangesAsync();
        }

        var update = Assert.Single(await RowsAsync(nameof(UomConversion), conversion.ToString()), r => r.Action == AuditActions.RowUpdated);
        Assert.Equal("0.000000", Raw(update.Before, "Factor"));
        Assert.Equal("12", Raw(update.After, "Factor"));
    }

    [Fact]
    public async Task A_conversion_taken_off_a_product_prints_its_factor_as_the_column_holds_it_in_the_deleted_row()
    {
        var (product, _, _) = await ProductWithConversionAsync(12m);
        var conversion = await ConversionIdAsync(product.Id);

        await using (var edit = Db())
        {
            var loaded = await edit.Set<Product>().Include(p => p.Conversions).SingleAsync(p => p.Id == product.Id);
            loaded.SetConversions([]);
            await edit.SaveChangesAsync();
        }

        var deleted = Assert.Single(await RowsAsync(nameof(UomConversion), conversion.ToString()), r => r.Action == AuditActions.RowDeleted);
        Assert.Equal("12.000000", Raw(deleted.Before, "Factor"));
        Assert.Null(deleted.After);
    }

    private async Task<(Product Product, Uom Base, Uom Box)> ProductWithConversionAsync(decimal factor)
    {
        await using var db = Db();
        var category = Category.Create(Unique.Name("Cat"));
        var unit = Uom.Create(Unique.Code("B"));
        var box = Uom.Create(Unique.Code("X"));
        db.AddRange(category, unit, box);
        await db.SaveChangesAsync();
        var product = Product.Create(Unique.Sku(), Unique.Name("Product"), category, unit, 0m);
        product.SetConversions([new ConversionDefinition(box.Id, unit.Id, factor)]);
        db.Add(product);
        await db.SaveChangesAsync();
        return (product, unit, box);
    }

    private async Task<int> ConversionIdAsync(int productId)
    {
        await using var db = fixture.NewContext();
        return await db.Set<UomConversion>().Where(c => EF.Property<int>(c, "ProductId") == productId).Select(c => c.Id).SingleAsync();
    }
}
