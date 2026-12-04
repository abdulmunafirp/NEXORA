using Grpc.Core;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security;

namespace Nexora.AccountingConfig.Api.Grpc;

/// <summary>
/// The common frame of an internal gRPC method: a user caller keeps the Phase 2A rules (own organisation, data scope of
/// the request); a service caller (P2B-Q17) must hold the method's permission in its token, is logged with its client
/// id and runs without data scope – every read filters by the organisation in the request. Errors map to gRPC statuses.
/// </summary>
internal static class InternalGrpcCall
{
    public static async Task<T> RunAsync<T>(ServerCallContext context, string permission, Func<Task<T>> call)
    {
        var http = context.GetHttpContext();
        IDisposable? unscoped = null;
        if (ServiceIdentity.EnsureServicePermission(http, context.Method, permission))
        {
            unscoped = http.RequestServices.GetRequiredService<IDataScope>().IgnoreDataScope($"service client {ServiceIdentity.ClientId(http.User)}: reads filter by the requested organisation");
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
            throw new RpcException(new Status(StatusCode.InvalidArgument, ex.Message));
        }
        finally
        {
            unscoped?.Dispose();
        }
    }
}
