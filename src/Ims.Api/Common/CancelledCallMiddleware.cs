using Ims.Application;
namespace Ims.Api;

/// <summary>
/// A database command cancelled through the request's token fails with the provider's own exception, not with an <see cref="OperationCanceledException"/>. Everything around it
/// (the request timeout with its 504, the exception handler with its 499) knows only the latter, so without this a caller who leaves, or a request that runs too long, is a 500 in
/// the error log. Both conditions count: an exception that is no cancelled call stays what it is, also after the caller left.
/// </summary>
public sealed class CancelledCallMiddleware(RequestDelegate next, IEnumerable<IExceptionMapper> mappers)
{
    public async Task InvokeAsync(HttpContext http)
    {
        try
        {
            await next(http);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && http.RequestAborted.IsCancellationRequested && mappers.Any(m => m.IsCancelledCall(ex)))
        {
            throw new OperationCanceledException(ex.Message, ex, http.RequestAborted);
        }
    }
}
