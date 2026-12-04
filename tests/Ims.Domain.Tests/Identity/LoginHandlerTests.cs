using Ims.Application;
using Ims.Application.Features.Audit;
using Ims.Application.Features.Auth;
using Ims.Domain.Tests.Stock;
using Microsoft.Extensions.Logging.Abstractions;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Identity;

/// <summary>
/// DDD-24, characterization: <c>LoginHandler</c> as it is on <c>main</c>, before the decision moves into <c>User.Authenticate</c> and the rows into domain events. Green before the change and green after it:
/// for every combination of account (unknown, inactive, active), failed count, lock (none, one that ran out, one still on) and password (right, wrong) and of a live role (a role that is gone), the same
/// exception and sentence, the same counters on the user afterwards, the same audit row (actor, action, entity, raw Before and After, time) and the SAME ORDER of the steps in one journal: the password is
/// verified before anything is decided (against a dummy hash for an unknown or inactive account, so every refusal costs one verify), the rights are read before a success is written, and a row is staged
/// before the one save. The unit of work stand-in does what the real one does for a handler: at a save the events of the tracked roots go to the in-transaction handlers of the Application assembly.
/// <c>Ims.Api.Tests</c> (<c>LoginAuditRowsTests</c>, <c>LockoutTests</c>, <c>NoLiveRoleTests</c>) prove the rows, the counters and the bodies through the whole stack.
/// </summary>
public class LoginHandlerTests
{
    private const string Right = "right-password", Wrong = "wrong-password", UserHash = "hash:" + Right;
    private const int Failed = 4;   // one wrong password short of the lock

    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(-1), Open = TimeSpan.FromMinutes(7.5);

    private enum Kind { Unknown, Inactive, Active }

    private enum Lock { None, RanOut, On }

    private sealed record Case(Kind Kind, int FailedCount, Lock Lock, bool PasswordRight, bool LiveRole)
    {
        public override string ToString() => $"{Kind}, failed {FailedCount}, lock {Lock}, {(PasswordRight ? "right" : "wrong")} password, {(LiveRole ? "live" : "dead")} role";
    }

    private enum Answer { Refused, Locked, Success }

    /// <summary>What the person is told, what is staged, what the user ends as: written from the rules, not from the handler.</summary>
    private sealed record Expected(Answer Answer, string? Row, int FailedCount, Lock Lock, string[] Steps);

    private static IEnumerable<Case> All()
    {
        foreach (var right in new[] { true, false })
            yield return new Case(Kind.Unknown, 0, Lock.None, right, true);
        foreach (var kind in new[] { Kind.Inactive, Kind.Active })
            foreach (var failed in new[] { 0, Failed })
                foreach (var lockState in Enum.GetValues<Lock>())
                    foreach (var right in new[] { true, false })
                        foreach (var live in new[] { true, false })
                            yield return new Case(kind, failed, lockState, right, live);
    }

    private static Expected Rules(Case c)
    {
        if (c.Kind != Kind.Active) return new Expected(Answer.Refused, null, c.FailedCount, c.Lock, ["verify dummy"]);   // one verify against a hash that is nobody's, nothing written
        if (c.Lock == Lock.On) return new Expected(c.PasswordRight ? Answer.Locked : Answer.Refused, "login.locked", c.FailedCount, Lock.On, ["verify user", "audit login.locked", "save"]);
        if (!c.PasswordRight)
        {
            var count = c.FailedCount + 1;
            var locks = count >= 5;   // the fifth wrong password in a row starts a lock and the count starts again
            var row = locks || c.Lock == Lock.RanOut ? "login.lockout" : "login.failed";   // a lock that ran out is still on the row until a sign-in succeeds: audited as a lockout, as it always was
            return new Expected(Answer.Refused, row, locks ? 0 : count, locks ? Lock.On : c.Lock, ["verify user", $"audit {row}", "save"]);
        }
        if (!c.LiveRole) return new Expected(Answer.Refused, null, c.FailedCount, c.Lock, ["verify user", "snapshot"]);   // nothing written, nothing reset
        return new Expected(Answer.Success, "login.success", 0, Lock.None, ["verify user", "snapshot", "audit login.success", "save", "issue"]);
    }

