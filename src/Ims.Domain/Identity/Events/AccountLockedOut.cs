namespace Ims.Domain;

/// <summary>
/// A wrong password was given for an active account that is not locked, and the account carries a lock afterwards (<see cref="User.Authenticate"/>): the fifth wrong password in a row started one, or the lock of an
/// earlier run has not been cleared yet (only a successful sign-in clears it, so the audit has always called that attempt a lockout too). Carries the public id and the username as stored, the actor of the audit row.
/// </summary>
public sealed record AccountLockedOut(Guid UserId, string Username) : IDomainEvent;
