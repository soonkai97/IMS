using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Application;
using Ims.Application.Features.Documents;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// DDD-16 against real SQL Server: the audit row that <c>StockDocumentAuditSubscriber</c> stages for an event commits or rolls back WITH the business change (AUTH-03: an audit row cannot be lost, and no row
/// describes a change that did not happen). The host is the real one, so the real subscriber runs; the unit of work is driven directly with real documents. The rows of every verb through the HTTP
/// pipeline are pinned by <c>StockDocumentAuditRowsTests</c>.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StockDocumentAuditSubscriberRollbackTests(ApiFixture fixture) : IAsyncLifetime
{
    private WebApplicationFactory<Program> _host = null!;
    private int _warehouseId, _supplierId, _productId;

    private int _firstDocumentId;

    public async Task InitializeAsync()
    {
        _firstDocumentId = await fixture.Database.ScalarAsync<int>("SELECT ISNULL(MAX(Id), 0) FROM StockDocument");
        _host = fixture.CreateHost(_ => { });
        _ = _host.Services;

        using var scope = _host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var uom = Uom.Create(Unique.Code("U"));
        var warehouse = Warehouse.Create(Unique.Code("W"), Unique.Name("Warehouse"));
        var supplier = Partner.Create(PartnerType.Supplier, Unique.Name("Supplier"));
        var product = Product.Create(Unique.Sku(), Unique.Name("Product"), null, uom, 0m);
        db.AddRange(uom, warehouse, supplier, product);
        await db.SaveChangesAsync();
        (_warehouseId, _supplierId, _productId) = (warehouse.Id, supplier.Id, product.Id);
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();
        // The tests commit Draft and Submitted documents: close what this class opened, so a later test that counts open documents or what waits for a review does not see them.
        await fixture.Database.ExecuteAsync("UPDATE StockDocument SET Status = @cancelled WHERE Id > @first AND Status IN (@draft, @submitted)",
            ("@cancelled", (int)DocumentStatus.Cancelled), ("@first", _firstDocumentId), ("@draft", (int)DocumentStatus.Draft), ("@submitted", (int)DocumentStatus.Submitted));
    }

    private static string NewNo() => $"RCV-{Unique.Code("R")}";

    private async Task RunAsync(Func<IServiceProvider, Task> body)
    {
        using var scope = _host.Services.CreateScope();
        await body(scope.ServiceProvider);
    }

    /// <summary>A new Draft receipt with one line, tracked as Added: raises <see cref="StockDocumentCreated"/> when its lines arrive, which the subscriber turns into a row at the next save.</summary>
    private async Task StageDocumentAsync(IServiceProvider sp, string no, string? remark = null)
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var warehouse = await db.Set<Warehouse>().SingleAsync(w => w.Id == _warehouseId);
        var supplier = await db.Set<Partner>().SingleAsync(s => s.Id == _supplierId);
        var product = await db.Set<Product>().SingleAsync(p => p.Id == _productId);
        var document = StockDocument.Create(DocumentType.Receipt, warehouse, supplier, null, remark, 1, DateTime.UtcNow);
        document.AssignNumber(DocumentNumber.FromStored(no));
        document.AddLines([StockDocumentLine.Create(product, DocumentType.Receipt, Quantity.Positive(5m), null, Ims.Domain.Money.Exact(10m, Messages.CostTooPrecise), null)]);
        sp.GetRequiredService<IRepository<StockDocument>>().Add(document);
    }

    private Task<int> DocumentsAsync(string no) => fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM StockDocument WHERE No = @n", ("@n", no));

    private Task<int> RowsAsync(string action, string no) =>
        fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE Action = @a AND EntityType = @t AND EntityId = @n", ("@a", action), ("@t", AuditEntities.StockDocument), ("@n", no));

    private Task<int> CreatedRowsAsync(string no) => RowsAsync(AuditActions.DocumentCreated, no);

    [Fact]
    public async Task A_saved_document_has_exactly_one_Created_row_that_the_subscriber_staged_for_the_event()
    {
        var no = NewNo();

        await RunAsync(async sp =>
        {
            await StageDocumentAsync(sp, no);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        });

        Assert.Equal(1, await DocumentsAsync(no));
        Assert.Equal(1, await CreatedRowsAsync(no));
    }

    [Fact]
    public async Task When_a_later_save_of_the_transaction_fails_the_document_and_the_row_the_subscriber_staged_are_rolled_back_with_it()
    {
        var first = NewNo();
        var second = NewNo();

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => RunAsync(async sp =>
        {
            var uow = sp.GetRequiredService<IUnitOfWork>();
            await uow.ExecuteAsync(async () =>
            {
                await StageDocumentAsync(sp, first);
                await uow.SaveChangesAsync();                                           // the first document and its Created row are written inside the transaction
                Assert.Equal(1, await RowsInThisTransactionAsync(sp, first));           // the subscriber's row is part of the same transaction

                await StageDocumentAsync(sp, second, remark: new string('x', Limits.RemarkMaxLength + 1)); // too long for the column: the database refuses the second save
                await uow.SaveChangesAsync();
                return 0;
            });
        }));

        Assert.Equal((0, 0), (await DocumentsAsync(first), await CreatedRowsAsync(first)));
        Assert.Equal((0, 0), (await DocumentsAsync(second), await CreatedRowsAsync(second)));
    }

    [Fact]
    public async Task A_retried_attempt_leaves_one_document_and_one_Created_row()
    {
        var no = NewNo();
        var attempts = 0;

        await RunAsync(async sp =>
        {
            var uow = sp.GetRequiredService<IUnitOfWork>();
            await uow.ExecuteAsync(async () =>
            {
                attempts++;
                await StageDocumentAsync(sp, no);
                await uow.SaveChangesAsync();
                if (attempts == 1) throw new ConcurrencyException(Messages.ConcurrencyConflict);   // the first attempt is rolled back whole, row included
                return 0;
            });
        });

        Assert.Equal(2, attempts);
        Assert.Equal(1, await DocumentsAsync(no));
        Assert.Equal(1, await CreatedRowsAsync(no));
    }

    [Fact]
    public async Task A_cancel_that_loads_its_document_inside_a_retried_body_leaves_one_Cancelled_row_and_the_document_cancelled()
    {
        var no = NewNo();
        await RunAsync(async sp =>
        {
            await StageDocumentAsync(sp, no);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        });
        var attempts = 0;

        await RunAsync(async sp =>
        {
            var uow = sp.GetRequiredService<IUnitOfWork>();
            var documents = sp.GetRequiredService<IRepository<StockDocument>>();
            await uow.ExecuteAsync(async () =>
            {
                attempts++;
                var document = await documents.FirstOrDefaultAsync(new DocumentForUpdateSpec(await PublicIdAsync(sp, no)), CancellationToken.None) ?? throw new NotFoundException(Messages.DocumentNotFound);   // loaded INSIDE the body
                document.Cancel("Entered twice");
                await uow.SaveChangesAsync();
                if (attempts == 1) throw new ConcurrencyException(Messages.ConcurrencyConflict);   // the first attempt is rolled back whole, with the row its event staged
                return 0;
            });
        });

        Assert.Equal(2, attempts);
        Assert.Equal(1, await fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM StockDocument WHERE No = @n AND Status = @s", ("@n", no), ("@s", (int)DocumentStatus.Cancelled)));
        Assert.Equal(1, await RowsAsync(AuditActions.DocumentCancelled, no));
    }

    [Fact]
    public async Task A_submit_saved_directly_writes_exactly_one_Submitted_row_through_the_subscriber_and_no_Posted_row()
    {
        var no = NewNo();
        await RunAsync(async sp =>
        {
            await StageDocumentAsync(sp, no);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        });

        await RunAsync(async sp =>
        {
            var uow = sp.GetRequiredService<IUnitOfWork>();
            var document = await sp.GetRequiredService<IRepository<StockDocument>>().FirstOrDefaultAsync(new DocumentForUpdateSpec(await PublicIdAsync(sp, no)), CancellationToken.None) ?? throw new NotFoundException(Messages.DocumentNotFound);
            document.Submit(1, requiresApproval: false, DateTime.UtcNow);
            await uow.SaveChangesAsync();
        });

        Assert.Equal(1, await RowsAsync(AuditActions.DocumentSubmitted, no));
        Assert.Equal(0, await RowsAsync(AuditActions.DocumentPosted, no));
    }

    private static async Task<Guid> PublicIdAsync(IServiceProvider sp, string no) =>
        await sp.GetRequiredService<AppDbContext>().Set<StockDocument>().AsNoTracking().Where(d => d.No == no).Select(d => d.PublicId).SingleAsync();

    /// <summary>Counts the Created rows of the document on the connection of the open transaction: not visible to another connection until it commits.</summary>
    private static async Task<int> RowsInThisTransactionAsync(IServiceProvider sp, string no) =>
        await sp.GetRequiredService<AppDbContext>().Set<AuditLog>().CountAsync(l => l.Action == AuditActions.DocumentCreated && l.EntityId == no);
}
