using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Domain;

namespace Nexora.BuildingBlocks.Web.ErrorHandling;

/// <summary>
/// Converts exceptions into the standard response envelope with the right status code.
/// Unexpected exceptions are logged and returned as a generic 500 without internal details.
/// </summary>
public sealed partial class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is DataScopeDeniedException denied)
        {
            await RecordDataScopeDenialAsync(httpContext, denied, cancellationToken);
        }

        var response = Map(exception);
        if (response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, httpContext.Request.Method, httpContext.Request.Path, exception);
        }
        else
        {
            // Expected business outcome: one line, no stack trace.
            var errorCode = response.Errors.Count > 0 ? response.Errors[0].Code : "request_failed";
            LogRejected(logger, httpContext.Request.Method, httpContext.Request.Path, response.StatusCode, errorCode);
        }

        httpContext.Response.StatusCode = response.StatusCode;
        await httpContext.Response.WriteAsJsonAsync(response, cancellationToken);
        return true;
    }

    private static ApiResponse<object> Map(Exception exception) => exception switch
    {
        ValidationException validation => ApiResponse.Fail(
            StatusCodes.Status400BadRequest,
            "One or more validation errors occurred.",
            validation.Errors.Select(e => new ApiError(e.ErrorCode, e.ErrorMessage, e.PropertyName)).ToList()),
        NotFoundException notFound => ApiResponse.Fail(
            StatusCodes.Status404NotFound,
            notFound.Message,
            [new ApiError("not_found", notFound.Message)]),
        ConflictException conflict => ApiResponse.Fail(
            StatusCodes.Status409Conflict,
            conflict.Message,
            [new ApiError(conflict.Code, conflict.Message)]),
        GoneException gone => ApiResponse.Fail(
            StatusCodes.Status410Gone,
            gone.Message,
            [new ApiError(gone.Code, gone.Message)]),
        AuthorizationUnavailableException unavailable => ApiResponse.Fail(
            StatusCodes.Status503ServiceUnavailable,
            unavailable.Message,
            [new ApiError(AuthorizationUnavailableException.Code, unavailable.Message)]),
        DependencyUnavailableException dependency => ApiResponse.Fail(
            StatusCodes.Status503ServiceUnavailable,
            dependency.Message,
            [new ApiError(DependencyUnavailableException.Code, dependency.Message)]),
        DataScopeDeniedException dataScope => ApiResponse.Fail(
            StatusCodes.Status403Forbidden,
            dataScope.Message,
            [new ApiError(DataScopeDeniedException.Code, dataScope.Message)]),
        ForbiddenAccessException forbidden => ApiResponse.Fail(
            StatusCodes.Status403Forbidden,
            forbidden.Message,
            [new ApiError(forbidden.Code, forbidden.Message)]),
        DomainException domain => ApiResponse.Fail(
            StatusCodes.Status422UnprocessableEntity,
            domain.Message,
            [new ApiError(domain.Code, domain.Message)]),
        BadHttpRequestException badRequest => ApiResponse.Fail(
            badRequest.StatusCode,
            "The request is invalid.",
            [new ApiError("bad_request", "The request is invalid.")]),
        _ when GuardViolationOf(exception) is { } guard => ApiResponse.Fail(
            StatusCodes.Status409Conflict,
            guard.Message,
            [new ApiError(guard.Code, guard.Message)]),
        _ when IsUniqueViolation(exception) => ApiResponse.Fail(
            StatusCodes.Status409Conflict,
            "A record with the same unique value already exists.",
            [new ApiError("duplicate", "A record with the same unique value already exists.")]),
        _ => ApiResponse.Fail(
            StatusCodes.Status500InternalServerError,
            "An unexpected error occurred. Please try again later.",
            [new ApiError("internal_error", "An unexpected error occurred.")]),
    };

    /// <summary>
    /// A guard trigger refused the change (SQLSTATE P0001, Phase4_Database_Design.md §2.2). A message that starts with a
    /// dotted error code (<c>"tax.rate_in_effect: …"</c>) answers that code; any other guard answers <c>record_immutable</c>.
    /// The database text is used only when it has the code form, so no other database detail reaches the client.
    /// </summary>
    private static GuardViolation? GuardViolationOf(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is not System.Data.Common.DbException { SqlState: "P0001" } guard)
            {
                continue;
            }

            const string prefix = "P0001: ";
            var text = guard.Message.StartsWith(prefix, StringComparison.Ordinal) ? guard.Message[prefix.Length..] : guard.Message;
            var match = GuardMessage().Match(text);
            return match.Success
                ? new GuardViolation(match.Groups["code"].Value, match.Groups["message"].Value.Trim())
                : new GuardViolation("record_immutable", "The record cannot be changed or removed.");
        }

        return null;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<code>[a-z][a-z0-9_]*(?:\.[a-z0-9_-]+)+): (?<message>[^\r\n]+)")]
    private static partial System.Text.RegularExpressions.Regex GuardMessage();

    private sealed record GuardViolation(string Code, string Message);

    /// <summary>
    /// Fallback for saves outside the unit of work (which maps unique violations itself, with specific codes): a
    /// database unique violation (SQLSTATE 23505) anywhere in the exception chain is a 409, not a 500.
    /// </summary>
    private static bool IsUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is System.Data.Common.DbException { SqlState: "23505" })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One <c>authz.data-scope.denied</c> audit record per rejected write (DataAccessScopes.md §1.2 step 3).</summary>
    private async Task RecordDataScopeDenialAsync(HttpContext httpContext, DataScopeDeniedException denied, CancellationToken cancellationToken)
    {
        if (httpContext.RequestServices.GetService<IDataScopeDenialRecorder>() is not { } recorder)
        {
            return;
        }

        var route = httpContext.GetEndpoint() is RouteEndpoint { RoutePattern.RawText: { } template }
            ? (template.StartsWith('/') ? template : "/" + template)
            : httpContext.Request.Path.Value ?? string.Empty;
        try
        {
            await recorder.RecordAsync(denied, httpContext.Request.Method, route, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The 403 stands; the missing audit record is visible in the error log.
            LogDataScopeAuditFailed(logger, denied.EntityType, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The data-scope denial on {EntityType} could not be audited.")]
    private static partial void LogDataScopeAuditFailed(ILogger logger, string entityType, Exception exception);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Request {Method} {Path} rejected with {StatusCode} ({ErrorCode}).")]
    private static partial void LogRejected(ILogger logger, string method, string path, int statusCode, string errorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {Method} {Path}.")]
    private static partial void LogUnhandled(ILogger logger, string method, string path, Exception exception);
}
