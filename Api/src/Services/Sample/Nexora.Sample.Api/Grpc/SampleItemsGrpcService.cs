using Grpc.Core;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Sample.V1;
using Nexora.Sample.Application;
using Nexora.Sample.Application.SampleItems;
using Wolverine;

namespace Nexora.Sample.Api.Grpc;

/// <summary>Internal gRPC endpoint (template for service-to-service calls). Uses the same use cases as REST.</summary>
[HasPermission(SamplePermissions.ViewItems)]
public sealed class SampleItemsGrpcService(IMessageBus bus) : SampleItems.SampleItemsBase
{
    public override async Task<SampleItemReply> GetSampleItem(GetSampleItemRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.Id, out var id) || id == Guid.Empty)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "id must be a non-empty GUID."));
        }

        try
        {
            var item = await bus.InvokeAsync<SampleItemDto>(new GetSampleItem(id), context.CancellationToken);
            return new SampleItemReply
            {
                Id = item.Id.ToString(),
                Name = item.Name,
                Description = item.Description ?? string.Empty,
                Status = item.Status.ToString(),
            };
        }
        catch (NotFoundException ex)
        {
            throw new RpcException(new Status(StatusCode.NotFound, ex.Message));
        }
    }
}
