using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Security.Authorization;

namespace Nexora.BuildingBlocks.Messaging.DeadLetters;

/// <summary>
/// Operator endpoints for the service's dead-letter storage:
/// <c>GET /api/v1/admin/dead-letters</c> (<c>platform.dead-letter.view</c>) and
/// <c>POST /api/v1/admin/dead-letters/{id}/replay</c> (<c>platform.dead-letter.replay</c>).
/// </summary>
public static partial class DeadLetterEndpoints
{
    public const string ViewPermission = "platform.dead-letter.view";
    public const string ReplayPermission = "platform.dead-letter.replay";
    private const string RoutePrefix = "/api/v1/admin/dead-letters";
    private const int DefaultLimit = 50;

    /// <summary>Maps the dead-letter endpoints. Call from every service that uses <c>AddNexoraMessaging</c>.</summary>
    public static IEndpointRouteBuilder MapNexoraDeadLetterEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RoutePrefix).WithTags("Dead letters");
        group.MapGet("/", ListAsync).RequireAuthorization(new HasPermissionAttribute(ViewPermission));
        group.MapPost("/{id:guid}/replay", ReplayAsync).RequireAuthorization(new HasPermissionAttribute(ReplayPermission));
        return endpoints;
    }

    private static async Task<IResult> ListAsync(DeadLetterStore store, int? limit, CancellationToken cancellationToken)
    {
        var items = await store.ListAsync(limit ?? DefaultLimit, cancellationToken);
        return Results.Json(ApiResponse.Ok(items), statusCode: StatusCodes.Status200OK);
    }

    private static async Task<IResult> ReplayAsync(
        Guid id,
        DeadLetterStore store,
        ICurrentUser currentUser,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var result = await store.RequestReplayAsync(id, cancellationToken);
        LogReplayRequest(loggerFactory.CreateLogger(typeof(DeadLetterEndpoints)), id, currentUser.UserId, result);
        return result switch
        {
            DeadLetterReplayResult.Scheduled => Results.Json(
                ApiResponse.Ok(new { id, status = "ReplayScheduled" }, StatusCodes.Status202Accepted,
                    "Replay scheduled. The message is reprocessed with its original id."),
                statusCode: StatusCodes.Status202Accepted),
            DeadLetterReplayResult.AlreadyPending => Fail(StatusCodes.Status409Conflict, "dead_letter.replay_pending",
                "A replay is already pending for this message."),
            _ => Fail(StatusCodes.Status404NotFound, "dead_letter.not_found",
                $"No dead-lettered message with id '{id}' was found."),
        };
    }

    private static IResult Fail(int statusCode, string code, string message) =>
        Results.Json(ApiResponse.Fail(statusCode, message, [new ApiError(code, message)]), statusCode: statusCode);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Dead-letter replay of envelope {EnvelopeId} requested by {UserId}: {ReplayResult}.")]
    private static partial void LogReplayRequest(ILogger logger, Guid envelopeId, string? userId, DeadLetterReplayResult replayResult);
}
