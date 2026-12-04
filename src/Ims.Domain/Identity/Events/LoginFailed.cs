namespace Ims.Domain;

/// <summary>
/// A wrong password was given for an active account that is not locked, and the account carries no lock afterwards (<see cref="User.Authenticate"/>). Carries the public id and the username as stored, the actor of the
/// audit row. Never the password, the hash or what was typed.
/// </summary>
public sealed record LoginFailed(Guid UserId, string Username) : IDomainEvent;
