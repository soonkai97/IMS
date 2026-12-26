namespace Ims.Application;

/// <summary>
/// Extension point for the API's error handling: an adapter (for example the database adapter) translates its own exception
/// types into a client-safe problem, so the presentation layer never references provider types.
/// </summary>
public interface IExceptionMapper
{
    /// <returns>A mapping, or null when this mapper does not recognise the exception.</returns>
    ProblemMapping? Map(Exception exception);

    /// <summary>
    /// True when the provider reports a call that was cancelled through its token as a failure of its own type. Only ask it for a call whose token is cancelled: the same
    /// report can also mean a broken connection.
    /// </summary>
    bool IsCancelledCall(Exception exception);
}
