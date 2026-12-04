using Grpc.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Contracts.Protos.UserAdmin.V1;
using Nexora.Contracts.Protos.Workflow.V1;
using Nexora.Workflow.Application;
using Nexora.Workflow.Application.Approvals;
using Nexora.Workflow.Application.Organizations;
using Nexora.Workflow.Domain.Organizations;
using Nexora.Workflow.Infrastructure.Persistence;

namespace Nexora.Workflow.Infrastructure;

/// <summary>Addresses and deadlines of the Workflow service's gRPC calls (section <c>WorkflowServices</c>).</summary>
public sealed class WorkflowServiceOptions
{
    public const string SectionName = "WorkflowServices";

    /// <summary>gRPC address of User Administration (<c>OrganizationService</c>, <c>ApproverCheck</c>).</summary>
    public string? UserAdminAddress { get; set; }

    /// <summary>Deadline of a gRPC call in seconds (Phase2A_Overview.md §3.1).</summary>
    public int CallTimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// gRPC calls with the caller's bearer token. Clients come from the request's services: they are registered by a factory,
/// which Wolverine's generated handler code cannot construct. An unanswered call is a 503 <c>dependency_unavailable</c>.
/// </summary>
public abstract class RequestGrpcCaller(IHttpContextAccessor httpContextAccessor, IOptions<WorkflowServiceOptions> options)
{
    protected async Task<TReply> CallAsync<TClient, TReply>(string what, Func<TClient, Metadata, DateTime, Task<TReply>> call)
        where TClient : class
    {
        var context = httpContextAccessor.HttpContext ?? throw new ForbiddenAccessException("No authenticated request.");
        var client = context.RequestServices.GetRequiredService<TClient>();
        var headers = new Metadata { { "Authorization", context.Request.Headers.Authorization.ToString() } };
        try
        {
            return await call(client, headers, DateTime.UtcNow.AddSeconds(options.Value.CallTimeoutSeconds));
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.PermissionDenied)
        {
            throw new ForbiddenAccessException(ex.Status.Detail);
        }
        catch (RpcException ex) when (ex.StatusCode is not (StatusCode.NotFound or StatusCode.InvalidArgument))
        {
            throw new DependencyUnavailableException($"{what} could not be checked (User Administration answered {ex.StatusCode}). Nothing was changed; please try again shortly.", ex);
        }
    }
}

public sealed class GrpcOrganizationDirectory(IHttpContextAccessor accessor, IOptions<WorkflowServiceOptions> options) : RequestGrpcCaller(accessor, options), IOrganizationDirectory
{
    public async Task<OrganizationSnapshot?> FindAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        try
        {
            var reply = await CallAsync<OrganizationService.OrganizationServiceClient, OrganizationReply>("The organisation",
                (c, h, d) => c.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = organizationId.ToString() }, h, d, cancellationToken).ResponseAsync);
            return ToSnapshot(reply);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<OrganizationSnapshot>> DescendantsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var reply = await CallAsync<OrganizationService.OrganizationServiceClient, GetDescendantsReply>("The branches",
            (c, h, d) => c.GetDescendantsAsync(new GetDescendantsRequest { OrganizationId = organizationId.ToString(), IncludeInactive = true }, h, d, cancellationToken).ResponseAsync);
        return reply.Units.Select(ToSnapshot).ToList();
    }

    private static OrganizationSnapshot ToSnapshot(OrganizationReply reply) =>
        new(Guid.Parse(reply.Id), Guid.TryParse(reply.ParentId, out var parent) ? parent : null, reply.Code, reply.Name,
            reply.IsFinancialEntity, string.IsNullOrWhiteSpace(reply.BaseCurrencyCode) ? null : reply.BaseCurrencyCode,
            string.IsNullOrWhiteSpace(reply.Path) ? null : reply.Path, reply.Active);
}

