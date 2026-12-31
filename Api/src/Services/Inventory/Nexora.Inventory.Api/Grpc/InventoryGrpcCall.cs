using System.Globalization;
using Grpc.Core;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.BuildingBlocks.Security;

namespace Nexora.Inventory.Api.Grpc;

/// <summary>
/// The common frame of an Inventory gRPC method. A service caller must hold <c>servicePermission</c> in its token (logged with its
/// client id) and runs without data scope (every read filters by the requested company). A user caller (only where
/// <c>userPermission</c> is given) needs that permission and may ask only for its token's organisation. Errors map to gRPC
/// statuses; a business rule answers <c>FailedPrecondition</c> with <c>"code: message"</c> (C2 AB-4 convention).
/// </summary>
internal static class InventoryGrpcCall
{
    public static async Task<T> RunAsync<T>(ServerCallContext context, Guid organizationId, string servicePermission, string? userPermission, Func<Task<T>> call)
    {
        var http = context.GetHttpContext();
        IDisposable? unscoped = null;
        if (ServiceIdentity.ClientId(http.User) is null)
        {
            await EnsureUserAsync(context, organizationId, userPermission);
        }
        else if (ServiceIdentity.EnsureServicePermission(http, context.Method, servicePermission))
        {
            unscoped = http.RequestServices.GetRequiredService<IDataScope>().IgnoreDataScope($"service client {ServiceIdentity.ClientId(http.User)}: reads filter by the requested company");
        }

        try
        {
            return await call();
        }
        catch (ForbiddenAccessException ex)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, ex.Message));
        }
        catch (FluentValidation.ValidationException ex)
        {
            var code = ex.Errors.FirstOrDefault()?.ErrorCode;
            throw new RpcException(new Status(StatusCode.InvalidArgument, string.IsNullOrEmpty(code) ? ex.Message : $"{code}: {ex.Errors.First().ErrorMessage}"));
        }
        catch (DomainException ex)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, $"{ex.Code}: {ex.Message}"));
        }
        catch (NotFoundException ex)
        {
            throw new RpcException(new Status(StatusCode.NotFound, ex.Message));
        }
        catch (DependencyUnavailableException ex)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, ex.Message));
        }
        finally
        {
            unscoped?.Dispose();
        }
    }

    public static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) ? id : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a GUID."));

    /// <summary>An ISO-8601 time; empty = null (now).</summary>
    public static DateTimeOffset? ParseTime(string value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                ? at
                : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be an ISO-8601 time."));

    public static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task EnsureUserAsync(ServerCallContext context, Guid organizationId, string? permission)
    {
        var http = context.GetHttpContext();
        if (permission is null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Only service clients may call this method."));
        }

        // Same decision and audit record (authz.permission.denied) as [HasPermission].
        try
        {
            await http.RequestServices.GetRequiredService<IPermissionGuard>().EnsureAsync(permission, context.CancellationToken);
        }
        catch (ForbiddenAccessException)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, $"The caller lacks '{permission}'."));
        }
        catch (AuthorizationUnavailableException)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "The permission check could not be completed; please try again shortly."));
        }

        if (http.RequestServices.GetRequiredService<ICurrentUser>().OrganizationId != organizationId)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "A user token is answered only for its own organisation."));
        }
    }
}
