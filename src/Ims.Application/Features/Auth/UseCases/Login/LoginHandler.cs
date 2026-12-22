using Ims.Domain;
using Microsoft.Extensions.Logging;
namespace Ims.Application.Features.Auth;

/// <summary>
/// Login by username or email; 5 wrong passwords lock the account temporarily. Failed attempts are counted inside a retried
/// transaction (the user row has a concurrency token), so parallel wrong passwords cannot all read the same counter and dodge the lock.
/// A user whose role is gone or inactive cannot sign in: the rights are read before anything is written, so there is no success audit row, no reset of the failed-login count and no refresh token.
/// Unknown users leave no audit row (that table is permanent and the text is attacker-chosen): they are logged with a short hash only.
/// The decision is the user's (<see cref="User.Authenticate"/>, DDD-24) and so are the rows (events, written by the audit subscriber in the same save); this handler does what the domain must not: it verifies the
/// password (always exactly once, and BEFORE anything is decided, so every refusal costs the same), reads the rights, saves and chooses the sentence, which for a locked account depends on whether the person knew the password.
/// </summary>
public sealed class LoginHandler(IRepository<User> users, IPasswordHasher hasher, IAuthTokenIssuer issuer, IAccessSnapshotLoader snapshots, ITokenService tokens, IUnitOfWork uow,
    IClock clock, ILogger<LoginHandler> log) : ICommandHandler<LoginCommand, AuthResult>
{
    // Verified against when the account does not exist or cannot sign in, so response time does not reveal which usernames are real.
    private static string? _dummyHash;

    private sealed record Attempt(User? User, string? Error, int? LockedForMinutes = null, AccessSnapshot? Access = null);

    public async Task<AuthResult> HandleAsync(LoginCommand cmd, CancellationToken ct)
    {
        var key = cmd.Body.Username.Trim().ToLowerInvariant();
        var attempt = await uow.ExecuteAsync(() => TryAsync(key, cmd.Body.Password, ct), ct);
        if (attempt.LockedForMinutes is { } minutes) throw new AccountLockedException(minutes);
        if (attempt.Error is not null) throw new UnauthorizedException(attempt.Error);
        return await issuer.IssueAsync(attempt.User!, attempt.Access!, ct);
    }

    private async Task<Attempt> TryAsync(string key, string password, CancellationToken ct)
    {
        var user = await users.FirstOrDefaultAsync(new UserByLoginSpec(key), ct);

        // The password is verified once, before anything is decided, and which hash it is verified against is chosen first: an unknown or inactive account is verified against a dummy hash,
        // so what the person typed costs the same time whether or not the account exists (the dummy is made by the same hasher, with the same cost). The clock is read before the verify, as it always was.
        var now = clock.UtcNow;
        var passwordOk = hasher.Verify(user is { IsActive: true } ? user.PasswordHash : DummyHash(), password);

        // One message for unknown user, inactive user and wrong password: no account enumeration.
        if (user is null) return Unknown(key);
        var decision = user.Authenticate(passwordOk, now);
        switch (decision)
        {
            case LoginDecision.Inactive:
                return Unknown(key);

            case LoginDecision.LockedOut:
                await uow.SaveChangesAsync(ct);
                // The lock is only disclosed to someone who knows the password; anyone else sees the generic message.
                return passwordOk
                    ? new Attempt(null, Messages.AccountLocked, LockedForMinutes: user.LockoutMinutesLeft(now))
                    : new Attempt(null, Messages.InvalidCredentials);

            case LoginDecision.WrongPassword or LoginDecision.WrongPasswordAndLockout:
                await uow.SaveChangesAsync(ct);
                return new Attempt(null, Messages.InvalidCredentials);

            case LoginDecision.PasswordAccepted:
                break;

            // Fails closed: a decision this handler does not know is never a sign-in (SignInFailsClosedTests).
            default:
                throw new InvalidOperationException($"Unhandled login decision {decision}.");
        }

        // The rights the token will carry are read first: with no live role there is nothing to write into a token, so nothing else is written either.
        var access = await snapshots.LoadAsync(user.Id, ct);
        if (access is null)
        {
            log.LogWarning("Login refused for user {UserId}: no live role", user.Id);
            return new Attempt(null, Messages.InvalidCredentials);
        }

        user.CompleteSignIn();
        await uow.SaveChangesAsync(ct);
        return new Attempt(user, null, Access: access);
    }

    private string DummyHash() => _dummyHash ??= hasher.Hash(Guid.NewGuid().ToString("N"));

    private Attempt Unknown(string key)
    {
        log.LogWarning("Login failed for an unknown or inactive account (key hash {KeyHash})", tokens.Hash(key)[..12]);
        return new Attempt(null, Messages.InvalidCredentials);
    }
}
