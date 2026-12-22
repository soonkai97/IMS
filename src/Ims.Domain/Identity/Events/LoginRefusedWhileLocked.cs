namespace Ims.Domain;

/// <summary>
/// A sign-in was refused because the account is locked, whatever the password (<see cref="User.Authenticate"/>); nothing on the account changes. Carries the public id and the username as stored, the actor of the audit row.
/// </summary>
public sealed record LoginRefusedWhileLocked(Guid UserId, string Username) : IDomainEvent;
