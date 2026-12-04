using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Application.Users;
using Wolverine;

namespace Nexora.UserAdmin.Api.Grpc;

/// <summary>
/// Internal organisation contract for other services (OrganizationManagement.md §1.2 step 5). Calls carry the
/// caller's bearer token; an authenticated caller is required (data scopes call it for any user).
/// X13 Plan 3: service tokens are accepted too (the Reporting service's organisation re-sync) – only for
/// <c>GetOrganization</c> and <c>GetDescendants</c> and only with <c>admin.organization.view</c> in the token; a user token
/// behaves exactly as before. Organisation units have no data scope, so nothing else changes for service callers.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class OrganizationGrpcService(IMessageBus bus) : OrganizationService.OrganizationServiceBase
{
    public override async Task<OrganizationReply> GetOrganization(GetOrganizationRequest request, ServerCallContext context)
    {
        ServiceIdentity.EnsureServicePermission(context.GetHttpContext(), context.Method, OrganizationPermissions.View);
        var id = ParseId(request.OrganizationId, "organization_id");
        try
        {
            return ToReply(await bus.InvokeAsync<OrganizationUnitDto>(new GetOrganizationUnit(id), context.CancellationToken));
        }
        catch (NotFoundException ex)
        {
            throw new RpcException(new Status(StatusCode.NotFound, ex.Message));
        }
    }

    public override async Task<GetDescendantsReply> GetDescendants(GetDescendantsRequest request, ServerCallContext context)
    {
        ServiceIdentity.EnsureServicePermission(context.GetHttpContext(), context.Method, OrganizationPermissions.View);
        var id = ParseId(request.OrganizationId, "organization_id");
        try
        {
            var units = await bus.InvokeAsync<IReadOnlyList<OrganizationUnitDto>>(
                new GetOrganizationDescendants(id, request.IncludeInactive), context.CancellationToken);
            var reply = new GetDescendantsReply();
            reply.Units.AddRange(units.Select(ToReply));
            return reply;
        }
        catch (NotFoundException ex)
        {
            throw new RpcException(new Status(StatusCode.NotFound, ex.Message));
        }
    }

    public override async Task<IsUserAssignedReply> IsUserAssigned(IsUserAssignedRequest request, ServerCallContext context)
    {
        if (ServiceIdentity.ClientId(context.GetHttpContext().User) is not null)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "IsUserAssigned is available to user tokens only."));
        }

        var userId = ParseId(request.UserId, "user_id");
        var organizationId = ParseId(request.OrganizationId, "organization_id");
        var assigned = await bus.InvokeAsync<bool>(new IsUserAssigned(userId, organizationId), context.CancellationToken);
        return new IsUserAssignedReply { Assigned = assigned };
    }

    private static Guid ParseId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty
            ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, $"{field} must be a non-empty GUID."));

    private static OrganizationReply ToReply(OrganizationUnitDto unit) => new()
    {
        Id = unit.Id.ToString(),
        ParentId = unit.ParentId?.ToString() ?? string.Empty,
        TypeCode = unit.TypeCode,
        Code = unit.Code,
        Name = unit.Name,
        BaseCurrencyCode = unit.BaseCurrencyCode ?? string.Empty,
        IsFinancialEntity = unit.IsFinancialEntity,
        Active = unit.Active,
        Path = unit.Path,
        Depth = unit.Depth,
    };
}
