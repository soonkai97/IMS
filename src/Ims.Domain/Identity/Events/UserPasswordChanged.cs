namespace Ims.Domain;

/// <summary>
/// A signed-in person changed their own password (<see cref="User.ChangePassword"/>). An administrator's reset goes through <see cref="User.Update"/> and raises no such event. Carries the public id and the username as
/// stored, the actor of the audit row. Never the old or the new password or hash.
/// </summary>
public sealed record UserPasswordChanged(Guid UserId, string Username) : IDomainEvent;
