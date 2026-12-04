using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace Nexora.BuildingBlocks.Observability;

/// <summary>
/// Reads the <c>X-Correlation-ID</c> request header (or creates one), returns it in the response,
/// adds it to every log entry and to the current trace as baggage so it flows over HTTP, gRPC and RabbitMQ.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";
    public const string BaggageKey = "correlation.id";

    /// <summary><see cref="HttpContext.Items"/> key holding the resolved correlation id.</summary>
    public const string ItemKey = "nexora.correlation-id";
    private const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context);
        context.TraceIdentifier = correlationId;
        context.Items[ItemKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        Activity.Current?.SetTag(BaggageKey, correlationId);
        Activity.Current?.SetBaggage(BaggageKey, correlationId);

        using (LogContext.PushProperty("correlationId", correlationId))
        {
            await next(context);
        }
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        return IsValid(incoming) ? incoming : Guid.NewGuid().ToString("N");
    }

    // Only accept short, safe identifiers to prevent log injection.
    private static bool IsValid(string value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
