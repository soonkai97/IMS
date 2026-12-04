using Ims.Application;
using Ims.Application.Features.Audit;
using Ims.Application.Features.Auth;
using Ims.Domain.Tests.Stock;
using Microsoft.Extensions.Logging.Abstractions;
using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Identity;

/// <summary>
/// DDD-24, characterization: <c>ChangePasswordHandler</c> as it is on <c>main</c>, before the change of the hash and its audit row move into the user. For every combination of failed count (0, one short of the lock),
/// lock (none, one that ran out, one still on) and current password (right, wrong): the same exception and sentence, the same counters afterwards, the same row (in the name of the person, no Before, no After) and
/// the same order of steps. A locked account is refused BEFORE the current password is checked, a wrong current password counts as a failed login and writes no row, and a good change revokes every active session of the
/// user and no one else's. <c>LoginAuditRowsTests</c> (Api) proves the same through the whole stack.
/// </summary>
public class ChangePasswordHandlerTests
{
    private const string Current = "current-password", NewPassword = "new-password", Wrong = "not-it";

    private enum Lock { None, RanOut, On }

    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(-1), Open = TimeSpan.FromMinutes(7.5);

    private sealed record Case(int FailedCount, Lock Lock, bool CurrentRight)
    {
        public override string ToString() => $"failed {FailedCount}, lock {Lock}, {(CurrentRight ? "right" : "wrong")} current password";
    }

    private static IEnumerable<Case> All() =>
        from failed in new[] { 0, 4 } from lockState in Enum.GetValues<Lock>() from right in new[] { true, false } select new Case(failed, lockState, right);

    [Fact]
    public async Task EveryCombination_GivesTheAnswerRowCountersAndStepsThatTheRulesWrite()
    {
        var wrong = new List<string>();
        var count = 0;
        foreach (var c in All())
        {
            count++;
            var journal = new Journal();
            var user = User.Create("alice", "alice@example.test", "Alice", NewRole(), "hash:" + Current).WithId(10);
            user.WithPrivate("FailedLoginCount", c.FailedCount);
            user.WithPrivate("LockoutUntil", c.Lock switch { Lock.None => (DateTime?)null, Lock.RanOut => Now + Stale, _ => Now + Open });
            user.ClearDomainEvents();
            var mine = new[] { RefreshToken.Issue(10, "t1", Now).WithId(1), RefreshToken.Issue(10, "t2", Now).WithId(2) };
            var revokedEarlier = RefreshToken.Issue(10, "t3", Now.AddDays(-1)).WithId(3);
            revokedEarlier.Revoke(Now.AddHours(-5));
            var expired = RefreshToken.Issue(10, "t4", Now.AddDays(-400)).WithId(4);
            var someoneElses = RefreshToken.Issue(11, "t5", Now).WithId(5);
            var logs = new AuditRows(journal);
            var bag = new ServiceBag();
            bag.Add(new IdentityStore<User>([user], journal), new IdentityStore<RefreshToken>([.. mine, revokedEarlier, expired, someoneElses], journal), new Hasher(journal), new FullAccessCaller(10), new FakeClock(),
                new DispatchingWork(() => new IAggregateRoot[] { user }, bag, journal), logs, new AuditTrail(logs, new FullAccessCaller(10), new FakeClock(), NullLogger<AuditTrail>.Instance));

            Exception? thrown = null;
            try { await bag.Build<ChangePasswordHandler>().HandleAsync(new ChangePasswordCommand(new ChangePasswordRequest(c.CurrentRight ? Current : Wrong, NewPassword)), CancellationToken.None); }
            catch (Exception e) when (e is UnauthorizedException or ValidationException) { thrown = e; }

            string[] steps;
            string? row = null;
            (int Failed, Lock Lock, string Hash) end;
            if (c.Lock == Lock.On)
            {
                (steps, end) = ([], (c.FailedCount, Lock.On, "hash:" + Current));
                if (thrown is not UnauthorizedException { Message: Messages.InvalidCredentials }) wrong.Add($"{c}: expected the generic 401, got {thrown?.GetType().Name}: {thrown?.Message}");
            }
            else if (!c.CurrentRight)
            {
                var failed = c.FailedCount + 1;
                var locks = failed >= 5;
                (steps, end) = (["verify", "save"], (locks ? 0 : failed, locks ? Lock.On : c.Lock, "hash:" + Current));
                if (thrown is not ValidationException { Message: Messages.CurrentPasswordWrong }) wrong.Add($"{c}: expected the wrong-current-password 400, got {thrown?.GetType().Name}: {thrown?.Message}");
            }
            else
            {
                (steps, end, row) = (["verify", "list tokens", "audit user.password-changed", "save"], (0, Lock.None, "hash:" + NewPassword), "user.password-changed");
                if (thrown is not null) wrong.Add($"{c}: expected success, got {thrown.GetType().Name}: {thrown.Message}");
            }

            if (!steps.SequenceEqual(journal)) wrong.Add($"{c}: expected steps [{string.Join(", ", steps)}], got [{string.Join(", ", journal)}]");
            var wanted = row is null ? [] : new[] { ("alice", row, "User", user.PublicId.ToString(), (string?)null, (string?)null, Now) }.ToList();
            if (!wanted.SequenceEqual(logs.Rows())) wrong.Add($"{c}: expected rows [{string.Join("; ", wanted)}], got [{string.Join("; ", logs.Rows())}]");
            var lockNow = user.LockoutUntil is null ? Lock.None : user.LockoutUntil > Now ? Lock.On : Lock.RanOut;
            if ((user.FailedLoginCount, lockNow, user.PasswordHash) != end) wrong.Add($"{c}: ended as ({user.FailedLoginCount}, {lockNow}, {user.PasswordHash}), expected {end}");
            if (end.Lock == Lock.On && c.Lock != Lock.On && user.LockoutUntil != Now + User.LockoutDuration) wrong.Add($"{c}: the new lock ends {user.LockoutUntil:o}");
            var revoked = c.Lock != Lock.On && c.CurrentRight;
            if (mine.All(t => t.RevokedAt == Now) != revoked || (!revoked && mine.Any(t => t.RevokedAt is not null))) wrong.Add($"{c}: the sessions of the person are {(mine.All(t => t.RevokedAt == Now) ? "revoked" : "kept")}");
            if (revokedEarlier.RevokedAt != Now.AddHours(-5)) wrong.Add($"{c}: a session revoked earlier got a new time");
            if (expired.RevokedAt is not null || someoneElses.RevokedAt is not null) wrong.Add($"{c}: a session that is not an active one of the person was revoked");
        }

        Assert.Equal(12, count);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count} differ:{Environment.NewLine}{string.Join(Environment.NewLine, wrong.Take(15))}");
    }

    private sealed class Hasher(Journal journal) : IPasswordHasher
    {
        public string Hash(string password) => "hash:" + password;

        public bool Verify(string hash, string password)
        {
            journal.Add("verify");
            return hash == "hash:" + password;
        }
    }
}
