using Ims.Api.Tests.Harness;
using Ims.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ims.Api.Tests.Tests.Logging;

/// <summary>What counts as a cancelled call, with the exceptions a real SQL Server gives. Taking too much for one would hide failures from the log.</summary>
[Collection(ApiCollection.Name)]
public class CancelledCallMiddlewareTests(ApiFixture fixture)
{
    private const string Slow = "WAITFOR DELAY '00:00:20'";
    private const string Broken = "SELECT * FROM dbo.NoSuchTable";

    [Fact]
    public async Task A_cancelled_command_is_a_cancellation_also_when_a_save_wrapped_it()
    {
        var cancelled = await FailureOfAsync(Slow, cancelAfterMs: 300);

        await Assert.ThrowsAsync<OperationCanceledException>(() => RunAsync(cancelled, callerLeft: true));
        await Assert.ThrowsAsync<OperationCanceledException>(() => RunAsync(new DbUpdateException("save", cancelled), callerLeft: true));
    }

    [Fact]
    public async Task A_failure_of_the_server_stays_a_failure_when_the_caller_has_left()
    {
        var broken = await FailureOfAsync(Broken);

        Assert.Same(broken, await Assert.ThrowsAsync<SqlException>(() => RunAsync(broken, callerLeft: true)));
    }

    [Fact]
    public async Task A_client_side_failure_stays_a_failure_while_the_caller_is_still_waiting()
    {
        var cancelled = await FailureOfAsync(Slow, cancelAfterMs: 300);

        Assert.Same(cancelled, await Assert.ThrowsAsync<SqlException>(() => RunAsync(cancelled, callerLeft: false)));
    }

    private static Task RunAsync(Exception failure, bool callerLeft)
    {
        var http = new DefaultHttpContext { RequestAborted = new CancellationToken(callerLeft) };
        return new CancelledCallMiddleware(_ => Task.FromException(failure), [new SqlExceptionMapper()]).InvokeAsync(http);
    }

    private async Task<SqlException> FailureOfAsync(string sql, int? cancelAfterMs = null)
    {
        await using var connection = new SqlConnection(fixture.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        using var leave = new CancellationTokenSource();
        if (cancelAfterMs is { } ms) leave.CancelAfter(ms);
        return await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(leave.Token));
    }
}
