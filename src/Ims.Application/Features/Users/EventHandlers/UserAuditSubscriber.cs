using Ims.Domain;
namespace Ims.Application.Features.Users;

/// <summary>
/// Writes the audit row of a user created or saved (DDD-15, docs/architecture/ddd-roadmap.md 2.4, 2.5). It runs INSIDE the transaction of the use case, before the unit of work saves, so the row is written by the same
/// save as the change and commits or rolls back with it (AUTH-03). It reads ONLY the facts of the event (never an entity, never a <c>REC_*</c> column, never the password or its hash: the event carries neither) and stages
/// the row through <see cref="IAuditTrail"/> as the handlers did before: the same action, entity type, entity id (the public id of the user), the same Before and After keys in the same order, and the actor and the time
/// are read from the current user and the clock at this moment. DDD-24 adds the own password change (<c>user.password-changed</c>) and the four sign-in rows (<c>login.success</c>, <c>login.failed</c>, <c>login.lockout</c>, <c>login.locked</c>): they have no Before and no After, and the actor is the person, taken from the event.
/// </summary>
public sealed class UserAuditSubscriber(IAuditTrail audit) : IAppService, IDomainEventHandler<UserCreated>, IDomainEventHandler<UserUpdated>, IDomainEventHandler<UserPasswordChanged>,
    IDomainEventHandler<LoginSucceeded>, IDomainEventHandler<LoginFailed>, IDomainEventHandler<AccountLockedOut>, IDomainEventHandler<LoginRefusedWhileLocked>
{
    public Task HandleAsync(UserCreated domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.UserCreated, AuditEntities.User, domainEvent.UserId.ToString(), after: new { domainEvent.Username, Role = domainEvent.RoleCode, domainEvent.AllWarehouses });
        return Task.CompletedTask;
    }

    public Task HandleAsync(UserUpdated domainEvent, CancellationToken ct)
    {
        audit.Record(AuditActions.UserUpdated, AuditEntities.User, domainEvent.UserId.ToString(), Summary(domainEvent.Before), Summary(domainEvent.After));
        return Task.CompletedTask;
    }

    public Task HandleAsync(UserPasswordChanged domainEvent, CancellationToken ct) => Person(AuditActions.PasswordChanged, domainEvent.UserId, domainEvent.Username);

    public Task HandleAsync(LoginSucceeded domainEvent, CancellationToken ct) => Person(AuditActions.LoginSuccess, domainEvent.UserId, domainEvent.Username);

    public Task HandleAsync(LoginFailed domainEvent, CancellationToken ct) => Person(AuditActions.LoginFailed, domainEvent.UserId, domainEvent.Username);

    public Task HandleAsync(AccountLockedOut domainEvent, CancellationToken ct) => Person(AuditActions.LoginLockout, domainEvent.UserId, domainEvent.Username);

    public Task HandleAsync(LoginRefusedWhileLocked domainEvent, CancellationToken ct) => Person(AuditActions.LoginLocked, domainEvent.UserId, domainEvent.Username);

    /// <summary>A row about the person themselves, with no Before and no After and the person as the actor: nobody is signed in when a person signs in, and the row of an own password change always named them.</summary>
    private Task Person(string action, Guid userId, string username)
    {
        audit.Record(action, AuditEntities.User, userId.ToString(), actor: username);
        return Task.CompletedTask;
    }

    /// <summary>Both sides of an update, keys in the order the handler always wrote them.</summary>
    private static object Summary(UserSummary summary) => new { summary.Username, Role = summary.RoleCode, summary.AllWarehouses, summary.IsActive, Warehouses = summary.WarehouseIds };
}
