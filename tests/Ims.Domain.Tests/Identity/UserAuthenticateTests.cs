using static Ims.Domain.Tests.TestData;

namespace Ims.Domain.Tests.Identity;

/// <summary>
/// DDD-24: <see cref="User.Authenticate"/> decides a sign-in attempt from the account and one fact (was the password right), pure: no hashing, no clock, no I/O. The table is the decision of
/// <c>LoginHandler</c> as <c>LoginHandlerTests</c> pins it on <c>main</c>, asked of the aggregate: for every combination of active state, failed count, lock and password, the decision, the counters afterwards and
/// the events raised. The decision never trusts its caller's order: an inactive account is refused first, a lock beats a wrong password, and a right password changes nothing until <see cref="User.CompleteSignIn"/>.
/// </summary>
public class UserAuthenticateTests
{
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(-1), Open = TimeSpan.FromMinutes(7.5);

    public enum Lock { None, RanOut, On }

    private sealed record Case(bool Active, int FailedCount, Lock Lock, bool PasswordAccepted)
    {
        public override string ToString() => $"{(Active ? "active" : "inactive")}, failed {FailedCount}, lock {Lock}, {(PasswordAccepted ? "right" : "wrong")} password";
    }

    private static IEnumerable<Case> All() =>
        from active in new[] { true, false } from failed in new[] { 0, 4 } from lockState in Enum.GetValues<Lock>() from right in new[] { true, false } select new Case(active, failed, lockState, right);

    private static User NewUser(Case c)
    {
        var user = User.Create("  alice ", "alice@example.com", "Alice", NewRole(Roles.Clerk), "old-hash", isActive: c.Active).WithId(10);
        user.WithPrivate("FailedLoginCount", c.FailedCount);
        user.WithPrivate("LockoutUntil", c.Lock switch { Lock.None => (DateTime?)null, Lock.RanOut => Now + Stale, _ => Now + Open });
        return user;
    }

    /// <summary>The rules, written from the sign-in's story and not from the method: decision, failed count afterwards, lock afterwards and the one event raised (or none).</summary>
    private static (LoginDecision Decision, int Failed, Lock Lock, Type? Event) Rules(Case c)
    {
        if (!c.Active) return (LoginDecision.Inactive, c.FailedCount, c.Lock, null);
        if (c.Lock == Lock.On) return (LoginDecision.LockedOut, c.FailedCount, Lock.On, typeof(LoginRefusedWhileLocked));
        if (c.PasswordAccepted) return (LoginDecision.PasswordAccepted, c.FailedCount, c.Lock, null);
        var count = c.FailedCount + 1;
        return count >= 5
            ? (LoginDecision.WrongPasswordAndLockout, 0, Lock.On, typeof(AccountLockedOut))
            : c.Lock == Lock.RanOut ? (LoginDecision.WrongPasswordAndLockout, count, Lock.RanOut, typeof(AccountLockedOut)) : (LoginDecision.WrongPassword, count, Lock.None, typeof(LoginFailed));
    }

    private static Lock LockOf(DateTime? until) => until is null ? Lock.None : until > Now ? Lock.On : Lock.RanOut;

