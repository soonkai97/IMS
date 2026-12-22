using System.Net;
using Ims.Api.Tests.Builders;
using Ims.Api.Tests.Harness;
using Ims.Application.Features.Auth;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Api.Tests.Tests.Auth;

/// <summary>
/// DDD-24, a characterization: what a sign-in and a change of one's own password write and answer TODAY, pinned before the decision moves into <c>User.Authenticate</c> and the audit rows into domain events.
/// Nothing here states a wish; it states what <c>main</c> does, and every status, body, row and counter must stay byte for byte the same after the change.
/// <para>
/// The audit rows are read straight from the <c>AuditLogs</c> table in the order of their <c>Id</c> as (actor, action, entity type, entity id, before, after) with <c>Before</c> and <c>After</c> as raw strings. Each
/// test has an account of its own, so "every row of this actor since the mark" is the trail of the test. A sign-in names the person who signs in as the actor (nobody is signed in yet). Also pinned: the counters
/// on the user row (failed count, lockout time) after every kind of attempt, what an unknown or inactive account leaves behind (no row, no counter), and the quirk that a lock that ran out is still a lock to the
/// audit (<c>login.lockout</c> for the next wrong password) until a sign-in succeeds.
/// </para>
/// </summary>
[Collection(ApiCollection.Name)]
public class LoginAuditRowsTests(ApiFixture fixture)
{
    private const string Generic = "Invalid username or password.";

    private readonly AccountFactory _accounts = new(fixture);

    private sealed record Pinned(string Actor, string Action, string EntityType, string EntityId, string? Before, string? After);

    private static Pinned Row(TestAccount who, string action) => new(who.Username, action, "User", who.Id.ToString(), null, null);

    private Task<long> MarkAsync() => fixture.Database.ScalarAsync<long>("SELECT ISNULL(MAX(Id), 0) FROM AuditLogs");

    private async Task<List<Pinned>> TrailAsync(long mark, string actor)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Actor, Action, EntityType, EntityId, [Before], [After], [At] FROM AuditLogs WHERE Id > @mark AND Actor = @actor ORDER BY Id";
        command.Parameters.AddWithValue("@mark", mark);
        command.Parameters.AddWithValue("@actor", actor);
        var rows = new List<Pinned>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Assert.True(Math.Abs((DateTime.UtcNow - reader.GetDateTime(6)).TotalMinutes) < 10, $"At {reader.GetDateTime(6):o} is not a recent UTC time");
            rows.Add(new Pinned(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        }
        return rows;
    }

    private Task<int> FailedAsync(TestAccount who) => fixture.Database.ScalarAsync<int>("SELECT FailedLoginCount FROM [User] WHERE PublicId = @p", ("@p", who.Id));

    private async Task<DateTime?> LockoutAsync(TestAccount who)
    {
        var value = await fixture.Database.ScalarAsync<DateTime?>("SELECT LockoutUntil FROM [User] WHERE PublicId = @p", ("@p", who.Id));
        return value;
    }

    private Task<int> TokensAsync(TestAccount who, bool onlyActive = false) =>
        fixture.Database.ScalarAsync<int>($"SELECT COUNT(*) FROM RefreshToken t JOIN [User] u ON u.Id = t.UserId WHERE u.PublicId = @p{(onlyActive ? " AND t.RevokedAt IS NULL" : "")}", ("@p", who.Id));

    private Task<int> LoginRowsSinceAsync(long mark) =>
        fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE Id > @mark AND (Action LIKE 'login.%' OR Action = 'user.password-changed')", ("@mark", mark));

    private Task ExpireTheLockAsync(TestAccount who) =>
        fixture.Database.ExecuteAsync("UPDATE [User] SET LockoutUntil = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE PublicId = @p", ("@p", who.Id));

    private async Task WrongAsync(TestAccount who, int times)
    {
        for (var i = 0; i < times; i++) (await fixture.Anonymous().Auth.LoginAsync(who.Username, "wrong-" + i)).ShouldBeProblem(HttpStatusCode.Unauthorized);
    }