    [Fact]
    public async Task EveryCombination_GivesTheAnswerRowCountersAndStepsThatTheRulesWrite()
    {
        var wrong = new List<string>();
        var count = 0;
        foreach (var c in All())
        {
            count++;
            var world = new World(c);
            var expected = Rules(c);

            var (result, thrown) = await world.RunAsync();

            var answer = thrown switch { null => Answer.Success, AccountLockedException => Answer.Locked, UnauthorizedException => Answer.Refused, _ => throw new InvalidOperationException($"{c}: {thrown}") };
            if (answer != expected.Answer) wrong.Add($"{c}: expected {expected.Answer}, got {answer}");
            if (answer == Answer.Refused && thrown!.Message != Messages.InvalidCredentials) wrong.Add($"{c}: refused with '{thrown.Message}'");
            if (answer == Answer.Success && !ReferenceEquals(result, world.Issued)) wrong.Add($"{c}: the result is not what the issuer made");
            if (!expected.Steps.SequenceEqual(world.Steps)) wrong.Add($"{c}: expected steps [{string.Join(", ", expected.Steps)}], got [{string.Join(", ", world.Steps)}]");

            var rows = world.Logs.Rows();
            var wanted = expected.Row is null ? [] : new[] { ("alice", expected.Row, "User", world.User!.PublicId.ToString(), (string?)null, (string?)null, Now) }.ToList();
            if (!wanted.SequenceEqual(rows)) wrong.Add($"{c}: expected rows [{string.Join("; ", wanted)}], got [{string.Join("; ", rows)}]");

            if (world.User is { } user)
            {
                if (user.FailedLoginCount != expected.FailedCount) wrong.Add($"{c}: failed count {user.FailedLoginCount}, expected {expected.FailedCount}");
                if (LockOf(user.LockoutUntil) != expected.Lock) wrong.Add($"{c}: lock {LockOf(user.LockoutUntil)}, expected {expected.Lock}");
                if (expected.Lock == Lock.On && c.Lock != Lock.On && user.LockoutUntil != Now + User.LockoutDuration) wrong.Add($"{c}: the new lock ends {user.LockoutUntil:o}");
                if (c.Lock == Lock.RanOut && expected.Lock == Lock.RanOut && user.LockoutUntil != Now + Stale) wrong.Add($"{c}: the old lock time was changed to {user.LockoutUntil:o}");
                if (c.Lock == Lock.On && user.LockoutUntil != Now + Open) wrong.Add($"{c}: the lock still on was changed to {user.LockoutUntil:o}");
            }
        }

        Assert.Equal(50, count);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count} differ:{Environment.NewLine}{string.Join(Environment.NewLine, wrong.Take(15))}");
    }

    /// <summary>The lock state of a stored time: none, one in the past or one still on (the lock a failed attempt starts counts as on).</summary>
    private static Lock LockOf(DateTime? until) => until is null ? Lock.None : until > Now ? Lock.On : Lock.RanOut;

    [Theory]
    [InlineData(15 * 60, 15)]            // the whole lock: 15
    [InlineData(15 * 60 - 1, 15)]        // a second less still rounds up
    [InlineData(7 * 60 + 30, 8)]
    [InlineData(61, 2)]
    [InlineData(60, 1)]
    [InlineData(10, 1)]
    [InlineData(1, 1)]
    public async Task ARightPasswordWhileLocked_NamesTheMinutesLeftRoundedUpAndNeverBelowOne(int secondsLeft, int minutes)
    {
        var world = new World(new Case(Kind.Active, 0, Lock.On, true, true), lockEndsIn: TimeSpan.FromSeconds(secondsLeft));

        var (_, thrown) = await world.RunAsync();

        var locked = Assert.IsType<AccountLockedException>(thrown);
        Assert.Equal(minutes, locked.RetryAfterMinutes);
        Assert.Equal(Messages.AccountLockedFor(minutes), locked.Message);
    }

    [Fact]
    public async Task AnUnknownAndAnInactiveAccount_AreVerifiedAgainstTheSameDummyHashOnEveryCall_NeverTheHashOfAnAccount()
    {
        var verified = new List<string>();
        foreach (var kind in new[] { Kind.Unknown, Kind.Inactive, Kind.Unknown, Kind.Inactive })
        {
            var world = new World(new Case(kind, 0, Lock.None, true, true));
            await world.RunAsync();
            verified.AddRange(world.VerifiedHashes);
        }

        Assert.Equal(4, verified.Count);
        Assert.Single(verified.Distinct());            // made once, kept
        Assert.NotEqual(UserHash, verified[0]);         // not the hash of the inactive account: whatever the password, the person gets no signal
        Assert.StartsWith("hash:", verified[0]);
    }

    [Fact]
    public async Task AWrongPasswordForAnActiveAccount_IsVerifiedAgainstTheHashOfTheAccount()
    {
        var world = new World(new Case(Kind.Active, 0, Lock.None, false, true));

        await world.RunAsync();

        Assert.Equal([UserHash], world.VerifiedHashes);
    }

    [Fact]
    public async Task TheLoginKey_IsTrimmedAndLowerCased_AndMatchesTheUsernameOrTheEmail()
    {
        foreach (var key in new[] { "  ALICE ", "Alice@Example.Test" })
        {
            var world = new World(new Case(Kind.Active, 0, Lock.None, true, true), key: key);

            var (result, thrown) = await world.RunAsync();

            Assert.Null(thrown);
            Assert.Same(world.Issued, result);
        }
    }

    // ----- the world of one attempt -----
    private sealed class World
    {
        private readonly Case _case;
        private readonly string _key;
        private readonly Journal _journal = new();
        private readonly List<User> _rows = [];
        private readonly ServiceBag _bag = new();

        public World(Case c, TimeSpan? lockEndsIn = null, string key = "alice")
        {
            _case = c;
            _key = key;
            if (c.Kind != Kind.Unknown)
            {
                var user = User.Create("alice", "alice@example.test", "Alice", NewRole(), UserHash, isActive: c.Kind == Kind.Active).WithId(10);
                user.WithPrivate("FailedLoginCount", c.FailedCount);
                user.WithPrivate("LockoutUntil", c.Lock switch { Lock.None => (DateTime?)null, Lock.RanOut => Now + Stale, _ => Now + (lockEndsIn ?? Open) });
                user.ClearDomainEvents();
                _rows.Add(user);
                User = user;
            }
            // a second account with a similar name that must never be matched
            _rows.Add(User.Create("alice2", "alice2@example.test", "Alice Two", NewRole(), "hash:other").WithId(11));
            Logs = new AuditRows(_journal);
            Issued = new AuthResult("access", Now.AddMinutes(5), "refresh", new UserInfo(Guid.NewGuid(), "alice", "Alice", Roles.Clerk, Roles.Clerk, [], false, [], []));
            _bag.Add(new IdentityStore<User>(_rows, _journal), new Hasher(_journal, VerifiedHashes), new Issuer(_journal, Issued), new Snapshots(_journal, c.LiveRole), new Tokens(),
                new DispatchingWork(() => _rows.OfType<IAggregateRoot>(), _bag, _journal), new FakeClock(), Logs,
                new AuditTrail(Logs, new AnonymousCaller(), new FakeClock(), NullLogger<AuditTrail>.Instance), NullLogger<LoginHandler>.Instance);
        }

        public User? User { get; }
        public AuditRows Logs { get; }
        public AuthResult Issued { get; }
        public List<string> VerifiedHashes { get; } = [];
        public List<string> Steps => _journal;

        public async Task<(AuthResult? Result, Exception? Thrown)> RunAsync()
        {
            var handler = _bag.Build<LoginHandler>();
            try
            {
                return (await handler.HandleAsync(new LoginCommand(new LoginRequest(_key, _case.PasswordRight ? Right : Wrong)), CancellationToken.None), null);
            }
            catch (Exception e) when (e is UnauthorizedException)
            {
                return (null, e);
            }
        }
    }
    private sealed class Hasher(Journal journal, List<string> verified) : IPasswordHasher
    {
        public string Hash(string password) => "hash:" + password;

        public bool Verify(string hash, string password)
        {
            verified.Add(hash);
            journal.Add(hash == UserHash ? "verify user" : "verify dummy");
            return hash == "hash:" + password;
        }
    }

    private sealed class Tokens : ITokenService
    {
        public string CreateAccessToken(string username, AccessSnapshot access, out DateTime expiresAt) => throw new NotSupportedException();
        public string CreateRefreshTokenValue() => throw new NotSupportedException();
        public string Hash(string value) => "0123456789abcdef" + value;
    }

    private sealed class Snapshots(Journal journal, bool live) : IAccessSnapshotLoader
    {
        public Task<AccessSnapshot?> LoadAsync(int userId, CancellationToken ct)
        {
            journal.Add("snapshot");
            return Task.FromResult(live ? new AccessSnapshot(userId, Roles.Clerk, Roles.Clerk, EffectivePermissions.Compute([]), false, []) : null);
        }
    }

    private sealed class Issuer(Journal journal, AuthResult result) : IAuthTokenIssuer
    {
        public Task<AuthResult> IssueAsync(User user, AccessSnapshot access, CancellationToken ct)
        {
            journal.Add("issue");
            return Task.FromResult(result);
        }
    }
}