    [Fact]
    public void EveryCombination_GivesTheDecisionCountersAndEventThatTheRulesWrite()
    {
        var wrong = new List<string>();
        var count = 0;
        foreach (var c in All())
        {
            count++;
            var user = NewUser(c);
            user.ClearDomainEvents();
            var (decision, failed, lockState, eventType) = Rules(c);

            var actual = user.Authenticate(c.PasswordAccepted, Now);

            if (actual != decision) wrong.Add($"{c}: expected {decision}, got {actual}");
            if (user.FailedLoginCount != failed) wrong.Add($"{c}: failed count {user.FailedLoginCount}, expected {failed}");
            if (LockOf(user.LockoutUntil) != lockState) wrong.Add($"{c}: lock {LockOf(user.LockoutUntil)}, expected {lockState}");
            var raised = user.DomainEvents.Select(e => e.GetType()).ToList();
            if (!raised.SequenceEqual(eventType is null ? [] : [eventType])) wrong.Add($"{c}: raised [{string.Join(", ", raised.Select(t => t.Name))}], expected [{eventType?.Name}]");
            if (eventType is not null && user.DomainEvents.Count == 1 && user.DomainEvents[0] is { } e && e.GetType().GetProperty("UserId")!.GetValue(e) is Guid id && (id != user.PublicId || (string)e.GetType().GetProperty("Username")!.GetValue(e)! != "alice"))
                wrong.Add($"{c}: the event does not carry the public id and the stored username");
            if (user.PasswordHash != "old-hash") wrong.Add($"{c}: the hash was touched");
        }

        Assert.Equal(24, count);
        Assert.Equal(Enum.GetValues<LoginDecision>().Length, All().Select(c => Rules(c).Decision).Distinct().Count());   // the grid reaches every decision
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count} differ:{Environment.NewLine}{string.Join(Environment.NewLine, wrong.Take(15))}");
    }

    [Fact]
    public void ANewLock_EndsFifteenMinutesAfterTheAttempt_AndAStaleOrOpenLockKeepsItsTime()
    {
        var fifth = NewUser(new Case(true, 4, Lock.None, false));
        var stale = NewUser(new Case(true, 0, Lock.RanOut, false));
        var open = NewUser(new Case(true, 0, Lock.On, true));

        fifth.Authenticate(false, Now);
        stale.Authenticate(false, Now);
        open.Authenticate(true, Now);

        Assert.Equal(Now + User.LockoutDuration, fifth.LockoutUntil);
        Assert.Equal(Now + Stale, stale.LockoutUntil);   // no new lock: the old time stays until a sign-in succeeds
        Assert.Equal(Now + Open, open.LockoutUntil);
    }

    [Fact]
    public void ALockThatEndsAtTheMoment_IsNoLongerALock()
    {
        var user = NewUser(new Case(true, 0, Lock.On, true));
        user.WithPrivate("LockoutUntil", Now);   // until > now is false at the exact moment

        Assert.Equal(LoginDecision.PasswordAccepted, user.Authenticate(true, Now));
    }

    [Fact]
    public void ARightPassword_ChangesNothingAndRaisesNothing_UntilTheSignInIsCompleted()
    {
        var user = NewUser(new Case(true, 3, Lock.RanOut, true));
        user.ClearDomainEvents();

        Assert.Equal(LoginDecision.PasswordAccepted, user.Authenticate(true, Now));

        Assert.Equal(3, user.FailedLoginCount);
        Assert.Equal(Now + Stale, user.LockoutUntil);
        Assert.Empty(user.DomainEvents);
    }

    [Fact]
    public void CompleteSignIn_ClearsTheCountAndTheLock_AndRaisesLoginSucceededOnceWithTheIdAndTheStoredUsername()
    {
        var user = NewUser(new Case(true, 3, Lock.RanOut, true));
        user.ClearDomainEvents();

        user.CompleteSignIn();

        Assert.Equal(0, user.FailedLoginCount);
        Assert.Null(user.LockoutUntil);
        var succeeded = Assert.IsType<LoginSucceeded>(Assert.Single(user.DomainEvents));
        Assert.Equal((user.PublicId, "alice"), (succeeded.UserId, succeeded.Username));
    }

    [Fact]
    public void RegisterSuccessfulLoginAndRegisterFailedLogin_StillRaiseNothing_ForTheCallersThatCountWithoutDeciding()
    {
        var user = NewUser(new Case(true, 0, Lock.None, true));
        user.ClearDomainEvents();

        user.RegisterFailedLogin(Now);
        user.RegisterSuccessfulLogin();

        Assert.Empty(user.DomainEvents);
    }

    [Fact]
    public void ChangePassword_StoresTheHash_ClearsTheCountAndTheLock_AndRaisesUserPasswordChangedWithNoSecret()
    {
        var user = NewUser(new Case(true, 3, Lock.RanOut, true));
        user.ClearDomainEvents();

        user.ChangePassword("new-hash");

        Assert.Equal(("new-hash", 0), (user.PasswordHash, user.FailedLoginCount));
        Assert.Null(user.LockoutUntil);
        var changed = Assert.IsType<UserPasswordChanged>(Assert.Single(user.DomainEvents));
        Assert.Equal((user.PublicId, "alice"), (changed.UserId, changed.Username));
        Assert.DoesNotContain("hash", changed.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnAdministratorsReset_ThroughUpdate_RaisesOnlyUserUpdated_AsItAlwaysWroteNoPasswordChangedRow()
    {
        var user = NewUser(new Case(true, 2, Lock.None, true));
        user.ClearDomainEvents();

        user.Update("alice", "alice@example.com", "Alice", user.Role, isActive: true, allWarehouses: false, warehouseIds: [], passwordHash: "reset-hash");

        Assert.IsType<UserUpdated>(Assert.Single(user.DomainEvents));
        Assert.Equal(("reset-hash", 2), (user.PasswordHash, user.FailedLoginCount));   // a reset leaves the counters as they are, as it always did
    }

    [Theory]
    [InlineData(900, 15)]    // the whole lock
    [InlineData(899, 15)]    // a second less still counts up
    [InlineData(450, 8)]     // seven and a half minutes
    [InlineData(61, 2)]
    [InlineData(60, 1)]
    [InlineData(10, 1)]
    [InlineData(1, 1)]       // never below one while the lock is on
    public void LockoutMinutesLeft_CountsUp_AndIsNeverBelowOneWhileLocked(int secondsLeft, int minutes)
    {
        var user = NewUser(new Case(true, 0, Lock.On, true));
        user.WithPrivate("LockoutUntil", Now.AddSeconds(secondsLeft));

        Assert.Equal(minutes, user.LockoutMinutesLeft(Now));
    }

    [Theory]
    [InlineData(Lock.None)]
    [InlineData(Lock.RanOut)]
    public void LockoutMinutesLeft_IsZero_WhenTheAccountIsNotLocked(Lock lockState) =>
        Assert.Equal(0, NewUser(new Case(true, 0, lockState, true)).LockoutMinutesLeft(Now));

    [Fact]
    public void LockoutMinutesLeft_IsZero_AtTheMomentTheLockEnds()
    {
        var user = NewUser(new Case(true, 0, Lock.On, true));
        user.WithPrivate("LockoutUntil", Now);

        Assert.Equal(0, user.LockoutMinutesLeft(Now));
    }
}
