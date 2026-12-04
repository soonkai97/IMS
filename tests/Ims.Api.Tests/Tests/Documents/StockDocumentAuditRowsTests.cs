using System.Globalization;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Clients;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Tests.Purchasing;
using Ims.Application.Features.Catalog;
using Ims.Application.Features.Documents;
using Ims.Application.Features.Import;
using Ims.Application.Features.Sales;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// DDD-16-0, a characterization: the audit rows every stock-document verb writes TODAY, pinned before the stock document raises events and <c>StockDocumentAuditSubscriber</c> writes the rows. Nothing here states
/// a wish; it states what <c>main</c> does, and the rows must stay byte for byte the same after DDD-16 (the twin of <c>PurchaseOrderAuditRowsTests</c>, DDD-12, and <c>SalesOrderAuditRowsTests</c>, PR #283).
/// <para>
/// What is compared: the whole trail of one document, read straight from the <c>AuditLogs</c> table in the order of its <c>Id</c>, as (actor, action, entity type, entity id, before, after) with the
/// <c>Before</c> and <c>After</c> columns as RAW strings (key order, enum names, nulls and decimal scale included: 12, 12.5 and 12.50 are three different strings). The expected strings are written out in
/// full with the real internal ids put in, so nothing is normalised except two generated values: the row <c>Id</c> (only its ORDER is used) and <c>At</c> (only checked to be a recent UTC time).
/// The document number, the actor names and the internal warehouse id are exact.
/// </para>
/// <para>
/// In scope for DDD-16: create (the plain document, the receipt from a purchase order, the delivery from a sales order, the return, and the opening-stock import that creates documents through the same
/// command), submit, approve, reject, recall and cancel. The Posted and Reversed rows are pinned too, but they stay explicit calls until DDD-17.
/// </para>
/// </summary>
[Collection(ApiCollection.Name)]
public class StockDocumentAuditRowsTests(ApiFixture fixture) : IAsyncLifetime
{
    private PurchasingScenario _p = null!;
    private StockScenario _s = null!;

    public async Task InitializeAsync()
    {
        _p = await PurchasingScenario.CreateAsync(fixture);   // every module off, then purchasing on
        foreach (var module in new[] { "sales", "returns" })
            await fixture.Database.ExecuteAsync("INSERT SystemSetting ([Key], [Value]) VALUES (@k, N'true')", ("@k", $"Module.{module}"));
        _s = _p.Stock;
        _firstDocumentId = await fixture.Database.ScalarAsync<int>("SELECT ISNULL(MAX(Id), 0) FROM StockDocument");
    }

    private int _firstDocumentId;

    public async Task DisposeAsync()
    {
        await Sales.SalesScenario.ResetAsync(fixture);
        // The documents left open here (Draft, Submitted, Approved) are closed, so a later test that counts what waits for a review does not see them.
        await fixture.Database.ExecuteAsync("UPDATE StockDocument SET Status = @cancelled WHERE Id > @first AND Status IN (@draft, @submitted, @approved)",
            ("@cancelled", (int)DocumentStatus.Cancelled), ("@first", _firstDocumentId), ("@draft", (int)DocumentStatus.Draft), ("@submitted", (int)DocumentStatus.Submitted), ("@approved", (int)DocumentStatus.Approved));
        // The migration tests take the shared database down past the link migrations, and those refuse while any document or line carries a link (the returns, the receipt and the delivery made here): leave none behind.
        await fixture.Database.ExecuteAsync("UPDATE StockDocument SET ReturnOfDocumentId = NULL, SalesOrderId = NULL, PurchaseOrderId = NULL WHERE ReturnOfDocumentId IS NOT NULL OR SalesOrderId IS NOT NULL OR PurchaseOrderId IS NOT NULL");
        await fixture.Database.ExecuteAsync("UPDATE StockDocumentLine SET ReturnOfLineNo = NULL, SalesOrderLineNo = NULL, PurchaseOrderLineNo = NULL WHERE ReturnOfLineNo IS NOT NULL OR SalesOrderLineNo IS NOT NULL OR PurchaseOrderLineNo IS NOT NULL");
    }

