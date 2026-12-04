namespace Ims.Domain;

/// <summary>
/// A person signed in: the password was right, the account was not locked and the rights for the token were read (<see cref="User.CompleteSignIn"/>). Carries the public id and the username as stored, which is the actor of
/// the audit row (nobody is signed in yet, so the person who signs in is the actor). Never the password or its hash.
/// </summary>
public sealed record LoginSucceeded(Guid UserId, string Username) : IDomainEvent;
