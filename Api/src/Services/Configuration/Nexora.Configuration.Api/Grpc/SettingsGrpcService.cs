using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security;
using Nexora.Configuration.Application.Settings;
using Nexora.Contracts.Protos.Config.V1;
using Wolverine;

namespace Nexora.Configuration.Api.Grpc;

/// <summary>
/// gRPC <c>SettingsService</c> for other services (ConfigurationSettings.md §1.2 step 6, used by <c>ISettingsProvider</c>).
/// Requires an authenticated caller (the forwarded user token); organisation data only for the token's organisation.
/// </summary>
[Authorize(AuthenticationSchemes = ServiceIdentity.Schemes)]
public sealed class SettingsGrpcService(IMessageBus bus) : SettingsService.SettingsServiceBase
{
    public override async Task<GetSettingsReply> GetSettings(GetSettingsRequest request, ServerCallContext context)
    {
        var organizationId = ParseOrganization(request.OrganizationId) ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "organization_id is required."));
        var settings = await Run(context, () => bus.InvokeAsync<IReadOnlyList<EffectiveSettingDto>>(new GetSettingValues(organizationId, request.Keys.ToList()), context.CancellationToken));
        var reply = new GetSettingsReply();
        reply.Settings.AddRange(settings.Select(s => new EffectiveSetting { Key = s.Key, ValueJson = s.EffectiveValue.GetRawText(), Source = s.Source, DataType = s.DataType }));
        return reply;
    }

    public override async Task<SettingLayerReply> GetSettingLayer(GetSettingLayerRequest request, ServerCallContext context)
    {
        var entries = await Run(context, () => bus.InvokeAsync<IReadOnlyList<SettingLayerItem>>(new GetSettingLayer(ParseOrganization(request.OrganizationId)), context.CancellationToken));
        var reply = new SettingLayerReply();
        reply.Entries.AddRange(entries.Select(e => new LayerEntry { Key = e.Key, ValueJson = e.ValueJson ?? string.Empty, DefaultJson = e.DefaultJson ?? string.Empty, DataType = e.DataType }));
        return reply;
    }

    private static Guid? ParseOrganization(string value) =>
        string.IsNullOrEmpty(value) ? null
            : Guid.TryParse(value, out var id) && id != Guid.Empty ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, "organization_id must be a GUID."));

    /// <summary>A service caller (P2B-Q17) needs <c>config.setting.view</c> in its token and reads the organisation in the request.</summary>
    private static async Task<T> Run<T>(ServerCallContext context, Func<Task<T>> call)
    {
        ServiceIdentity.EnsureServicePermission(context.GetHttpContext(), context.Method, "config.setting.view");
        try
        {
            return await call();
        }
        catch (ForbiddenAccessException ex)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, ex.Message));
        }
    }
}
