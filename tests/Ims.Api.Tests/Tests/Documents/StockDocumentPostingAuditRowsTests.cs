using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Api.Tests.Tests.Purchasing;
using Ims.Application.Features.Catalog;
using Ims.Application.Features.Documents;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// DDD-17-0, a characterization: the audit rows of POSTING and REVERSAL that <c>main</c> writes today, pinned before the stock document raises <c>StockDocumentPosted</c> and <c>StockDocumentReversed</c> and
/// <c>StockDocumentAuditSubscriber</c> writes the rows (the twin of <c>StockDocumentAuditRowsTests</c>, which pins the plain life of a document). What is added here is what that class does not reach: the posting
/// that used a negative-stock override, the trimmed reversal reason, the posting and the reversal that are REFUSED (no row, nothing moved), and a return, which posts and reverses like any document but never
/// touches an order. The closing of a linked order and the order of its row against the delivery's are pinned in <c>SalesOrderAuditRowsTests</c> and <c>PurchaseOrderAuditRowsTests</c>.
/// <para>
/// The rows are read straight from the <c>AuditLogs</c> table in the order of their <c>Id</c>, with <c>Before</c> and <c>After</c> as RAW strings (key order, enum names and nulls included).
/// </para>
/// </summary>
[Collection(ApiCollection.Name)]
public class StockDocumentPostingAuditRowsTests(ApiFixture fixture) : IAsyncLifetime
{
    private StockScenario _s = null!;
    private int _firstDocumentId;

    public async Task InitializeAsync()
    {
        var purchasing = await PurchasingScenario.CreateAsync(fixture);   // every module off, then purchasing on
        foreach (var module in new[] { "sales", "returns" })
            await fixture.Database.ExecuteAsync("INSERT SystemSetting ([Key], [Value]) VALUES (@k, N'true')", ("@k", $"Module.{module}"));
        _s = purchasing.Stock;
        _firstDocumentId = await fixture.Database.ScalarAsync<int>("SELECT ISNULL(MAX(Id), 0) FROM StockDocument");
    }

    public async Task DisposeAsync()
    {
        await Sales.SalesScenario.ResetAsync(fixture);
        // The documents left open here are closed, so a later test that counts what waits for a review does not see them; the links of the returns are cleared for the migration tests.
        await fixture.Database.ExecuteAsync("UPDATE StockDocument SET Status = @cancelled WHERE Id > @first AND Status IN (@draft, @submitted, @approved)",
            ("@cancelled", (int)DocumentStatus.Cancelled), ("@first", _firstDocumentId), ("@draft", (int)DocumentStatus.Draft), ("@submitted", (int)DocumentStatus.Submitted), ("@approved", (int)DocumentStatus.Approved));
        await fixture.Database.ExecuteAsync("UPDATE StockDocument SET ReturnOfDocumentId = NULL WHERE ReturnOfDocumentId IS NOT NULL");
        await fixture.Database.ExecuteAsync("UPDATE StockDocumentLine SET ReturnOfLineNo = NULL WHERE ReturnOfLineNo IS NOT NULL");
    }

    private static readonly string Admin = TestUsers.UsernameOf(Roles.Admin);
    private static readonly string Supervisor = TestUsers.UsernameOf(Roles.Supervisor);

    private Guid Warehouse => fixture.Reference.DefaultWarehouseId;

    private sealed record Row(string Actor, string Action, string EntityId, string? Before, string? After);

    private async Task<List<Row>> TrailAsync(string no)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Actor, Action, EntityId, [Before], [After] FROM AuditLogs WHERE EntityType = @t AND EntityId = @id ORDER BY Id";
        command.Parameters.AddWithValue("@t", AuditEntities.StockDocument);
        command.Parameters.AddWithValue("@id", no);
        var rows = new List<Row>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(new Row(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        return rows;
    }

    private static Row Expect(string actor, string action, string no, string before, string after) => new(actor, action, no, before, after);

    private static string StatusOnly(string status) => $$"""{"Status":"{{status}}"}""";

    private async Task<(ProductDto Product, DocumentDto Receipt)> StockedAsync(decimal onHand, decimal cost)
    {
        var product = await _s.NewProductAsync();
        return (product, await _s.ReceiveAsync(Warehouse, new Line(product.Id, onHand, cost)));
    }

    // ===== posting =====
    [Fact]
    public async Task Posting_an_issue_that_goes_below_zero_with_the_approvers_override_writes_OverrideUsed_true_and_not_the_reason()
    {
        var product = await _s.NewProductAsync();
        await using var setting = await SettingsOverride.ApplyAsync(_s.Admin, allowNegativeStock: true);
        var submitted = await _s.SubmitAsync(_s.Clerk, await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 2m)));
        _ = (await _s.Admin.Documents.ApproveWithReasonAsync(submitted.Id, "Opening count pending")).ShouldBeOk();

        _ = (await _s.Admin.Documents.PostAsync(submitted.Id)).ShouldBeOk();

