using Ardalis.Specification;
using Ims.Application;
using Ims.Domain.Tests.Stock;

namespace Ims.Domain.Tests.Identity;

/// <summary>
/// The stand-ins the sign-in and change-password handler tests share (DDD-24): a bag of services a handler or a subscriber is built from by the types of its constructor, a unit of work that does for a handler what
/// the real one does (at a save the events of the tracked roots go to the in-transaction handlers of the Application assembly, oldest first), the audit rows the real <c>AuditTrail</c> stages, and a caller
/// who is not signed in. A service a handler asks for that the bag does not hold fails loudly, so a handler that starts asking for more is noticed.
/// </summary>
internal sealed class ServiceBag
{
    private readonly List<object> _services = [];

    public ServiceBag Add(params object[] services)
    {
        _services.AddRange(services);
        return this;
    }

    public object Build(Type type)
    {
        var constructor = type.GetConstructors().Single();
        return constructor.Invoke(constructor.GetParameters().Select(p => _services.FirstOrDefault(p.ParameterType.IsInstanceOfType) ?? throw new InvalidOperationException($"{type.Name} asks for {p.ParameterType.Name}, which the test world does not hold")).ToArray());
    }

    public THandler Build<THandler>() => (THandler)Build(typeof(THandler));

    /// <summary>The in-transaction handlers of an event that the Application assembly declares, built from the bag.</summary>
    public IEnumerable<object> HandlersOf(Type eventType)
    {
        var contract = typeof(IDomainEventHandler<>).MakeGenericType(eventType);
        return typeof(IDomainEventHandler<>).Assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && contract.IsAssignableFrom(t)).Select(Build);
    }
}

/// <summary>What the real unit of work does for a handler: at a save the events of the tracked roots are handed to their handlers and the save is noted in the journal after them.</summary>
internal sealed class DispatchingWork(Func<IEnumerable<IAggregateRoot>> tracked, ServiceBag services, Journal journal) : IUnitOfWork
{
    public async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var roots = tracked().ToList();
        var raised = roots.SelectMany(r => r.RaisedEvents).OrderBy(e => e.Sequence).ToList();
        foreach (var root in roots) root.ClearDomainEvents();
        foreach (var (_, domainEvent) in raised)
            foreach (var handler in services.HandlersOf(domainEvent.GetType()))
                await (Task)typeof(IDomainEventHandler<>).MakeGenericType(domainEvent.GetType()).GetMethod("HandleAsync")!.Invoke(handler, [domainEvent, ct])!;
        journal.Add("save");
        return 1;
    }

    public Task<T> ExecuteAsync<T>(Func<Task<T>> work, CancellationToken ct = default) => work();
}

/// <summary>The audit rows the real <c>AuditTrail</c> stages; each one is noted in the journal at the moment it is staged.</summary>
internal sealed class AuditRows(Journal journal) : IRepository<AuditLog>
{
    public List<AuditLog> Added { get; } = [];

    /// <summary>The rows as (actor, action, entity type, entity id, raw before, raw after, time).</summary>
    public List<(string Actor, string Action, string EntityType, string EntityId, string? Before, string? After, DateTime At)> Rows() =>
        Added.Select(l => (l.Actor, l.Action, l.EntityType, l.EntityId, l.Before, l.After, l.At)).ToList();

    public void Add(AuditLog entity)
    {
        Added.Add(entity);
        journal.Add($"audit {entity.Action}");
    }

    public void AddRange(IEnumerable<AuditLog> entities) => throw new NotSupportedException();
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

/// <summary>Nobody is signed in when a person signs in: an audit row that does not name its actor itself would be written in the name of the system.</summary>
internal sealed class AnonymousCaller : ICurrentUser
{
    public bool IsAuthenticated => false;
    public int UserId => throw new NotSupportedException();
    public string Username => throw new NotSupportedException();
    public string Role => throw new NotSupportedException();
    public IReadOnlyCollection<int> WarehouseIds => throw new NotSupportedException();
    public bool CanAccessWarehouse(int warehouseId) => throw new NotSupportedException();
    public bool AllWarehouses => throw new NotSupportedException();
    public ActorRights Rights() => throw new NotSupportedException();
}
