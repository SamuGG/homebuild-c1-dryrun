using Microsoft.AspNetCore.Diagnostics;

namespace HomeBuild.Api;

/// <summary>Logs an unexpected exception and answers ProblemDetails with no exception text.</summary>
internal sealed partial class UnhandledExceptionHandler(IProblemDetailsService problems, ILogger<UnhandledExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // A request that couldn't be bound keeps its own status (Lab 2's binding 400 stays a 400).
        var status = exception is BadHttpRequestException b ? b.StatusCode : StatusCodes.Status500InternalServerError;
        if (status >= 500)
        {
            LogUnhandled(logger, httpContext.Request.Method, httpContext.Request.Path, exception);
        }

        httpContext.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = status, Title = status >= 500 ? "An unexpected error occurred." : "The request could not be read." },
        });
    }

    // Event IDs 1100 to 1199: API infrastructure.
    [LoggerMessage(EventId = 1100, Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path}")]
    private static partial void LogUnhandled(ILogger logger, string method, string path, Exception exception);
}