        var trail = await TrailAsync(submitted.No);
        Assert.Equal(["document.created", "document.submitted", "document.approved", "document.posted"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Admin, "document.posted", submitted.No, StatusOnly("Approved"), """{"Status":"Posted","OverrideUsed":true}"""), trail[3]);
    }

    [Fact]
    public async Task A_post_that_is_refused_for_short_stock_writes_no_Posted_row_and_the_document_stays_Approved()
    {
        var (product, _) = await StockedAsync(10m, 4m);
        var submitted = await _s.SubmitAsync(_s.Clerk, await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 6m)));
        if (submitted.RequiresApproval) _ = (await _s.ApproverFor(submitted).Documents.ApproveAsync(submitted.Id)).ShouldBeOk();
        _ = await _s.IssueAsync(Warehouse, new Line(product.Id, 8m));   // another issue takes the stock first: 2 are left for the 6

        var refused = await _s.Admin.Documents.PostAsync(submitted.Id);

        var problem = refused.ShouldBeProblem(HttpStatusCode.Conflict, "Insufficient stock");
        Assert.Equal("insufficient_stock", problem.Code);
        Assert.DoesNotContain(await TrailAsync(submitted.No), r => r.Action == AuditActions.DocumentPosted);
        Assert.NotEqual(DocumentStatus.Posted, (await _s.GetAsync(submitted.Id)).Status);
    }

    [Fact]
    public async Task A_post_of_a_document_that_still_waits_for_its_approval_writes_no_row()
    {
        var product = await _s.NewProductAsync();
        _ = await _s.ReceiveAsync(Warehouse, new Line(product.Id, 300m, 100m));
        var submitted = await _s.SubmitAsync(_s.Clerk, await _s.DraftIssueAsync(_s.Clerk, Warehouse, new Line(product.Id, 60m)));   // 60 x 100 = 6,000: a reviewer must approve first
        Assert.True(submitted.RequiresApproval);

        var refused = await _s.Admin.Documents.PostAsync(submitted.Id);

        Assert.Equal(Messages.ApprovalRequiredToPost, refused.ShouldBeProblem(HttpStatusCode.BadRequest).Detail);
        Assert.Equal(["document.created", "document.submitted"], (await TrailAsync(submitted.No)).Select(r => r.Action));
    }

    // ===== reversal =====
    [Fact]
    public async Task Reversal_writes_one_row_with_the_status_and_the_trimmed_reason_by_the_person_who_reversed()
    {
        var (_, receipt) = await StockedAsync(10m, 4m);

        _ = (await _s.Supervisor.Documents.ReverseAsync(receipt.Id, "  Entered on the wrong day  ")).ShouldBeOk();

        var trail = await TrailAsync(receipt.No);
        Assert.Equal(Expect(Supervisor, "document.reversed", receipt.No, StatusOnly("Posted"), """{"Status":"Reversed","Reason":"Entered on the wrong day"}"""), trail[^1]);
        Assert.Single(trail, r => r.Action == AuditActions.DocumentReversed);
    }

    [Fact]
    public async Task A_reversal_that_is_refused_writes_no_row_whether_the_reason_is_blank_the_document_is_not_Posted_or_the_stock_has_gone()
    {
        var (product, receipt) = await StockedAsync(10m, 4m);
        _ = await _s.IssueAsync(Warehouse, new Line(product.Id, 8m));                       // the receipt's goods are mostly gone: reversing it would go below zero
        var draft = await _s.DraftReceiptAsync(_s.Admin, Warehouse, new Line(product.Id, 1m, 1m));

        Assert.False((await _s.Admin.Documents.ReverseAsync(receipt.Id, "   ")).IsSuccess);        // no reason
        Assert.False((await _s.Admin.Documents.ReverseAsync(receipt.Id, "Entered twice")).IsSuccess);   // blocked by the stock
        Assert.False((await _s.Admin.Documents.ReverseAsync(draft.Id, "Entered twice")).IsSuccess);     // not Posted

        Assert.DoesNotContain(await TrailAsync(receipt.No), r => r.Action == AuditActions.DocumentReversed);
        Assert.DoesNotContain(await TrailAsync(draft.No), r => r.Action == AuditActions.DocumentReversed);
        Assert.Equal(DocumentStatus.Posted, (await _s.GetAsync(receipt.Id)).Status);
    }

    // ===== a return posts and reverses like any document and never touches an order =====
    [Fact]
    public async Task A_customer_return_writes_its_own_Posted_and_Reversed_rows_in_the_ordinary_shape_and_the_original_gets_none()
    {
        var (product, _) = await StockedAsync(20m, 3m);
        var sale = await _s.IssueAsync(Warehouse, new Line(product.Id, 8m));
        var draft = (await _s.Supervisor.Returns.CreateAsync(sale.Id)).Data<DocumentDto>();
        var submitted = (await _s.Supervisor.Documents.SubmitAsync(draft.Id)).Data<DocumentDto>();
        _ = (await _s.Admin.Documents.ApproveAsync(submitted.Id)).ShouldBeOk();
        var originalRowsBefore = (await TrailAsync(sale.No)).Count;

        _ = (await _s.Admin.Documents.PostAsync(submitted.Id)).ShouldBeOk();
        _ = (await _s.Admin.Documents.ReverseAsync(submitted.Id, "Customer changed their mind")).ShouldBeOk();

        var trail = await TrailAsync(submitted.No);
        Assert.Equal(["document.created", "document.submitted", "document.approved", "document.posted", "document.reversed"], trail.Select(r => r.Action));
        Assert.Equal(Expect(Admin, "document.posted", submitted.No, StatusOnly("Approved"), """{"Status":"Posted","OverrideUsed":false}"""), trail[3]);
        Assert.Equal(Expect(Admin, "document.reversed", submitted.No, StatusOnly("Posted"), """{"Status":"Reversed","Reason":"Customer changed their mind"}"""), trail[4]);
        Assert.Equal(originalRowsBefore, (await TrailAsync(sale.No)).Count);
    }
}
