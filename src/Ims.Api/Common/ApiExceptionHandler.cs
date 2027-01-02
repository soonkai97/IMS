using Ims.Application;
using Ims.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Timeouts;

namespace Ims.Api;

/// <summary>
/// Maps exceptions to ProblemDetails. Application and domain exceptions are mapped here; provider exceptions (for example SQL timeouts)
/// are translated by the <see cref="IExceptionMapper"/>s the infrastructure registers. Unexpected errors are logged with their stack and
/// returned as an opaque 500 with a reference. A client that disconnects is not an error.
/// </summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> log, IProblemDetailsService problems, IEnumerable<IExceptionMapper> mappers) : IExceptionHandler
{
    private const int ClientClosedRequest = 499;

    private sealed record Outcome(int Status, string Title, string Detail, bool Expected);

    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        if (ex is OperationCanceledException) return HandleCancellation(ctx);

        var outcome = Classify(ex, ctx);
        if (outcome.Expected)
        {
            if (log.IsEnabled(LogLevel.Information)) log.LogInformation("Request rejected with {Status}: {Reason} ({ExceptionType})", outcome.Status, LogSanitizer.Clean(outcome.Detail), ex.GetType().Name);
        }
        else
        {
            if (log.IsEnabled(LogLevel.Error)) log.LogError(ex, "Unhandled exception on {Method} {Path}", LogSanitizer.Clean(ctx.Request.Method), LogSanitizer.Clean(ctx.Request.Path));
        }

        ctx.Response.StatusCode = outcome.Status;
        ProblemResponses.StampCorrelationId(ctx);
        var pd = ProblemResponses.Create(ctx, outcome.Status, outcome.Title, outcome.Detail);
        switch (ex)
        {
            case ReversalBlockedException rbe:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.ReversalBlocked;
                pd.Extensions[ProblemExtensions.Shortages] = rbe.Shortages;
                break;
            case InsufficientStockException ise:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.InsufficientStock;
                if (ise.ProductPublicId is { } productId) pd.Extensions[ProblemExtensions.ProductId] = productId;
                pd.Extensions[ProblemExtensions.Available] = ise.Available;
                pd.Extensions[ProblemExtensions.Requested] = ise.Requested;
                break;
            case OverReceiptException over:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.OverReceipt;
                pd.Extensions[ProblemExtensions.OverReceiptLines] = over.Lines;
                break;
            case OverDeliveryException overDelivery:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.OverDelivery;
                pd.Extensions[ProblemExtensions.OverReceiptLines] = overDelivery.Lines; // the same extension key ("lines") as an over-receipt
                break;
            case OverReturnException overReturn:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.OverReturn;
                pd.Extensions[ProblemExtensions.OverReceiptLines] = overReturn.Lines; // the same extension key ("lines") as over-receipt and over-delivery
                break;
            case ReturnLineExhaustedException:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.ReturnLineExhausted;
                break;
            case StaleDocumentException stale:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.DocumentChanged;
                if (stale.ChangedByName is not null) pd.Extensions[ProblemExtensions.ChangedBy] = stale.ChangedByName;
                if (stale.ChangedAt is { } at) pd.Extensions[ProblemExtensions.ChangedAt] = at;
                break;
            case PreconditionRequiredException:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.IfMatchRequired;
                break;
            case AccountLockedException locked:
                pd.Extensions[ProblemExtensions.Code] = ProblemCodes.AccountLocked;
                pd.Extensions[ProblemExtensions.RetryAfterMinutes] = locked.RetryAfterMinutes;
                break;
            case ValidationException { Errors.Count: > 0 } ve:
                pd.Extensions[ProblemExtensions.Errors] = ve.Errors;
                break;
        }
        // The framework's writer refuses when Accept does not name JSON, and a request for a file (the web client's downloads) names only the file's type.
        // Returning false then would send an empty answer and log the refusal as a crash, so the problem is written anyway.
        if (!await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = ctx, ProblemDetails = pd, Exception = ex }))
            await ProblemResponses.WriteAsync(ctx, pd, ct);
        return true;
    }

    private Outcome Classify(Exception ex, HttpContext ctx)
    {
        switch (ex)
        {
            case UnauthorizedException: return Expected(StatusCodes.Status401Unauthorized, Messages.UnauthorizedTitle, ex);
            case ForbiddenException: return Expected(StatusCodes.Status403Forbidden, Messages.ForbiddenTitle, ex);
            case NotFoundException: return Expected(StatusCodes.Status404NotFound, Messages.NotFoundTitle, ex);
            case ConflictException: return Expected(StatusCodes.Status409Conflict, Messages.ConflictTitle, ex);
            case PreconditionRequiredException: return Expected(StatusCodes.Status428PreconditionRequired, Messages.PreconditionRequiredTitle, ex);
            case InsufficientStockException: return Expected(StatusCodes.Status409Conflict, Messages.InsufficientStockTitle, ex);
            case ReversalBlockedException: return Expected(StatusCodes.Status409Conflict, Messages.ReversalBlockedTitle, ex);
            case LockTimeoutException: return Expected(StatusCodes.Status409Conflict, Messages.ConflictTitle, ex);
            case ConcurrencyException:
                // The message chain of a concurrency exception carries internals; the client gets the plain sentence.
                return new Outcome(StatusCodes.Status409Conflict, Messages.ConflictTitle, Messages.ConcurrencyConflict, true);
            case LockedRoleException: return Expected(StatusCodes.Status409Conflict, Messages.ConflictTitle, ex);
            case ValidationException or DomainException: return Expected(StatusCodes.Status400BadRequest, Messages.RequestRejectedTitle, ex);
            case BadHttpRequestException: return Expected(StatusCodes.Status400BadRequest, Messages.BadRequestTitle, ex);
            case TimeoutException:
                return new Outcome(StatusCodes.Status504GatewayTimeout, Messages.RequestTimedOutTitle, Messages.RequestTimedOut, true);
        }

        foreach (var mapper in mappers)
            if (mapper.Map(ex) is { } m) return new Outcome(m.Status, m.Title, m.Detail, true);

        return new Outcome(StatusCodes.Status500InternalServerError, Messages.ServerErrorTitle, Messages.ServerError(ctx.TraceIdentifier), false);
    }

    private static Outcome Expected(int status, string title, Exception ex) => new(status, title, ex.Message, true);

    /// <summary>
    /// A cancelled request is either the client going away (nothing to answer, not an error) or the request timeout firing
    /// (the timeout middleware normally answers that itself; if it did not, answer 504 here).
    /// </summary>
    private bool HandleCancellation(HttpContext ctx)
    {
        var timedOut = ctx.Features.Get<IHttpRequestTimeoutFeature>()?.RequestTimeoutToken.IsCancellationRequested == true;
        if (timedOut)
        {
            log.LogWarning("Request {Method} {Path} timed out", LogSanitizer.Clean(ctx.Request.Method), LogSanitizer.Clean(ctx.Request.Path));
            ctx.Response.StatusCode = StatusCodes.Status504GatewayTimeout;
            return true;
        }
        if (log.IsEnabled(LogLevel.Debug)) log.LogDebug("Request {Method} {Path} was cancelled by the client", LogSanitizer.Clean(ctx.Request.Method), LogSanitizer.Clean(ctx.Request.Path));
        ctx.Response.StatusCode = ClientClosedRequest;
        return true;
    }
}
