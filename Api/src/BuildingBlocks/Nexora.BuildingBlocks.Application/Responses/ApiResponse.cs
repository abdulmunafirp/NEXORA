namespace Nexora.BuildingBlocks.Application.Responses;

/// <summary>A single error entry in the standard response envelope.</summary>
/// <param name="Code">Stable, machine-readable error code.</param>
/// <param name="Message">Human-readable message, safe to show to users.</param>
/// <param name="Field">Request field the error relates to, when applicable.</param>
public sealed record ApiError(string Code, string Message, string? Field = null);

/// <summary>
/// Standard NEXORA API response envelope:
/// <c>{ success, statusCode, data, message, errors[] }</c>.
/// </summary>
/// <typeparam name="T">Type of the payload.</typeparam>
public sealed record ApiResponse<T>
{
    public bool Success { get; init; }

    public int StatusCode { get; init; }

    public T? Data { get; init; }

    public string Message { get; init; } = string.Empty;

    public IReadOnlyList<ApiError> Errors { get; init; } = [];
}

/// <summary>Factory methods for <see cref="ApiResponse{T}"/>.</summary>
public static class ApiResponse
{
    public const string DefaultSuccessMessage = "Operation successful";

    public static ApiResponse<T> Ok<T>(T data, int statusCode = 200, string message = DefaultSuccessMessage) =>
        new() { Success = true, StatusCode = statusCode, Data = data, Message = message };

    public static ApiResponse<object> Fail(int statusCode, string message, IReadOnlyList<ApiError>? errors = null) =>
        new() { Success = false, StatusCode = statusCode, Data = null, Message = message, Errors = errors ?? [] };
}
