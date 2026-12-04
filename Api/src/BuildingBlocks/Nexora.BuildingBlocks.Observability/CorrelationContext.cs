using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.BuildingBlocks.Observability;

/// <summary>
/// Reads the correlation id set by <see cref="CorrelationIdMiddleware"/>: from the current trace baggage
/// (flows into in-process handlers and child activities), falling back to the current HTTP request.
/// Safe as a singleton: every read uses the ambient activity or request.
/// </summary>
public sealed class CorrelationContext(IHttpContextAccessor httpContextAccessor) : ICorrelationContext
{
    public string? CorrelationId =>
        Activity.Current?.GetBaggageItem(CorrelationIdMiddleware.BaggageKey)
        ?? httpContextAccessor.HttpContext?.Items[CorrelationIdMiddleware.ItemKey] as string;
}
