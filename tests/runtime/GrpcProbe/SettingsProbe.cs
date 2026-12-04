// Settings (CF-07): dotnet run -- settings <token-file> <organization-id> <other-organization-id> <redis-connection-file> [address]
// Prints one line per result:
//   grpc:<key>=<source>:<value json>        gRPC SettingsService.GetSettings for the organisation
//   grpc-other-org=<status>                 another organisation (expected PermissionDenied)
//   grpc-anonymous=<status>                 no token (expected Unauthenticated)
//   layer-global=OK:<entries>               gRPC GetSettingLayer (global)
//   provider:<key>=<source>:<value json>    ISettingsProvider (CachedSettingsProvider: Redis layers, gRPC fallback)
// The Redis connection string (with its password) is read from a file and never printed.
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.Contracts.Protos.Config.V1;

internal static class SettingsProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], otherOrganizationId = a[2];
        var redis = File.ReadAllText(a[3]).Trim();
        var address = a.Length > 4 ? a[4] : "http://localhost:7142";
        using var channel = GrpcChannel.ForAddress(address);
        var client = new SettingsService.SettingsServiceClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        await Line("grpc", async () =>
        {
            var reply = await client.GetSettingsAsync(new GetSettingsRequest { OrganizationId = organizationId }, auth);
            foreach (var s in reply.Settings)
            {
                Console.WriteLine($"grpc:{s.Key}={s.Source}:{s.ValueJson}");
            }
        });
        await Line("grpc-other-org", () => client.GetSettingsAsync(new GetSettingsRequest { OrganizationId = otherOrganizationId }, auth).ResponseAsync);
        await Line("grpc-anonymous", () => client.GetSettingsAsync(new GetSettingsRequest { OrganizationId = organizationId }).ResponseAsync);
        await Line("layer-global", async () =>
        {
            var reply = await client.GetSettingLayerAsync(new GetSettingLayerRequest(), auth);
            Console.WriteLine($"layer-global=OK:{reply.Entries.Count}");
        });

        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = $"Bearer {token}";
        using var cache = new RedisCache(Options.Create(new RedisCacheOptions { Configuration = redis }));
        // The service provider is used only without an HTTP context (consumer scopes, Phase 2B); the probe always has one.
        using var services = new ServiceCollection().BuildServiceProvider();
        var provider = new CachedSettingsProvider(cache, client, new HttpContextAccessor { HttpContext = context }, services,
            Options.Create(new SettingsProviderOptions()), NullLogger<CachedSettingsProvider>.Instance);
        await Line("provider", async () =>
        {
            foreach (var (key, value) in await provider.GetAsync(Guid.Parse(organizationId), [], CancellationToken.None))
            {
                Console.WriteLine($"provider:{key}={value.Source}:{value.ValueJson}");
            }
        });
    }

    private static async Task Line(string label, Func<Task> call)
    {
        try
        {
            await call();
            if (label is "grpc-other-org" or "grpc-anonymous")
            {
                Console.WriteLine($"{label}=OK");
            }
        }
        catch (RpcException ex)
        {
            Console.WriteLine($"{label}={ex.StatusCode}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{label}=ERROR:{ex.GetType().Name}");
        }
    }
}
