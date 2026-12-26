using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ims.Api.Tests.Support;

/// <summary>
/// Holds up the queries on one table, so a test can cancel a request while its SQL is really running. The delay is part of the command itself: the failure is the one
/// SqlClient gives, not a made-up one. With <see cref="Bug"/> set the query instead waits for the cancellation and then fails with that exception (a defect that happens to
/// surface after the caller left).
/// </summary>
public sealed class SlowQuery(string tableFragment) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Exception? Bug { get; init; }

    /// <summary>Completes when the request reached the slow query.</summary>
    public Task Started => _started.Task;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
        InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (!command.CommandText.Contains(tableFragment, StringComparison.Ordinal)) return result;
        if (Bug is null)
        {
            command.CommandText = "WAITFOR DELAY '00:00:20';" + command.CommandText;
            _started.TrySetResult();
            return result;
        }
        _started.TrySetResult();
        await Task.Delay(TimeSpan.FromSeconds(20), cancellationToken).ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        throw Bug;
    }
}