    // ===== success =====
    [Fact]
    public async Task A_good_password_writes_one_login_success_row_in_the_name_of_the_person_clears_the_counters_and_leaves_one_active_refresh_token()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 3);
        Assert.Equal(3, await FailedAsync(account));
        var mark = await MarkAsync();

        (await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password)).ShouldBeOk();

        Assert.Equal([Row(account, "login.success")], await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
        Assert.Equal(1, await TokensAsync(account, onlyActive: true));
    }

    [Fact]
    public async Task Signing_in_by_email_writes_the_same_row_with_the_username_as_the_actor()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var mark = await MarkAsync();

        (await fixture.Anonymous().Auth.LoginAsync(account.Email.ToUpperInvariant(), account.Password)).ShouldBeOk();

        Assert.Equal([Row(account, "login.success")], await TrailAsync(mark, account.Username));
    }

    // ===== wrong password, threshold, lock =====
    [Fact]
    public async Task Four_wrong_passwords_write_four_login_failed_rows_and_count_to_four_the_fifth_writes_login_lockout_and_starts_the_lock_with_the_counter_back_at_zero()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var mark = await MarkAsync();
        var before = DateTime.UtcNow;

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            Assert.Equal(Generic, (await fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-" + attempt)).ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
            Assert.Equal(attempt, await FailedAsync(account));
            Assert.Null(await LockoutAsync(account));
        }
        var fifth = await fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-5");
        var after = DateTime.UtcNow;

        Assert.Equal(Generic, fifth.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);   // the attempt that locks says nothing about it
        Assert.False(fifth.Json().RootElement.TryGetProperty("code", out _));
        Assert.Equal(
            [Row(account, "login.failed"), Row(account, "login.failed"), Row(account, "login.failed"), Row(account, "login.failed"), Row(account, "login.lockout")],
            await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        var until = await LockoutAsync(account);
        Assert.NotNull(until);
        Assert.InRange(until!.Value, before.AddMinutes(Limits.LockoutMinutes).AddSeconds(-2), after.AddMinutes(Limits.LockoutMinutes).AddSeconds(2));
        Assert.Equal(0, await TokensAsync(account));
    }

    [Fact]
    public async Task Three_wrong_passwords_at_the_same_moment_are_all_counted_and_leave_exactly_three_login_failed_rows_whatever_the_retries()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var mark = await MarkAsync();

        // The user row carries a concurrency token: attempts that read the same counter are retried, and a retried attempt must leave its one row, not two and not none.
        var answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(i => fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-" + i)));

        Assert.All(answers, a => Assert.Equal(Generic, a.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail));
        Assert.Equal([Row(account, "login.failed"), Row(account, "login.failed"), Row(account, "login.failed")], await TrailAsync(mark, account.Username));
        Assert.Equal(3, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
    }

    [Fact]
    public async Task Six_wrong_passwords_at_the_same_moment_start_the_lock_once_and_never_twice()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var mark = await MarkAsync();

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-" + i)));

        // The user row carries a concurrency token and a colliding attempt is retried at most Limits.MaxRetryAttempts times, so with six contenders an attempt can use up its retries and answer 409
        // instead of 401 (it then leaves nothing, not even a count). What must hold whatever the interleaving: the answers are only 401 or 409; of the S attempts that were answered, the first five are counted
        // (the fifth starts the lock, exactly one login.lockout row), any later one finds the lock (login.locked) and changes no counter; a lock exists exactly when five were counted.
        var statuses = answers.Select(a => (int)a.Status).Order().ToList();
        Assert.All(statuses, s => Assert.True(s is 401 or 409, $"statuses {string.Join(",", statuses)}"));
        var answered = statuses.Count(s => s == 401);
        var expected = new List<Pinned>();
        expected.AddRange(Enumerable.Repeat(Row(account, "login.failed"), Math.Min(answered, Limits.MaxFailedLogins - 1)));
        if (answered >= Limits.MaxFailedLogins) expected.Add(Row(account, "login.lockout"));
        expected.AddRange(Enumerable.Repeat(Row(account, "login.locked"), Math.Max(0, answered - Limits.MaxFailedLogins)));

        var message = $"statuses {string.Join(",", statuses)}";
        Assert.Equal(expected, await TrailAsync(mark, account.Username));
        var locked = await LockoutAsync(account) is not null;
        Assert.True(locked == answered >= Limits.MaxFailedLogins, message);
        Assert.Equal(answered >= Limits.MaxFailedLogins ? 0 : answered, await FailedAsync(account));
    }

    [Fact]
    public async Task While_locked_every_attempt_writes_login_locked_changes_no_counter_and_issues_no_token_and_only_the_right_password_hears_of_the_lock()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 5);
        var lockedUntil = await LockoutAsync(account);
        var mark = await MarkAsync();

        var right = await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password);
        var wrong = await fixture.Anonymous().Auth.LoginAsync(account.Username, "still-wrong");

        var rightProblem = right.ShouldBeProblem(HttpStatusCode.Unauthorized);
        Assert.Equal(Messages.AccountLockedFor(Limits.LockoutMinutes), rightProblem.Detail);
        Assert.Equal("account_locked", rightProblem.Code);
        Assert.Equal(Limits.LockoutMinutes, right.Json().RootElement.GetProperty("retryAfterMinutes").GetInt32());
        var wrongProblem = wrong.ShouldBeProblem(HttpStatusCode.Unauthorized);
        Assert.Equal(Generic, wrongProblem.Detail);
        Assert.Null(wrongProblem.Code);
        Assert.False(wrong.Json().RootElement.TryGetProperty("retryAfterMinutes", out _));
        Assert.Equal([Row(account, "login.locked"), Row(account, "login.locked")], await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Equal(lockedUntil, await LockoutAsync(account));
        Assert.Equal(0, await TokensAsync(account));
    }

    [Fact]
    public async Task A_lock_that_ran_out_is_still_a_lock_to_the_audit_until_a_sign_in_succeeds_so_the_next_wrong_password_writes_login_lockout_with_the_counter_at_one()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 5);
        await ExpireTheLockAsync(account);
        var expiredUntil = await LockoutAsync(account);
        var mark = await MarkAsync();

        (await fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-again")).ShouldBeProblem(HttpStatusCode.Unauthorized);

        Assert.Equal([Row(account, "login.lockout")], await TrailAsync(mark, account.Username));   // pinned as it is, a question for the owner (HANDOFFS): no new lock was started
        Assert.Equal(1, await FailedAsync(account));
        Assert.Equal(expiredUntil, await LockoutAsync(account));

        (await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password)).ShouldBeOk();   // the lock is over: the person gets in and the old lock time is cleared

        Assert.Equal([Row(account, "login.lockout"), Row(account, "login.success")], await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
    }

    [Fact]
    public async Task A_good_password_after_the_lock_ran_out_signs_in_clears_the_lock_and_writes_login_success()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 5);
        await ExpireTheLockAsync(account);
        var mark = await MarkAsync();

        (await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password)).ShouldBeOk();

        Assert.Equal([Row(account, "login.success")], await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
    }

    // ===== accounts that leave nothing behind =====
    [Fact]
    public async Task An_unknown_account_gets_the_generic_401_and_leaves_no_row_of_any_kind()
    {
        var mark = await MarkAsync();
        var key = "nobody-" + Guid.NewGuid().ToString("N");

        var response = await fixture.Anonymous().Auth.LoginAsync(key, "whatever");

        Assert.Equal(Generic, response.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
        Assert.False(response.Json().RootElement.TryGetProperty("code", out _));
        Assert.Equal(0, await LoginRowsSinceAsync(mark));
        Assert.Equal(0, await fixture.Database.ScalarAsync<int>("SELECT COUNT(*) FROM AuditLogs WHERE Id > @mark AND Actor = @a", ("@mark", mark), ("@a", key)));
    }

    [Fact]
    public async Task A_deactivated_account_is_refused_with_the_generic_401_right_or_wrong_password_with_no_row_no_counter_and_no_lock_however_often_it_is_tried()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk, isActive: false);
        var mark = await MarkAsync();

        for (var attempt = 0; attempt < 6; attempt++)
        {
            var wrong = await fixture.Anonymous().Auth.LoginAsync(account.Username, "wrong-" + attempt);
            Assert.Equal(Generic, wrong.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
            Assert.False(wrong.Json().RootElement.TryGetProperty("code", out _));
        }
        var right = await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password);

        Assert.Equal(Generic, right.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
        Assert.False(right.Json().RootElement.TryGetProperty("code", out _));
        Assert.Equal(0, await LoginRowsSinceAsync(mark));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
        Assert.Equal(0, await TokensAsync(account));
    }

    [Fact]
    public async Task A_locked_account_that_is_then_deactivated_is_refused_like_an_unknown_one_with_no_login_locked_row()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 5);
        (await _accounts.UpdateAsync(account, isActive: false)).ShouldBeOk();
        var mark = await MarkAsync();

        var right = await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password);

        Assert.Equal(Generic, right.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
        Assert.False(right.Json().RootElement.TryGetProperty("code", out _));
        Assert.Equal(0, await LoginRowsSinceAsync(mark));
    }

    // ===== change of one's own password =====
    [Fact]
    public async Task A_good_change_of_the_own_password_writes_one_row_clears_the_counters_and_ends_every_session()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var (client, _) = await _accounts.SignInAsync(account);
        await _accounts.SignInAsync(account);   // a second session
        await WrongAsync(account, 2);
        Assert.Equal(2, await TokensAsync(account, onlyActive: true));
        var mark = await MarkAsync();

        (await client.PostAsync("/api/auth/change-password", new ChangePasswordRequest(account.Password, "Pw-New-Own-1!"))).ShouldBe(HttpStatusCode.NoContent);

        Assert.Equal([Row(account, "user.password-changed")], await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Null(await LockoutAsync(account));
        Assert.Equal(0, await TokensAsync(account, onlyActive: true));
        (await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password)).ShouldBeProblem(HttpStatusCode.Unauthorized);
        (await fixture.Anonymous().Auth.LoginAsync(account.Username, "Pw-New-Own-1!")).ShouldBeOk();
    }

    [Fact]
    public async Task A_wrong_current_password_is_a_400_that_counts_as_a_failed_login_and_writes_no_row_and_the_fifth_starts_the_lock_with_no_row_either()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var (client, _) = await _accounts.SignInAsync(account);
        var mark = await MarkAsync();

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var response = await client.PostAsync("/api/auth/change-password", new ChangePasswordRequest("not-it-" + attempt, "Pw-New-Own-1!"));
            Assert.Equal(Messages.CurrentPasswordWrong, response.ShouldBeProblem(HttpStatusCode.BadRequest).Detail);
            Assert.Equal(attempt % 5, await FailedAsync(account));
        }

        Assert.NotNull(await LockoutAsync(account));
        Assert.Empty(await TrailAsync(mark, account.Username));
        Assert.Equal(1, await TokensAsync(account, onlyActive: true));   // nothing was revoked
    }

    [Fact]
    public async Task A_locked_account_cannot_change_its_password_even_with_the_right_one_it_is_a_401_with_the_generic_message_and_no_row_and_the_counters_stay()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        var (client, _) = await _accounts.SignInAsync(account);
        await WrongAsync(account, 5);
        var lockedUntil = await LockoutAsync(account);
        var mark = await MarkAsync();

        var response = await client.PostAsync("/api/auth/change-password", new ChangePasswordRequest(account.Password, "Pw-New-Own-1!"));

        Assert.Equal(Generic, response.ShouldBeProblem(HttpStatusCode.Unauthorized).Detail);
        Assert.False(response.Json().RootElement.TryGetProperty("code", out _));
        Assert.Empty(await TrailAsync(mark, account.Username));
        Assert.Equal(0, await FailedAsync(account));
        Assert.Equal(lockedUntil, await LockoutAsync(account));
        Assert.Equal(1, await TokensAsync(account, onlyActive: true));
        (await fixture.Anonymous().Auth.LoginAsync(account.Username, account.Password)).ShouldBeProblem(HttpStatusCode.Unauthorized);   // the password was not changed: the old one is refused only because of the lock
    }

    [Fact]
    public async Task A_password_reset_by_an_administrator_writes_no_password_changed_row_and_does_not_reset_the_counters()
    {
        var account = await _accounts.CreateAsync(Roles.Clerk);
        await WrongAsync(account, 2);
        var mark = await MarkAsync();

        (await _accounts.UpdateAsync(account, newPassword: "Reset-Passw0rd-9!")).ShouldBeOk();

        Assert.Equal(0, await LoginRowsSinceAsync(mark));
        Assert.Equal(2, await FailedAsync(account));
    }
}
