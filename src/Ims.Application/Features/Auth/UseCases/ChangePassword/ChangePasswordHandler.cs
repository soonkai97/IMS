using Ims.Domain;
namespace Ims.Application.Features.Auth;

/// <summary>
/// A signed-in user changes their own password. A wrong current password counts as a failed login (so a stolen token cannot be used
/// to guess it), and a successful change ends every session of the user. The row of the change is written by the audit subscriber for the user's event, in the name of the person.
/// </summary>
public sealed class ChangePasswordHandler(IRepository<User> users, IRepository<RefreshToken> tokens, IPasswordHasher hasher, ICurrentUser current,
    IClock clock, IUnitOfWork uow) : ICommandHandler<ChangePasswordCommand, Unit>
{
    public async Task<Unit> HandleAsync(ChangePasswordCommand cmd, CancellationToken ct)
    {
        var user = await users.FirstOrDefaultAsync(new UserWithWarehousesSpec(current.UserId), ct) ?? throw new UnauthorizedException(Messages.SessionExpired);
        var now = clock.UtcNow;
        if (user.IsLockedOut(now)) throw new UnauthorizedException(Messages.InvalidCredentials);

        if (!hasher.Verify(user.PasswordHash, cmd.Body.CurrentPassword))
        {
            user.RegisterFailedLogin(now);
            await uow.SaveChangesAsync(ct);
            throw new ValidationException(Messages.CurrentPasswordWrong);
        }

        user.ChangePassword(hasher.Hash(cmd.Body.NewPassword));
        foreach (var token in await tokens.ListAsync(new ActiveRefreshTokensOfUserSpec(user.Id, now), ct)) token.Revoke(now);
        await uow.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
