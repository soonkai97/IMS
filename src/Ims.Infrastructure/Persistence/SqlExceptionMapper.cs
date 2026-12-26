using Ims.Application;
using Ims.Domain;
using Microsoft.Data.SqlClient;

namespace Ims.Infrastructure.Persistence;

/// <summary>
/// Translates SQL Server failures into client-safe problems. A command timeout is a 504, an unreachable or overloaded server a 503
/// (retry later), an exhausted deadlock/key-race retry a 409. A duplicate public id (a random GUID met an existing one: practically unreachable) is a 409 that
/// says to try again, because the next attempt makes a new id. Anything else is left to the generic 500 handler.
/// </summary>
public sealed class SqlExceptionMapper : IExceptionMapper
{
    public ProblemMapping? Map(Exception exception)
    {
        var sql = Find(exception);
        if (sql is null) return null;

        return sql.Number switch
        {
            SqlErrors.UniqueIndex when PublicIdColumn.IsViolation(sql.Message) =>
                new ProblemMapping(StatusCodes.Conflict, Messages.ConflictTitle, Messages.PublicIdInUse),
            SqlErrors.CommandTimeout => new ProblemMapping(StatusCodes.GatewayTimeout, Messages.RequestTimedOutTitle, Messages.RequestTimedOut),
            SqlErrors.Deadlock or SqlErrors.LockTimeout or SqlErrors.UniqueIndex or SqlErrors.UniqueConstraint =>
                new ProblemMapping(StatusCodes.Conflict, Messages.ConflictTitle, Messages.ConcurrencyConflict),
            _ when SqlErrors.Unavailable.Contains(sql.Number) =>
                new ProblemMapping(StatusCodes.ServiceUnavailable, Messages.ServiceUnavailableTitle, Messages.ServiceBusy),
            _ => null
        };
    }

    /// <summary>A server error carries its own number, so a real failure (a constraint, a missing object, a full log) is never taken for a cancellation.</summary>
    public bool IsCancelledCall(Exception exception) =>
        Find(exception) is { } sql && sql.Errors.Cast<SqlError>().All(e => e.Number == SqlErrors.ClientSide);

    /// <summary>The SQL failure itself, or the one a save wrapped in its own exception.</summary>
    private static SqlException? Find(Exception exception) => exception as SqlException ?? exception.InnerException as SqlException;

    /// <summary>HTTP status numbers, kept here so Infrastructure does not need an ASP.NET reference.</summary>
    private static class StatusCodes
    {
        public const int Conflict = 409;
        public const int ServiceUnavailable = 503;
        public const int GatewayTimeout = 504;
    }
}
