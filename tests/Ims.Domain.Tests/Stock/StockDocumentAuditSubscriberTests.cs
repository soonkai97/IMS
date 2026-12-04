using System.Globalization;
using Ardalis.Specification;
using Ims.Application;
using Ims.Application.Features.Audit;
using Ims.Application.Features.Documents;
using Microsoft.Extensions.Logging.Abstractions;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Stock;

/// <summary>
/// DDD-16: <see cref="StockDocumentAuditSubscriber"/> turns each of the eight stock-document events into the audit row the handlers wrote before (docs/architecture/ddd-roadmap.md 2.4, 2.5). It reads only the facts the
/// event carries. The rows go through the real <see cref="AuditTrail"/>, so what is compared is the exact row: action, entity type, entity id, actor, time and the raw JSON of Before and After (key order, enum names,
/// nulls and the scale of an amount included). <c>StockDocumentAuditRowsTests</c> (Api) proves the same rows through the whole stack. Posting and reversal (DDD-17) are here too.
/// </summary>
public class StockDocumentAuditSubscriberTests
{
    private const string No = "ISS-WH1-2601-0001";
    private const string Who = "clerk";

    private sealed record Row(string Actor, string Action, string EntityType, string EntityId, string? Before, string? After, DateTime At);

    private sealed class Logs : IRepository<AuditLog>
    {
        public List<AuditLog> Added { get; } = [];