    private static readonly string Clerk = TestUsers.UsernameOf(Roles.Clerk);
    private static readonly string Supervisor = TestUsers.UsernameOf(Roles.Supervisor);
    private static readonly string Owner = TestUsers.UsernameOf(Roles.Owner);
    private static readonly string Admin = TestUsers.UsernameOf(Roles.Admin);

    private Guid Warehouse => fixture.Reference.DefaultWarehouseId;

    // ----- reading the rows -----
    private sealed record Row(long Id, string Actor, string Action, string EntityType, string EntityId, string? Before, string? After, DateTime At);

    /// <summary>The (actor, action, entity type, entity id, before, after) of a row: everything pinned except the generated Id and At.</summary>
    private sealed record Pinned(string Actor, string Action, string EntityType, string EntityId, string? Before, string? After);

    private static Pinned Expect(string actor, string action, string no, string? before, string? after) => new(actor, action, AuditEntities.StockDocument, no, before, after);

    private static Pinned Pin(Row r) => new(r.Actor, r.Action, r.EntityType, r.EntityId, r.Before, r.After);

    private async Task<List<Row>> ReadRowsAsync(string where, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Id, Actor, Action, EntityType, EntityId, [Before], [After], [At] FROM AuditLogs WHERE {where} ORDER BY Id";
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        var rows = new List<Row>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(new Row(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetDateTime(7)));
        return rows;
    }

    private Task<List<Row>> RowsAsync(string entityType, string entityId) =>
        ReadRowsAsync("EntityType = @t AND EntityId = @id", ("@t", entityType), ("@id", entityId));

    /// <summary>The trail of one document: its rows, oldest first (by Id), each written moments ago.</summary>
    private async Task<List<Pinned>> TrailAsync(DocumentDto document)
    {
        var rows = await RowsAsync(AuditEntities.StockDocument, document.No);
        Assert.All(rows, r => Assert.True(Math.Abs((DateTime.UtcNow - r.At).TotalMinutes) < 10, $"At {r.At:o} is not a recent UTC time"));
        return rows.Select(Pin).ToList();
    }

    private Task<long> WatermarkAsync() => fixture.Database.ScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM AuditLogs");

    /// <summary>The internal warehouse id the payloads carry (generated: read back, not normalised).</summary>
    private Task<int> WarehouseKeyAsync(DocumentDto document) =>
        fixture.Database.ScalarAsync<int>("SELECT WarehouseId FROM StockDocument WHERE PublicId = @id", ("@id", document.Id));

    // ----- the payload shapes, written out in full (raw JSON, key order as written by the handlers) -----
    private static string Created(string type, int warehouse, int lines, string? link = null) =>
        $$"""{"Type":"{{type}}","WarehouseId":{{warehouse}},"Lines":{{lines}}{{link}}}""";

    private static string Link(string key, string no) => $",\"{key}\":\"{no}\"";

    private static string StatusOnly(string status) => $$"""{"Status":"{{status}}"}""";

    private static string Json(bool value) => value ? "true" : "false";

    private static string Submitted(string status, bool requires, bool large, bool overrides, string amount) =>
        $$"""{"Status":"{{status}}","RequiresApproval":{{Json(requires)}},"IsLarge":{{Json(large)}},"RequiresOverride":{{Json(overrides)}},"Amount":{{amount}}}""";

