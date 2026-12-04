using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.BuildingBlocks.Security;

/// <summary>The service's own client credentials (section <c>ServiceIdentity</c>, P2B-Q17). The secret comes from the secret store only.</summary>
public sealed class ServiceIdentityOptions
{
    public const string SectionName = "ServiceIdentity";

    /// <summary>Identity Service token endpoint, e.g. <c>http://localhost:7111/api/auth/service-token</c> (not through the gateway).</summary>
    public string? TokenEndpoint { get; set; }

    public string? ClientId { get; set; }

    /// <summary>User secrets locally, a Docker secret in production; never in files of the repository.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>A cached token is renewed this many seconds before it expires.</summary>
    public int RenewBeforeSeconds { get; set; } = 60;
}

/// <summary>
/// Client-credentials tokens from the Identity Service, cached until shortly before expiry (shared by the whole host).
/// A refused or unreachable token endpoint is a transient failure (<see cref="DependencyUnavailableException"/>).
/// </summary>
public sealed class ServiceTokenProvider(IHttpClientFactory httpClients, IOptions<ServiceIdentityOptions> options, TimeProvider timeProvider) : IServiceTokenProvider
{
    public const string HttpClientName = "nexora-service-identity";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private (string Token, DateTimeOffset RenewAt)? _cached;

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken)
    {
        if (_cached is { } fresh && timeProvider.GetUtcNow() < fresh.RenewAt)
        {
            return fresh.Token;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is { } again && timeProvider.GetUtcNow() < again.RenewAt)
            {
                return again.Token;
            }

            var (token, expiresIn) = await RequestAsync(cancellationToken);
            _cached = (token, timeProvider.GetUtcNow().AddSeconds(Math.Max(expiresIn - options.Value.RenewBeforeSeconds, 10)));
            return token;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(string Token, int ExpiresIn)> RequestAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        try
        {
            using var response = await httpClients.CreateClient(HttpClientName).PostAsJsonAsync(settings.TokenEndpoint, new { clientId = settings.ClientId, clientSecret = settings.ClientSecret }, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<TokenEnvelope>(cancellationToken);
            return body?.Data?.AccessToken is { Length: > 0 } token ? (token, body.Data.ExpiresIn) : throw new InvalidOperationException("The token response has no access token.");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            throw new DependencyUnavailableException("The service token could not be obtained from the Identity Service; the operation will be retried.", ex);
        }
    }

    private sealed record TokenEnvelope(TokenData? Data);

    private sealed record TokenData(string? AccessToken, int ExpiresIn);
}

/// <summary>Registration of the service's own identity.</summary>
public static class ServiceTokenProviderExtensions
{
    /// <summary>Registers <see cref="IServiceTokenProvider"/>; the host refuses to start without endpoint, client id and secret.</summary>
    public static IHostApplicationBuilder AddNexoraServiceIdentity(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<ServiceIdentityOptions>().Bind(builder.Configuration.GetSection(ServiceIdentityOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.TokenEndpoint, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(o.ClientId) && !string.IsNullOrWhiteSpace(o.ClientSecret),
                "ServiceIdentity: TokenEndpoint, ClientId and ClientSecret (secret store) must be configured.")
            .ValidateOnStart();
        builder.Services.AddHttpClient(ServiceTokenProvider.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(5));
        builder.Services.AddSingleton<IServiceTokenProvider, ServiceTokenProvider>();
        return builder;
    }
}
