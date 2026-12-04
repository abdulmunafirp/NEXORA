using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexora.BuildingBlocks.Application.Abstractions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Nexora.BuildingBlocks.Application.Exceptions;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

namespace Nexora.BuildingBlocks.Observability;

/// <summary>Observability settings (section <c>Observability</c>).</summary>
public sealed class ObservabilityOptions
{
    public const string SectionName = "Observability";

    /// <summary>OTLP (gRPC) collector endpoint, for example <c>http://otel-collector:4317</c>. Empty disables export.</summary>
    public string? OtlpEndpoint { get; set; }

    /// <summary>Additional ActivitySource names to trace (Wolverine, Npgsql and ASP.NET Core are always included).</summary>
    public string[]? AdditionalTraceSources { get; set; }
}

/// <summary>Registration helpers for logging, tracing and metrics.</summary>
public static class ObservabilityExtensions
{
    private const string WolverineSource = "Wolverine";
    private const string WolverineInvocationFailedTemplate = "Invocation of {Message} failed!";
    private const string WolverineMeters = "Wolverine*";
    private static readonly string[] IgnoredTracePaths = ["/health", "/openapi", "/swagger"];

    /// <summary>
    /// Configures Serilog (structured JSON to the console, optionally OTLP) and OpenTelemetry traces and metrics
    /// for ASP.NET Core, HttpClient (including gRPC clients), Npgsql and Wolverine (RabbitMQ).
    /// </summary>
    public static IHostApplicationBuilder AddNexoraObservability(this IHostApplicationBuilder builder, string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        var settings = builder.Configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
            ?? new ObservabilityOptions();
        var serviceVersion = typeof(ObservabilityExtensions).Assembly.GetName().Version?.ToString() ?? "0.0.0";

        builder.Services.AddSerilog((services, logger) =>
        {
            logger
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("service", serviceName)
                .Filter.ByExcluding(IsInlineBusinessFailure)
                .WriteTo.Console(new RenderedCompactJsonFormatter());

            if (!string.IsNullOrWhiteSpace(settings.OtlpEndpoint))
            {
                logger.WriteTo.OpenTelemetry(otlp =>
                {
                    otlp.Endpoint = settings.OtlpEndpoint;
                    otlp.Protocol = OtlpProtocol.Grpc;
                    otlp.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
                });
            }
        });

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: serviceVersion))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(aspnet => aspnet.Filter = ShouldTrace)
                .AddHttpClientInstrumentation()
                .AddNpgsql()
                .AddSource(WolverineSource)
                .AddSource(settings.AdditionalTraceSources ?? []))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(WolverineMeters));

        if (!string.IsNullOrWhiteSpace(settings.OtlpEndpoint))
        {
            telemetry.UseOtlpExporter(OtlpExportProtocol.Grpc, new Uri(settings.OtlpEndpoint));
        }

        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton<ICorrelationContext, CorrelationContext>();
        return builder;
    }

    /// <summary>Adds correlation-ID handling and structured request logging. Call early in the pipeline.</summary>
    /// <summary>
    /// Correlation id and request logging. Register <b>before</b> the exception handler so the request log
    /// records the final status code (a handled validation error is a 400, not a 500).
    /// </summary>
    public static IApplicationBuilder UseNexoraObservability(this IApplicationBuilder app)
    {
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseSerilogRequestLogging(options =>
        {
            options.GetLevel = RequestLogLevel;
            // Client address after forwarded-headers processing (the proxy address when not behind a trusted proxy).
            options.EnrichDiagnosticContext = (diagnostics, context) =>
                diagnostics.Set("clientIp", context.Connection.RemoteIpAddress?.ToString());
        });
        return app;
    }

    /// <summary>5xx and unhandled exceptions are errors; 4xx are expected client outcomes.</summary>
    private static LogEventLevel RequestLogLevel(HttpContext context, double elapsedMilliseconds, Exception? exception) =>
        exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
            : LogEventLevel.Information;

    /// <summary>
    /// Wolverine logs every failed inline <c>InvokeAsync</c> at Error ("Invocation of {Message} failed!"), including
    /// expected business failures that the API answers with a 4xx. Those are dropped here; the exception handler logs
    /// them once at Information. Real failures and message-consumer failures are untouched.
    /// </summary>
    private static bool IsInlineBusinessFailure(LogEvent logEvent) =>
        logEvent.Exception is { } exception
        && BusinessFailures.IsBusinessFailure(exception)
        && logEvent.MessageTemplate.Text == WolverineInvocationFailedTemplate;

    private static bool ShouldTrace(HttpContext context) =>
        !IgnoredTracePaths.Any(path => context.Request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase));
}
