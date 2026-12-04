using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Nexora.BuildingBlocks.Application.Responses;

namespace Nexora.Gateway.RateLimiting;

/// <summary>A stricter limit for one exact path, e.g. the login endpoint (Q11).</summary>
public sealed class RouteRateLimit
{
    /// <summary>Exact request path, case-insensitive, e.g. <c>/api/auth/login</c>.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Requests allowed per client IP within one window.</summary>
    public int PermitLimit { get; set; }

    /// <summary>Fixed window length in seconds.</summary>
    public int WindowSeconds { get; set; }
}

/// <summary>Gateway rate-limit settings (section <c>Gateway:RateLimiting</c>).</summary>
public sealed class GatewayRateLimitOptions
{
    public const string SectionName = "Gateway:RateLimiting";

    /// <summary>Turns rate limiting on or off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Requests allowed per client IP and API resource within one window.</summary>
    public int PermitLimit { get; set; } = 20;

    /// <summary>Fixed window length in seconds.</summary>
    public int WindowSeconds { get; set; } = 1;

    /// <summary>
    /// Per-path limits that replace the default limit for that path (IdentityAndAuthentication.md §1.11: login and
    /// change-password 10 per minute per client IP).
    /// </summary>
    public List<RouteRateLimit> Routes { get; set; } = [];
}

/// <summary>
/// Per-client-IP fixed-window rate limiting in front of Ocelot. Ocelot 25 only supports limiting by a client-ID
/// header, so the gateway uses the ASP.NET Core rate limiter instead. Only <c>/api/*</c> is limited; health probes
/// are never throttled. Paths listed in <c>Routes</c> get their own limit; every other path is limited per API
/// resource. Behind a reverse proxy, forwarded headers must be enabled so that
/// <see cref="ConnectionInfo.RemoteIpAddress"/> is the real client address.
/// </summary>
public static class GatewayRateLimiting
{
    private const string ApiPrefix = "/api/";
    private const int ResourceSegments = 3; // /api/{version}/{resource}

    public static IHostApplicationBuilder AddGatewayRateLimiting(this IHostApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection(GatewayRateLimitOptions.SectionName).Get<GatewayRateLimitOptions>()
            ?? new GatewayRateLimitOptions();
        if (settings.PermitLimit < 1 || settings.WindowSeconds < 1
            || settings.Routes.Any(r => string.IsNullOrWhiteSpace(r.Path) || r.PermitLimit < 1 || r.WindowSeconds < 1))
        {
            throw new InvalidOperationException(
                $"'{GatewayRateLimitOptions.SectionName}' requires PermitLimit >= 1 and WindowSeconds >= 1 (also for every entry in Routes, which needs a Path).");
        }

        var routes = settings.Routes.ToDictionary(r => r.Path.TrimEnd('/').ToLowerInvariant(), StringComparer.Ordinal);
        builder.Services.AddRateLimiter(options =>
        {
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                CreatePartition(context, settings, routes));
            options.OnRejected = WriteRejectionAsync;
        });
        return builder;
    }

    private static RateLimitPartition<string> CreatePartition(
        HttpContext context,
        GatewayRateLimitOptions settings,
        Dictionary<string, RouteRateLimit> routes)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!settings.Enabled || !path.StartsWith(ApiPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var normalised = path.TrimEnd('/').ToLowerInvariant();
        var (key, limit, window) = routes.TryGetValue(normalised, out var route)
            ? ($"{client}|route:{normalised}", route.PermitLimit, route.WindowSeconds)
            : ($"{client}|{ResourceOf(path)}", settings.PermitLimit, settings.WindowSeconds);
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromSeconds(window),
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    private static string ResourceOf(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return string.Join('/', segments.Take(ResourceSegments)).ToLowerInvariant();
    }

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(
                System.Globalization.CultureInfo.InvariantCulture);
        }

        const string message = "Too many requests. Please retry later.";
        var body = ApiResponse.Fail(StatusCodes.Status429TooManyRequests, message, [new ApiError("RATE_LIMITED", message)]);
        await response.WriteAsJsonAsync(body, cancellationToken);
    }
}
