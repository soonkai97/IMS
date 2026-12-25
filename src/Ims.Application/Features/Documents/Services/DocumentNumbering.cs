using Ims.Domain;
namespace Ims.Application.Features.Documents;

public sealed class DocumentNumbering(IRepository<DocumentSequence> sequences, ITransactionLocker locker, IClock clock) : IDocumentNumbering, IAppService
{
    public Task<DocumentNumber> NextAsync(DocumentType type, Warehouse warehouse, CancellationToken ct) => AllocateAsync(DocumentNumber.PrefixFor(type), warehouse, ct);

    public async Task<string> NextAsync(string prefix, Warehouse warehouse, CancellationToken ct) => (await AllocateAsync(prefix, warehouse, ct)).Value;

    private async Task<DocumentNumber> AllocateAsync(string prefix, Warehouse warehouse, CancellationToken ct)
    {
        var yearMonth = DocumentNumber.YearMonthOf(clock.UtcNow);
        // One allocation at a time per sequence: concurrent creates queue here instead of colliding and retrying.
        await locker.LockDocumentSequenceAsync(prefix, yearMonth, warehouse.Id, ct);
        var existing = await sequences.FirstOrDefaultAsync(new DocumentSequenceSpec(prefix, yearMonth, warehouse.Id), ct);
        var sequence = existing ?? DocumentSequence.Start(prefix, yearMonth, warehouse.Id);
        // The number is built BEFORE the sequence is taken or added: a number the column cannot hold is refused here and burns nothing.
        var number = DocumentNumber.Create(prefix, warehouse.Code, yearMonth, sequence.Peek());
        if (existing is null) sequences.Add(sequence);
        sequence.Next();
        return number;
    }
}