    private static decimal D(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

    // ----- making documents -----
    private async Task<ProductDto> StockedProductAsync(decimal onHand, decimal cost)
    {
        var product = await _s.NewProductAsync();
        _ = await _s.ReceiveAsync(Warehouse, new Line(product.Id, onHand, cost));
        return product;
    }

    /// <summary>A Draft issue of <paramref name="qty"/> of a product with 100 on hand at an average cost of 100, so 60 are worth 6,000 (the standard tier of the seeded rule); a large document needs a rule above a Supervisor, which a test adds for its own duration.</summary>
    private async Task<DocumentDto> DraftIssueAsync(ApiClient by, decimal qty, ProductDto? product = null)
    {
        product ??= await StockedProductAsync(300m, 100m);
        return await _s.DraftIssueAsync(by, Warehouse, new Line(product.Id, qty));
    }

    private async Task<DocumentDto> SubmittedIssueAsync(ApiClient by, decimal qty) => await _s.SubmitAsync(by, await DraftIssueAsync(by, qty));

    // ===== create =====
    [Fact]
    public async Task Create_of_a_receipt_writes_one_row_with_the_type_the_warehouse_id_and_the_line_count_and_no_amount()
    {
        var a = await _s.NewProductAsync();
        var b = await _s.NewProductAsync();

        var receipt = await _s.DraftReceiptAsync(_s.Clerk, Warehouse, new Line(a.Id, 10m, 2.50m), new Line(b.Id, 1m, 12.5m));

        Assert.Equal([Expect(Clerk, "document.created", receipt.No, null, Created("Receipt", await WarehouseKeyAsync(receipt), 2))], await TrailAsync(receipt));
    }

    [Fact]
    public async Task Create_of_an_issue_writes_one_row_of_the_same_shape()
    {
        var product = await StockedProductAsync(10m, 3m);

        var issue = await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 4m));