/// <summary>User Administration's <c>ApproverCheck</c> (ApprovalWorkflow.md §1.4): always fresh, never cached.</summary>
public sealed class GrpcApproverDirectory(IHttpContextAccessor accessor, IOptions<WorkflowServiceOptions> options) : RequestGrpcCaller(accessor, options), IApproverDirectory
{
    public async Task<bool> HoldsRoleAsync(Guid userId, Guid roleId, Guid organizationId, CancellationToken cancellationToken)
    {
        var request = new HoldsRoleRequest { UserId = userId.ToString(), RoleId = roleId.ToString(), OrganizationId = organizationId.ToString() };
        var reply = await CallAsync<ApproverCheck.ApproverCheckClient, HoldsRoleReply>("The approver role", (c, h, d) => c.HoldsRoleAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Holds;
    }

    public async Task<IReadOnlyList<Guid>> UserRolesAsync(Guid userId, Guid organizationId, CancellationToken cancellationToken)
    {
        var request = new GetUserRolesRequest { UserId = userId.ToString(), OrganizationId = organizationId.ToString() };
        var reply = await CallAsync<ApproverCheck.ApproverCheckClient, GetUserRolesReply>("Your roles", (c, h, d) => c.GetUserRolesAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.RoleIds.Select(Guid.Parse).ToList();
    }

    public async Task<IReadOnlyList<RoleHolderDto>> RoleHoldersAsync(Guid roleId, Guid organizationId, CancellationToken cancellationToken)
    {
        var request = new GetRoleHoldersRequest { RoleId = roleId.ToString(), OrganizationId = organizationId.ToString() };
        var reply = await CallAsync<ApproverCheck.ApproverCheckClient, GetRoleHoldersReply>("The role holders", (c, h, d) => c.GetRoleHoldersAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Holders.Select(r => new RoleHolderDto(Guid.Parse(r.UserId), r.DisplayName)).ToList();
    }

    public async Task<IReadOnlyList<ApproverRoleDto>> RolesAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var request = new ListRolesRequest { OrganizationId = organizationId.ToString() };
        var reply = await CallAsync<ApproverCheck.ApproverCheckClient, ListRolesReply>("The roles", (c, h, d) => c.ListRolesAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Roles.Select(r => new ApproverRoleDto(Guid.Parse(r.Id), r.Code, r.Name)).ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> UserNamesAsync(IReadOnlyCollection<Guid> userIds, Guid organizationId, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var request = new GetUserNamesRequest { OrganizationId = organizationId.ToString() };
        request.UserIds.AddRange(userIds.Distinct().Select(id => id.ToString()));
        var reply = await CallAsync<ApproverCheck.ApproverCheckClient, GetUserNamesReply>("The user names", (c, h, d) => c.GetUserNamesAsync(request, h, d, cancellationToken).ResponseAsync);
        return reply.Users.ToDictionary(u => Guid.Parse(u.UserId), u => u.DisplayName);
    }
}

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Workflow database (migrations at startup), Redis (permission cache), gRPC clients to User
    /// Administration and the use-case services. Call before <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddWorkflowInfrastructure(this IHostApplicationBuilder builder)
    {
        builder.AddNexoraDbContext<WorkflowDbContext>();
        builder.AddNexoraRedisCache();
        var section = builder.Configuration.GetSection(WorkflowServiceOptions.SectionName);
        builder.Services.AddOptions<WorkflowServiceOptions>().Bind(section);
        builder.Services.AddOptions<WorkflowOptions>().Bind(builder.Configuration.GetSection(WorkflowOptions.SectionName));
        var address = section.Get<WorkflowServiceOptions>()?.UserAdminAddress;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var userAdmin))
        {
            throw new InvalidOperationException($"'{WorkflowServiceOptions.SectionName}:UserAdminAddress' must be configured.");
        }

        builder.Services.AddGrpcClient<OrganizationService.OrganizationServiceClient>(c => c.Address = userAdmin);
        builder.Services.AddGrpcClient<ApproverCheck.ApproverCheckClient>(c => c.Address = userAdmin);
        UniqueViolations.Register("ix_approval_steps_instance_id_level", "concurrency_conflict", "This level was decided by someone else at the same time. Reload the approval.");
        UniqueViolations.Register("ux_approval_steps_instance_user", WorkflowErrors.AlreadyDecided, "You already decided a level of this approval; another user must decide this level.");
        AddServices(builder.Services);
        return builder;
    }

    // Plain type registrations (no factory lambdas): Wolverine's generated handler code constructs these directly.
    private static void AddServices(IServiceCollection services)
    {
        services.AddScoped<IWorkflowOrganizationRepository, WorkflowOrganizationRepository>();
        services.AddScoped<IOrganizationDirectory, GrpcOrganizationDirectory>();
        services.AddScoped<WorkflowOrganizationResolver>();
        services.AddScoped<FinancialEntityGuard>();
        services.AddScoped<IApprovalRuleRepository, ApprovalRuleRepository>();
        services.AddScoped<IApprovalInstanceRepository, ApprovalInstanceRepository>();
        services.AddScoped<IApproverDirectory, GrpcApproverDirectory>();
        services.AddScoped<RuleWorkspace>();
        services.AddScoped<ApprovalWorkspace>();
    }
}
