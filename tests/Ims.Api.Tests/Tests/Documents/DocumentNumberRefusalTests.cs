using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application;
using Ims.Application.Features.Documents;
using Ims.Domain;
using Ims.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ims.Api.Tests.Tests.Documents;

/// <summary>
/// BR-11, DDD-22: the number is built BEFORE the sequence is taken. A number the column cannot hold (<see cref="DocumentNumber.Create"/> refuses it) leaves the sequence as it was: nothing is added to the unit of work
/// for a sequence that does not exist yet, and a sequence that does is not moved, so no number is burned. A warehouse code is 20 characters at most, so the test makes a warehouse that is not (in memory only: it is never saved).
/// </summary>
[Collection(ApiCollection.Name)]
public class DocumentNumberRefusalTests(ApiFixture fixture)
{
    private static Warehouse WithACodeOfForty(Warehouse warehouse)
    {
        typeof(Warehouse).GetProperty(nameof(Warehouse.Code))!.SetValue(warehouse, new string('W', 40));
        return warehouse;
    }

    private async Task<(DomainException Refusal, int Tracked, int? LastNumberInMemory)> RefusedAsync(Guid warehouseId)
    {
        using var scope = fixture.Host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var numbering = scope.ServiceProvider.GetRequiredService<IDocumentNumbering>();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var warehouse = WithACodeOfForty(await db.Set<Warehouse>().AsNoTracking().SingleAsync(w => w.PublicId == warehouseId));

        var refusal = await Assert.ThrowsAsync<DomainException>(() => uow.ExecuteAsync(() => numbering.NextAsync(DocumentType.Receipt, warehouse, CancellationToken.None)));

        var sequences = db.ChangeTracker.Entries<DocumentSequence>().ToList();
        return (refusal, sequences.Count, sequences.SingleOrDefault()?.Entity.LastNumber);
    }

    private Task<int> SequenceRowsAsync(Guid warehouseId) =>
        fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM DocumentSequence WHERE WarehouseId = (SELECT Id FROM Warehouse WHERE PublicId = @id)", ("@id", warehouseId));

    [Fact]
    public async Task A_number_too_long_for_the_column_is_refused_and_a_new_sequence_is_not_even_added()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var warehouse = await s.NewWarehouseAsync();
        var product = await s.NewProductAsync();

        var (refusal, tracked, _) = await RefusedAsync(warehouse.Id);

        Assert.Equal(Messages.TextTooLong("Document number", Limits.DocumentNoMaxLength), refusal.Message);
        Assert.Equal(0, tracked);                                   // nothing was queued for the sequence that does not exist yet
        Assert.Equal(0, await SequenceRowsAsync(warehouse.Id));     // and nothing was stored
        Assert.EndsWith("-0001", (await s.DraftReceiptAsync(s.Admin, warehouse.Id, new Line(product.Id, 1m, 1m))).No); // the first number is still the first
    }

    [Fact]
    public async Task A_number_too_long_for_the_column_does_not_move_a_sequence_that_exists_so_no_number_is_burned()
    {
        var s = await StockScenario.CreateAsync(fixture);
        var warehouse = await s.NewWarehouseAsync();
        var product = await s.NewProductAsync();
        await s.DraftReceiptAsync(s.Admin, warehouse.Id, new Line(product.Id, 1m, 1m)); // RCV-...-0001

        var (_, tracked, lastNumber) = await RefusedAsync(warehouse.Id);

        Assert.Equal((1, 1), (tracked, lastNumber));                // loaded, and left at 1 in memory
        Assert.Equal(1, await fixture.Database.ScalarAsync<int>("SELECT LastNumber FROM DocumentSequence WHERE Prefix = 'RCV' AND WarehouseId = (SELECT Id FROM Warehouse WHERE PublicId = @id)", ("@id", warehouse.Id)));
        Assert.EndsWith("-0002", (await s.DraftReceiptAsync(s.Admin, warehouse.Id, new Line(product.Id, 1m, 1m))).No); // no gap
    }
}