        Assert.Equal([Expect(Clerk, "document.created", issue.No, null, Created("Issue", await WarehouseKeyAsync(issue), 1))], await TrailAsync(issue));
    }

    [Fact]
    public async Task Create_of_a_receipt_from_a_purchase_order_adds_the_order_number_after_the_line_count()
    {
        var a = await _p.NewProductAsync();
        var b = await _p.NewProductAsync();
        var order = await _p.ApprovedAsync((a.Id, 10m, 5m, null), (b.Id, 2m, 8m, null));

        var receipt = await _p.ReceiptFromAsync(order);

        Assert.Equal([Expect(Clerk, "document.created", receipt.No, null, Created("Receipt", await WarehouseKeyAsync(receipt), 2, Link("PurchaseOrder", order.No)))], await TrailAsync(receipt));
    }

    [Fact]
    public async Task Create_of_a_delivery_from_a_sales_order_adds_the_order_number_after_the_line_count()
    {
        var product = await _s.NewProductAsync();
        var draft = (await _s.Clerk.SalesOrders.CreateAsync(new SalesOrderBuilder(Warehouse, fixture.Reference.CustomerId).WithLine(product.Id, 10m, 2.50m).Build())).Data<SalesOrderDto>();
        var order = (await _s.Clerk.SalesOrders.SubmitAsync(draft.Id, draft.ConcurrencyToken)).Data<SalesOrderDto>();
        Assert.Equal(SalesOrderStatus.Approved, order.Status);

        var delivery = (await _s.Clerk.SalesOrders.CreateDeliveryAsync(order.Id)).Data<DocumentDto>();

        Assert.Equal([Expect(Clerk, "document.created", delivery.No, null, Created("Issue", await WarehouseKeyAsync(delivery), 1, Link("SalesOrder", order.No)))], await TrailAsync(delivery));
    }

    [Fact]
    public async Task Create_of_a_customer_return_and_of_a_supplier_return_adds_the_number_of_the_document_they_return()
    {
        var product = await _s.NewProductAsync();
        var receipt = await _s.ReceiveAsync(Warehouse, new Line(product.Id, 20m, 3m));
        var sale = await _s.IssueAsync(Warehouse, new Line(product.Id, 8m));

        var customerReturn = (await _s.Supervisor.Returns.CreateAsync(sale.Id)).Data<DocumentDto>();
        var supplierReturn = (await _s.Supervisor.Returns.CreateAsync(receipt.Id)).Data<DocumentDto>();

        Assert.Equal([Expect(Supervisor, "document.created", customerReturn.No, null, Created("Receipt", await WarehouseKeyAsync(customerReturn), 1, Link("ReturnOf", sale.No)))], await TrailAsync(customerReturn));
        Assert.Equal([Expect(Supervisor, "document.created", supplierReturn.No, null, Created("Issue", await WarehouseKeyAsync(supplierReturn), 1, Link("ReturnOf", receipt.No)))], await TrailAsync(supplierReturn));
    }

    [Fact]
    public async Task The_opening_stock_import_writes_one_created_row_for_each_draft_receipt_in_the_order_they_are_made_and_then_its_own_row()
    {
        var other = await _s.NewWarehouseAsync();
        var a = await _s.NewProductAsync();
        var b = await _s.NewProductAsync();
        var mark = await WatermarkAsync();
        var file = Xlsx.Create("Opening stock", ["SKU", "Warehouse", "Qty", "UnitCost"],
            [a.Sku, Ims.Infrastructure.SeedDefaults.DefaultWarehouseCode, 10, 2.5],
            [b.Sku, other.Code, 4, 8],
            [b.Sku, Ims.Infrastructure.SeedDefaults.DefaultWarehouseCode, 1, 1]);

        var result = (await _s.Admin.Import.OpeningStockAsync(file, commit: true)).Data<ImportResult>();

        var rows = await ReadRowsAsync("Id > @mark AND EntityType = @t", ("@mark", mark), ("@t", AuditEntities.StockDocument));
        var first = (await _s.GetAsync(result.DocumentId!.Value));
        Assert.Equal(["document.created", "document.created", "import.opening-stock"], rows.Select(r => r.Action));
        Assert.Equal(first.No, rows[0].EntityId);
        Assert.NotEqual(first.No, rows[1].EntityId);
        Assert.Equal(AuditEntities.Bulk, rows[2].EntityId);
        Assert.All(rows, r => Assert.Equal(Admin, r.Actor));
        Assert.Equal(Created("Receipt", await WarehouseKeyAsync(first), 2), rows[0].After);   // the default warehouse: two lines, as the file groups them
        Assert.Equal(Created("Receipt", await fixture.Database.ScalarAsync<int>("SELECT Id FROM Warehouse WHERE PublicId = @id", ("@id", other.Id)), 1), rows[1].After);
        Assert.Equal("""{"rows":3}""", rows[2].After);
        Assert.All(rows, r => Assert.Null(r.Before));
    }

    // ===== update =====
    [Fact]
    public async Task Update_of_a_draft_writes_no_business_row()
    {
        var product = await _s.NewProductAsync();
        var draft = await _s.DraftReceiptAsync(_s.Clerk, Warehouse, new Line(product.Id, 10m, 2.50m));

        var request = new DocumentBuilder(Warehouse).WithPartner(fixture.Reference.SupplierId).WithRemark("changed").WithLines(new Line(product.Id, 3m, 4m)).Build();
        _ = (await _s.Clerk.Documents.UpdateAsync(draft.Id, request)).ShouldBeOk();

        Assert.Equal(["document.created"], (await TrailAsync(draft)).Select(r => r.Action));
    }

    // ===== submit =====
    [Theory]
    [InlineData("1", "12", "12.00")]
    [InlineData("1", "12.5", "12.50")]
    [InlineData("1", "12.50", "12.50")]
    [InlineData("10", "2.50", "25.00")]
    [InlineData("1.5", "12.5", "18.75")]
    public async Task Submit_of_a_receipt_writes_one_row_with_the_status_flags_and_the_amount_as_the_loaded_lines_add_up(string qty, string cost, string amount)
    {
        var product = await _s.NewProductAsync();
        var draft = await _s.DraftReceiptAsync(_s.Clerk, Warehouse, new Line(product.Id, D(qty), D(cost)));

        var submitted = await _s.SubmitAsync(_s.Clerk, draft);

        Assert.Equal(DocumentStatus.Submitted, submitted.Status);
        Assert.Equal(
            [
                Expect(Clerk, "document.created", draft.No, null, Created("Receipt", await WarehouseKeyAsync(draft), 1)),
                Expect(Clerk, "document.submitted", draft.No, StatusOnly("Draft"), Submitted("Submitted", false, false, false, amount))
            ],
            await TrailAsync(draft));
    }

    [Theory]
    [InlineData(5, false, false, "15.00")]      // 5 at an average of 3: below every rule, may be posted straight away
    [InlineData(60, true, false, "6000.00")]    // 60 at 100: reaches the 5,000.00 rule, waits for a Supervisor
    public async Task Submit_of_an_issue_writes_the_amount_it_was_valued_at_and_the_approval_flags(int qty, bool requires, bool large, string amount)
    {
        var product = await StockedProductAsync(300m, qty == 5 ? 3m : 100m);
        var draft = await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, qty));

        var submitted = await _s.SubmitAsync(_s.Clerk, draft);

        Assert.Equal((requires, large), (submitted.RequiresApproval, submitted.IsLarge));
        Assert.Equal(
            [
                Expect(Clerk, "document.created", draft.No, null, Created("Issue", await WarehouseKeyAsync(draft), 1)),
                Expect(Clerk, "document.submitted", draft.No, StatusOnly("Draft"), Submitted("Submitted", requires, large, false, amount))
            ],
            await TrailAsync(draft));
    }

    [Fact]
    public async Task Submit_of_an_issue_that_reaches_a_rule_above_a_supervisor_writes_IsLarge_true()
    {
        await using var rule = await ApprovalRuleScope.AddAsync(_s.Admin, DocumentType.Issue, 20000m, null, Roles.Owner);
        var draft = await DraftIssueAsync(_s.Clerk, 250m);

        var submitted = await _s.SubmitAsync(_s.Clerk, draft);

        Assert.True(submitted.IsLarge);
        Assert.Equal(Expect(Clerk, "document.submitted", draft.No, StatusOnly("Draft"), Submitted("Submitted", true, true, false, "25000.00")), (await TrailAsync(draft))[1]);
    }

    [Fact]
    public async Task Submit_of_an_issue_that_goes_below_zero_writes_RequiresOverride_true_and_RequiresApproval_true()
    {
        var product = await StockedProductAsync(5m, 2m);
        await using var setting = await SettingsOverride.ApplyAsync(_s.Admin, allowNegativeStock: true);
        var draft = await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 8m));

        var submitted = await _s.SubmitAsync(_s.Clerk, draft);

        Assert.True(submitted.RequiresOverride);
        var trail = await TrailAsync(draft);
        Assert.Equal(Expect(Clerk, "document.submitted", draft.No, StatusOnly("Draft"), Submitted("Submitted", true, false, true, "16.00")), trail[1]);
    }

    [Fact]
    public async Task A_submit_that_is_refused_for_short_stock_writes_no_row_and_neither_does_a_second_submit_of_a_submitted_document()
    {
        var product = await StockedProductAsync(5m, 2m);
        var short_ = await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 8m));
        var fine = await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 1m));

        Assert.False((await _s.Clerk.Documents.SubmitAsync(short_.Id)).IsSuccess);
        var submitted = await _s.SubmitAsync(_s.Clerk, fine);
        Assert.False((await _s.Clerk.Documents.SubmitAsync(fine.Id)).IsSuccess);

        Assert.Equal(["document.created"], (await TrailAsync(short_)).Select(r => r.Action));
        Assert.Equal(["document.created", "document.submitted"], (await TrailAsync(submitted)).Select(r => r.Action));
    }

    // ===== approve =====
    [Fact]
    public async Task Approve_by_the_supervisor_writes_one_row_with_the_status_change_and_a_null_override_reason_and_the_Owner_of_a_large_document_does_the_same()
    {
        await using var rule = await ApprovalRuleScope.AddAsync(_s.Admin, DocumentType.Issue, 20000m, null, Roles.Owner);   // a rule above a Supervisor: 250 at 100 reaches it
        var standard = await SubmittedIssueAsync(_s.Clerk, 60m);
        var large = await SubmittedIssueAsync(_s.Clerk, 250m);

        _ = (await _s.Supervisor.Documents.ApproveAsync(standard.Id)).ShouldBeOk();
        _ = (await _s.Owner.Documents.ApproveAsync(large.Id)).ShouldBeOk();

        var standardRows = await TrailAsync(standard);
        var largeRows = await TrailAsync(large);
        Assert.Equal(["document.created", "document.submitted", "document.approved"], standardRows.Select(r => r.Action));
        Assert.Equal(Expect(Supervisor, "document.approved", standard.No, StatusOnly("Submitted"), """{"Status":"Approved","NegativeStockOverrideReason":null}"""), standardRows[2]);
        Assert.Equal(["document.created", "document.submitted", "document.approved"], largeRows.Select(r => r.Action));
        Assert.Equal(Expect(Owner, "document.approved", large.No, StatusOnly("Submitted"), """{"Status":"Approved","NegativeStockOverrideReason":null}"""), largeRows[2]);
    }

    [Fact]
    public async Task Approve_of_a_document_that_goes_below_zero_writes_the_trimmed_override_reason()
    {
        var product = await StockedProductAsync(5m, 2m);
        await using var setting = await SettingsOverride.ApplyAsync(_s.Admin, allowNegativeStock: true);
        var submitted = await _s.SubmitAsync(_s.Clerk, await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 8m)));

        _ = (await _s.Supervisor.Documents.ApproveWithReasonAsync(submitted.Id, "  Customer pickup before goods-in  ")).ShouldBeOk();

        var trail = await TrailAsync(submitted);
        Assert.Equal(Expect(Supervisor, "document.approved", submitted.No, StatusOnly("Submitted"), """{"Status":"Approved","NegativeStockOverrideReason":"Customer pickup before goods-in"}"""), trail[2]);
    }

    [Fact]
    public async Task An_approve_that_is_refused_writes_no_row()
    {
        var submitted = await SubmittedIssueAsync(_s.Supervisor, 60m);
        await using var setting = await SettingsOverride.ApplyAsync(_s.Admin, allowSelfApproval: false);

        Assert.False((await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).IsSuccess);   // BR-07: not by the person who submitted it
        var draft = await _s.DraftReceiptAsync(_s.Clerk, Warehouse, new Line((await _s.NewProductAsync()).Id, 1m, 1m));
        Assert.False((await _s.Supervisor.Documents.ApproveAsync(draft.Id)).IsSuccess);        // not submitted

        Assert.Equal(["document.created", "document.submitted"], (await TrailAsync(submitted)).Select(r => r.Action));
        Assert.Equal(["document.created"], (await TrailAsync(draft)).Select(r => r.Action));
    }

    // ===== reject =====
    [Fact]
    public async Task Reject_writes_one_row_with_the_status_change_and_the_trimmed_reason_and_the_document_goes_back_to_Draft()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);

        var rejected = (await _s.Supervisor.Documents.RejectAsync(submitted.Id, "  Count it again  ")).Data<DocumentDto>();

        Assert.Equal(DocumentStatus.Draft, rejected.Status);
        var trail = await TrailAsync(submitted);
        Assert.Equal(["document.created", "document.submitted", "document.rejected"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Supervisor, "document.rejected", submitted.No, StatusOnly("Submitted"), """{"Status":"Draft","Reason":"Count it again"}"""), trail[2]);
    }

    // ===== recall =====
    [Fact]
    public async Task Recall_writes_one_row_with_the_status_and_the_approval_flag_it_had_and_a_repeat_of_the_recall_writes_nothing()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);

        var recalled = (await _s.Clerk.Documents.RecallAsync(submitted.Id)).Data<DocumentDto>();
        _ = (await _s.Clerk.Documents.RecallAsync(submitted.Id, submitted.ConcurrencyToken)).ShouldBeOk();    // a double tap with the old token

        Assert.Equal(DocumentStatus.Draft, recalled.Status);
        var trail = await TrailAsync(submitted);
        Assert.Equal(["document.created", "document.submitted", "document.recalled"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Clerk, "document.recalled", submitted.No, """{"Status":"Submitted","RequiresApproval":true}""", StatusOnly("Draft")), trail[2]);
    }

    [Fact]
    public async Task Recall_of_a_submitted_document_that_needs_no_approval_writes_RequiresApproval_false()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 5m);

        _ = (await _s.Clerk.Documents.RecallAsync(submitted.Id)).ShouldBeOk();

        var trail = await TrailAsync(submitted);
        Assert.Equal(Expect(Clerk, "document.recalled", submitted.No, """{"Status":"Submitted","RequiresApproval":false}""", StatusOnly("Draft")), trail[2]);
    }

    // ===== cancel =====
    [Fact]
    public async Task Cancel_of_a_Draft_writes_one_row_with_a_null_reason_when_none_is_given()
    {
        var draft = await DraftIssueAsync(_s.Clerk, 1m);

        _ = (await _s.Clerk.Documents.CancelAsync(draft.Id)).ShouldBeOk();

        var trail = await TrailAsync(draft);
        Assert.Equal(["document.created", "document.cancelled"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Clerk, "document.cancelled", draft.No, StatusOnly("Draft"), """{"Status":"Cancelled","Reason":null}"""), trail[1]);
    }

    [Fact]
    public async Task Cancel_of_a_Draft_with_a_reason_of_blanks_writes_the_reason_the_document_stored()
    {
        var draft = await DraftIssueAsync(_s.Clerk, 1m);

        _ = (await _s.Clerk.Documents.CancelAsync(draft.Id, "    ")).ShouldBeOk();

        var stored = await fixture.Database.ScalarAsync<string?>("SELECT CancelReason FROM StockDocument WHERE PublicId = @id", ("@id", draft.Id));
        var trail = await TrailAsync(draft);
        Assert.Equal(Expect(Clerk, "document.cancelled", draft.No, StatusOnly("Draft"), $$"""{"Status":"Cancelled","Reason":{{(stored is null ? "null" : $"\"{stored}\"")}}}"""), trail[1]);
    }

    [Fact]
    public async Task Cancel_of_a_Draft_with_a_reason_writes_the_reason_the_document_stored()
    {
        var draft = await DraftIssueAsync(_s.Clerk, 1m);

        _ = (await _s.Clerk.Documents.CancelAsync(draft.Id, "  Entered twice  ")).ShouldBeOk();

        var stored = await fixture.Database.ScalarAsync<string>("SELECT CancelReason FROM StockDocument WHERE PublicId = @id", ("@id", draft.Id));
        var trail = await TrailAsync(draft);
        Assert.Equal(Expect(Clerk, "document.cancelled", draft.No, StatusOnly("Draft"), $$"""{"Status":"Cancelled","Reason":"{{stored}}"}"""), trail[1]);
    }

    [Fact]
    public async Task Cancel_of_a_Submitted_document_by_its_submitter_writes_one_row()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);

        _ = (await _s.Clerk.Documents.CancelAsync(submitted.Id, "Supplier changed the order")).ShouldBeOk();

        var trail = await TrailAsync(submitted);
        Assert.Equal(["document.created", "document.submitted", "document.cancelled"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Clerk, "document.cancelled", submitted.No, StatusOnly("Submitted"), """{"Status":"Cancelled","Reason":"Supplier changed the order"}"""), trail[2]);
    }

    [Fact]
    public async Task Cancel_of_an_Approved_document_by_its_reviewer_writes_the_trimmed_reason()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);
        _ = (await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();

        _ = (await _s.Supervisor.Documents.CancelAsync(submitted.Id, "  Customer withdrew the order  ")).ShouldBeOk();

        var trail = await TrailAsync(submitted);
        Assert.Equal(["document.created", "document.submitted", "document.approved", "document.cancelled"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Supervisor, "document.cancelled", submitted.No, StatusOnly("Approved"), """{"Status":"Cancelled","Reason":"Customer withdrew the order"}"""), trail[3]);
    }

    [Fact]
    public async Task A_cancel_that_is_refused_writes_no_row()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);
        _ = (await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();

        Assert.False((await _s.Supervisor.Documents.CancelAsync(submitted.Id, null)).IsSuccess);   // an approved document needs a reason

        Assert.Equal(["document.created", "document.submitted", "document.approved"], (await TrailAsync(submitted)).Select(r => r.Action));
    }

    // ===== the rest of the life of a document (explicit calls until DDD-17) =====
    [Fact]
    public async Task A_whole_life_writes_created_submitted_approved_posted_and_reversed_in_that_order_by_the_people_who_did_it()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);
        _ = (await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();
        _ = (await _s.Admin.Documents.PostAsync(submitted.Id)).ShouldBeOk();
        _ = (await _s.Admin.Documents.ReverseAsync(submitted.Id, "Customer returned the goods")).ShouldBeOk();

        var trail = await TrailAsync(submitted);

        Assert.Equal(["document.created", "document.submitted", "document.approved", "document.posted", "document.reversed"], trail.Select(r => r.Action));
        Assert.Equal([Clerk, Clerk, Supervisor, Admin, Admin], trail.Select(r => r.Actor));
        Assert.Equal(Expect(Admin, "document.posted", submitted.No, StatusOnly("Approved"), """{"Status":"Posted","OverrideUsed":false}"""), trail[3]);
        Assert.Equal(Expect(Admin, "document.reversed", submitted.No, StatusOnly("Posted"), """{"Status":"Reversed","Reason":"Customer returned the goods"}"""), trail[4]);
    }

    [Fact]
    public async Task Posting_a_document_that_needs_no_approval_is_written_from_Submitted()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 5m);
        _ = (await _s.Admin.Documents.PostAsync(submitted.Id)).ShouldBeOk();

        var trail = await TrailAsync(submitted);

        Assert.Equal(["document.created", "document.submitted", "document.posted"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Admin, "document.posted", submitted.No, StatusOnly("Submitted"), """{"Status":"Posted","OverrideUsed":false}"""), trail[2]);
    }

    // ===== who sees the amounts =====
    private ApiClient Token(params string[] permissions) => fixture.CreateClient(ForgedTokens.Create(fixture.Settings.JwtKey, Roles.Admin, permissions: permissions));

    [Fact]
    public async Task The_audit_read_of_a_caller_without_cost_view_shows_no_amount_in_any_row_of_the_document_and_the_other_keys_are_as_written()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);
        _ = (await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();
        var ids = await WarehouseKeyAsync(submitted);

        async Task<List<AuditEntry>> ReadAsync(params string[] permissions) =>
            (await Token(permissions).Audit.QueryAsync(entityType: AuditEntities.StockDocument, entityId: submitted.No)).ShouldBeOk().Data<AuditPage>().Items.Reverse().ToList();   // newest first on the page: oldest first here
        var blind = await ReadAsync(Permissions.AuditRead, Permissions.StockRead);
        var sighted = await ReadAsync(Permissions.AuditRead, Permissions.StockRead, Permissions.CostView);
        var rawRows = await RowsAsync(AuditEntities.StockDocument, submitted.No);

        Assert.Equal(["document.created", "document.submitted", "document.approved"], rawRows.Select(r => r.Action));
        Assert.Equal(rawRows.Select(r => r.Action), blind.Select(e => e.Action));
        Assert.Equal(rawRows.Select(r => r.Action), sighted.Select(e => e.Action));
        foreach (var entry in blind)
            Assert.False((entry.Before ?? "").Contains("Amount") || (entry.After ?? "").Contains("Amount") || (entry.After ?? "").Contains("6000"), $"{entry.Action} shows an amount to a caller without cost.view: {entry.Before} / {entry.After}");

        Assert.Equal(
            [
                (Clerk, "document.created", null, Created("Issue", ids, 1)),
                (Clerk, "document.submitted", """{"Status":"Draft"}""", """{"Status":"Submitted","RequiresApproval":true,"IsLarge":false,"RequiresOverride":false}"""),
                (Supervisor, "document.approved", """{"Status":"Submitted"}""", """{"Status":"Approved","NegativeStockOverrideReason":null}""")
            ],
            blind.Select(e => (e.Actor, e.Action, e.Before, e.After)));

        // The reader with cost.view sees the rows as they are stored, byte for byte, the amount included.
        Assert.Equal(rawRows.Select(r => (r.Actor, r.Action, r.Before, r.After)), sighted.Select(e => (e.Actor, e.Action, e.Before, e.After)));
        Assert.Equal(Submitted("Submitted", true, false, false, "6000.00"), Assert.Single(sighted, e => e.Action == "document.submitted").After);
    }

    /// <summary>The audit list (GET /api/audit) sorts by Id descending, so two rows swapped in the table would show swapped here.</summary>
    [Fact]
    public async Task The_audit_list_shows_the_rows_of_a_document_newest_first()
    {
        var submitted = await SubmittedIssueAsync(_s.Clerk, 60m);
        _ = (await _s.Supervisor.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();

        var page = (await _s.Admin.Audit.QueryAsync(entityType: AuditEntities.StockDocument, entityId: submitted.No)).Data<AuditPage>();

        Assert.Equal(["document.approved", "document.submitted", "document.created"], page.Items.Select(i => i.Action));
    }
}
