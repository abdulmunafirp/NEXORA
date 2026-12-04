using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using IPNetwork = System.Net.IPNetwork;

namespace Nexora.BuildingBlocks.Web.Security;

/// <summary>
/// Forwarded-headers settings (section <c>ForwardedHeaders</c>). Behind a reverse proxy (OpenShift router,
/// ingress controller, load balancer) the TCP peer is the proxy, so per-client features (gateway rate limiting,
/// logs, audit) need the client address from <c>X-Forwarded-For</c>. Disabled by default.
/// </summary>
public sealed class ForwardedHeadersSettings
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>Honour <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> from the trusted proxies below.</summary>
    public bool Enabled { get; set; }

    /// <summary>Trusted proxy addresses, for example <c>10.0.0.5</c>.</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>Trusted proxy networks in CIDR notation, for example <c>10.128.0.0/14</c>.</summary>
    public string[] KnownNetworks { get; set; } = [];

    /// <summary>How many proxy hops to unwind (one per trusted proxy in the chain).</summary>
    public int ForwardLimit { get; set; } = 1;
}

/// <summary>
/// Configures <see cref="ForwardedHeadersOptions"/> from <see cref="ForwardedHeadersSettings"/>.
/// Only explicitly configured proxies are trusted: the framework's implicit loopback trust is removed, and enabling
/// the feature without any trusted proxy fails at startup (trusting every sender would let clients spoof their IP
/// and evade per-IP rate limits). <c>X-Forwarded-Host</c> is not honoured.
/// </summary>
public static class ForwardedHeadersSetup
{
    public static ForwardedHeadersSettings AddNexoraForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ForwardedHeadersSettings.SectionName).Get<ForwardedHeadersSettings>()
            ?? new ForwardedHeadersSettings();
        if (!settings.Enabled)
        {
            return settings;
        }

        var proxies = settings.KnownProxies.Select(ParseAddress).ToList();
        var networks = settings.KnownNetworks.Select(ParseNetwork).ToList();
        if (proxies.Count == 0 && networks.Count == 0)
        {
            throw new InvalidOperationException(
                $"'{ForwardedHeadersSettings.SectionName}:Enabled' is true but no KnownProxies or KnownNetworks are configured.");
        }

        if (settings.ForwardLimit < 1)
        {
            throw new InvalidOperationException($"'{ForwardedHeadersSettings.SectionName}:ForwardLimit' must be at least 1.");
        }

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = settings.ForwardLimit;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            proxies.ForEach(options.KnownProxies.Add);
            networks.ForEach(options.KnownIPNetworks.Add);
        });
        return settings;
    }

    private static IPAddress ParseAddress(string value) =>
        IPAddress.TryParse(value.Trim(), out var address)
            ? address
            : throw new InvalidOperationException($"'{ForwardedHeadersSettings.SectionName}:KnownProxies' contains an invalid IP address '{value}'.");

    private static IPNetwork ParseNetwork(string value) =>
        IPNetwork.TryParse(value.Trim(), out var network)
            ? network
            : throw new InvalidOperationException($"'{ForwardedHeadersSettings.SectionName}:KnownNetworks' contains an invalid CIDR network '{value}'.");
}
