using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Identity.Application;

namespace Nexora.Identity.Api;

/// <summary>
/// Client address, user agent and correlation id of the current request. The address is the one after
/// forwarded-headers processing, so behind the gateway (which sets <c>X-Forwarded-For</c>) it is the browser's.
/// </summary>
public sealed class HttpClientContext(IHttpContextAccessor httpContextAccessor, ICorrelationContext correlation) : IClientContext
{
    public string? ClientIp => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent
    {
        get
        {
            var value = httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
            return string.IsNullOrEmpty(value) ? null : value;
        }
    }

    public string? CorrelationId => correlation.CorrelationId;
}