        public void Add(AuditLog entity) => Added.Add(entity);
        public void AddRange(IEnumerable<AuditLog> entities) => Added.AddRange(entities);
        public void Remove(AuditLog entity) => throw new NotSupportedException();
        public void RemoveRange(IEnumerable<AuditLog> entities) => throw new NotSupportedException();
        public Task<AuditLog?> FirstOrDefaultAsync(ISpecification<AuditLog> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> AnyAsync(ISpecification<AuditLog> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<AuditLog>> ListAsync(ISpecification<AuditLog> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<AuditLog>> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<TResult>> ListAsync<TResult>(ISpecification<AuditLog, TResult> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuditLog?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull => throw new NotSupportedException();
        public Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<AuditLog, TResult> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AuditLog?> SingleOrDefaultAsync(ISingleResultSpecification<AuditLog> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TResult?> SingleOrDefaultAsync<TResult>(ISingleResultSpecification<AuditLog, TResult> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountAsync(ISpecification<AuditLog> specification, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> AnyAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public IAsyncEnumerable<AuditLog> AsAsyncEnumerable(ISpecification<AuditLog> specification) => throw new NotSupportedException();
    }

    private sealed class Caller : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public int UserId => 1;
        public string Username => Who;
        public string Role => throw new NotSupportedException();
        public IReadOnlyCollection<int> WarehouseIds => throw new NotSupportedException();
        public bool CanAccessWarehouse(int warehouseId) => throw new NotSupportedException();
        public bool AllWarehouses => true;
        public ActorRights Rights() => throw new NotSupportedException();
    }

    private readonly Logs _logs = new();

    private async Task<List<Row>> HandleAsync<TEvent>(TEvent domainEvent) where TEvent : IDomainEvent
    {
        var subscriber = new StockDocumentAuditSubscriber(new AuditTrail(_logs, new Caller(), new FakeClock(), NullLogger<AuditTrail>.Instance));
        await ((IDomainEventHandler<TEvent>)(object)subscriber).HandleAsync(domainEvent, CancellationToken.None);
        return _logs.Added.Select(l => new Row(l.Actor, l.Action, l.EntityType, l.EntityId, l.Before, l.After, l.At)).ToList();
    }

    private static Row Expected(string action, string? before, string? after) => new(Who, action, AuditEntities.StockDocument, No, before, after, Now);

    private static decimal D(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture); // keeps the scale the text has: "12.50" is 12.50, not 12.5

    private static string Json(bool value) => value ? "true" : "false";

    private static string StatusOnly(string status) => $$"""{"Status":"{{status}}"}""";

    // ----- created: the type, the warehouse, the line count, then the link under the name the audit row always gave it -----
    [Theory]
    [InlineData(DocumentType.Receipt, 2, "Receipt")]
    [InlineData(DocumentType.Issue, 1, "Issue")]
    public async Task Created_writes_one_row_with_no_before_and_the_type_the_warehouse_and_the_line_count(DocumentType type, int lines, string typeName)
    {
        var rows = await HandleAsync(new StockDocumentCreated(No, type, 7, lines, DocumentLinkKind.None, null));

        Assert.Equal([Expected("document.created", null, $$"""{"Type":"{{typeName}}","WarehouseId":7,"Lines":{{lines}}}""")], rows);
    }

    [Theory]
    [InlineData(DocumentLinkKind.PurchaseOrder, "PurchaseOrder", "PO-WH1-2601-0001")]
    [InlineData(DocumentLinkKind.SalesOrder, "SalesOrder", "SO-WH1-2601-0001")]
    [InlineData(DocumentLinkKind.Return, "ReturnOf", "ISS-WH1-2601-0009")]
    public async Task Created_adds_the_linked_number_after_the_line_count_under_the_key_of_its_kind(DocumentLinkKind kind, string key, string linked)
    {
        var rows = await HandleAsync(new StockDocumentCreated(No, DocumentType.Receipt, 7, 3, kind, linked));

        Assert.Equal([Expected("document.created", null, $$"""{"Type":"Receipt","WarehouseId":7,"Lines":3,"{{key}}":"{{linked}}"}""")], rows);
    }

    // ----- the workflow verbs, from the facts of the event -----
    [Theory]
    [InlineData(false, false, false, "15.00")]
    [InlineData(true, false, false, "6000.00")]
    [InlineData(true, true, false, "25000.00")]
    [InlineData(true, false, true, "16.00")]
    [InlineData(false, false, false, "12")]
    [InlineData(false, false, false, "12.5")]
    public async Task Submitted_writes_the_status_before_and_the_status_the_flags_and_the_amount_at_the_scale_it_has(bool requires, bool large, bool overrides, string amount)
    {
        var rows = await HandleAsync(new StockDocumentSubmitted(No, DocumentStatus.Draft, DocumentStatus.Submitted, requires, large, overrides, D(amount)));

        Assert.Equal(
            [Expected("document.submitted", StatusOnly("Draft"),
                $$"""{"Status":"Submitted","RequiresApproval":{{Json(requires)}},"IsLarge":{{Json(large)}},"RequiresOverride":{{Json(overrides)}},"Amount":{{amount}}}""")],
            rows);
    }

    [Theory]
    [InlineData(null, """{"Status":"Approved","NegativeStockOverrideReason":null}""")]
    [InlineData("Customer pickup before goods-in", """{"Status":"Approved","NegativeStockOverrideReason":"Customer pickup before goods-in"}""")]
    public async Task Approved_writes_Submitted_before_and_the_status_and_the_override_reason_or_null_after(string? reason, string after)
    {
        var rows = await HandleAsync(new StockDocumentApproved(No, DocumentStatus.Submitted, DocumentStatus.Approved, reason));

        Assert.Equal([Expected("document.approved", StatusOnly("Submitted"), after)], rows);
    }

    [Fact]
    public async Task Rejected_writes_the_status_change_and_the_reason()
    {
        var rows = await HandleAsync(new StockDocumentRejected(No, DocumentStatus.Submitted, DocumentStatus.Draft, "Count it again"));

        Assert.Equal([Expected("document.rejected", StatusOnly("Submitted"), """{"Status":"Draft","Reason":"Count it again"}""")], rows);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recalled_writes_the_status_and_the_approval_flag_before_and_the_status_after(bool requiredApproval)
    {
        var rows = await HandleAsync(new StockDocumentRecalled(No, DocumentStatus.Submitted, requiredApproval, DocumentStatus.Draft));

        Assert.Equal([Expected("document.recalled", $$"""{"Status":"Submitted","RequiresApproval":{{Json(requiredApproval)}}}""", StatusOnly("Draft"))], rows);
    }

    [Theory]
    [InlineData(DocumentStatus.Draft, null, """{"Status":"Cancelled","Reason":null}""")]
    [InlineData(DocumentStatus.Submitted, "Supplier changed the order", """{"Status":"Cancelled","Reason":"Supplier changed the order"}""")]
    [InlineData(DocumentStatus.Approved, "Customer withdrew the order", """{"Status":"Cancelled","Reason":"Customer withdrew the order"}""")]
    public async Task Cancelled_writes_the_status_change_and_the_reason_or_null(DocumentStatus before, string? reason, string after)
    {
        var rows = await HandleAsync(new StockDocumentCancelled(No, before, DocumentStatus.Cancelled, reason));

        Assert.Equal([Expected("document.cancelled", StatusOnly(before.ToString()), after)], rows);
    }

    // ----- posting and reversal (DDD-17) -----
    [Theory]
    [InlineData(DocumentStatus.Approved, false, """{"Status":"Posted","OverrideUsed":false}""")]
    [InlineData(DocumentStatus.Submitted, false, """{"Status":"Posted","OverrideUsed":false}""")]
    [InlineData(DocumentStatus.Approved, true, """{"Status":"Posted","OverrideUsed":true}""")]
    public async Task Posted_writes_the_status_before_and_the_status_and_whether_the_override_was_used(DocumentStatus before, bool overrideUsed, string after)
    {
        var rows = await HandleAsync(new StockDocumentPosted(No, before, DocumentStatus.Posted, overrideUsed, DocumentLink.None));

        Assert.Equal([Expected("document.posted", StatusOnly(before.ToString()), after)], rows);
    }

    [Fact]
    public async Task Posted_writes_the_same_row_for_a_linked_document_because_the_link_is_not_part_of_the_row()
    {
        var rows = await HandleAsync(new StockDocumentPosted(No, DocumentStatus.Approved, DocumentStatus.Posted, false, new DocumentLink(DocumentLinkKind.SalesOrder, 33)));

        Assert.Equal([Expected("document.posted", StatusOnly("Approved"), """{"Status":"Posted","OverrideUsed":false}""")], rows);
    }

    [Fact]
    public async Task Reversed_writes_Posted_before_and_the_status_and_the_reason()
    {
        var rows = await HandleAsync(new StockDocumentReversed(No, DocumentStatus.Posted, DocumentStatus.Reversed, "Customer returned the goods"));

        Assert.Equal([Expected("document.reversed", StatusOnly("Posted"), """{"Status":"Reversed","Reason":"Customer returned the goods"}""")], rows);
    }

    [Fact]
    public async Task The_actor_is_the_current_user_and_the_time_is_the_clock_not_the_event()
    {
        var rows = await HandleAsync(new StockDocumentApproved(No, DocumentStatus.Submitted, DocumentStatus.Approved, null));

        var row = Assert.Single(rows);
        Assert.Equal((Who, Now), (row.Actor, row.At));
    }
}
