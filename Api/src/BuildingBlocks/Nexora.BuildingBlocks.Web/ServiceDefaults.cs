using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Application.Paging;
using Nexora.BuildingBlocks.Application.Responses;
using Nexora.BuildingBlocks.Observability;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web.ErrorHandling;
using Nexora.BuildingBlocks.Web.Health;
using Nexora.BuildingBlocks.Web.OpenApi;
using Nexora.BuildingBlocks.Web.Security;

namespace Nexora.BuildingBlocks.Web;

/// <summary>CORS settings (section <c>Cors</c>).</summary>
public sealed class CorsSettings
{
    public const string SectionName = "Cors";
    public const string PolicyName = "nexora-cors";

    /// <summary>Browser origins allowed to call the API, for example the frontend URL.</summary>
    public string[] AllowedOrigins { get; set; } = [];
}

/// <summary>
/// One-call setup shared by every NEXORA web host: observability, security, error handling,
/// security headers, CORS, health checks and OpenAPI.
/// </summary>
public static class ServiceDefaults
{
    /// <summary>Registers the shared services. Call first in <c>Program.cs</c>.</summary>
    /// <param name="builder">Web application builder.</param>
    /// <param name="serviceName">Logical service name (logs, traces, queues), for example <c>nexora-sample</c>.</param>
    /// <param name="apiTitle">Title of the OpenAPI document.</param>
    /// <param name="requireAuthenticatedUserByDefault">
    /// Require an authenticated user on every endpoint unless it opts out (default). The gateway passes <c>false</c>.
    /// </param>
    public static WebApplicationBuilder AddNexoraServiceDefaults(
        this WebApplicationBuilder builder,
        string serviceName,
        string apiTitle,
        bool requireAuthenticatedUserByDefault = true)
    {
        builder.AddNexoraObservability(serviceName);
        builder.AddNexoraSecurity(requireAuthenticatedUserByDefault);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddNexoraForwardedHeaders(builder.Configuration);
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();
        builder.Services.AddHealthChecks();
        builder.Services.AddHsts(hsts =>
        {
            hsts.MaxAge = TimeSpan.FromDays(365);
            hsts.IncludeSubDomains = true;
        });

        var corsSettings = builder.Configuration.GetSection(CorsSettings.SectionName).Get<CorsSettings>() ?? new CorsSettings();
        // Credentials (the HttpOnly refresh cookie) are allowed for the configured frontend origins only (§1.11).
        builder.Services.AddCors(cors => cors.AddPolicy(CorsSettings.PolicyName, policy => policy
            .WithOrigins(corsSettings.AllowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName)));

        builder.Services.Configure<OpenApiSettings>(builder.Configuration.GetSection(OpenApiSettings.SectionName));
        builder.Services.AddNexoraOpenApi(apiTitle);

        // Row cap of the export endpoints; an invalid value stops the service at startup instead of at the first export.
        builder.Services.AddOptions<ExportOptions>()
            .Bind(builder.Configuration.GetSection(ExportOptions.SectionName))
            .Validate(o => o.MaxRows is >= ExportOptions.MinMaxRows and <= ExportOptions.UpperMaxRows, $"Export:MaxRows must be between {ExportOptions.MinMaxRows} and {ExportOptions.UpperMaxRows}.")
            .ValidateOnStart();
        return builder;
    }

    /// <summary>
    /// Registers MVC controllers with the standard JSON settings and the envelope format for model-binding errors.
    /// </summary>
    public static IMvcBuilder AddNexoraControllers(this IServiceCollection services) =>
        services.AddControllers()
            .AddJsonOptions(json => json.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .ConfigureApiBehaviorOptions(api => api.InvalidModelStateResponseFactory = context =>
            {
                var errors = context.ModelState
                    .Where(entry => entry.Value?.Errors.Count > 0)
                    .SelectMany(entry => entry.Value!.Errors.Select(error =>
                        new ApiError("invalid_request", string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Invalid value." : error.ErrorMessage, entry.Key)))
                    .ToList();
                return new BadRequestObjectResult(
                    ApiResponse.Fail(StatusCodes.Status400BadRequest, "One or more validation errors occurred.", errors));
            });

    /// <summary>Adds the shared middleware in the correct order. Call right after <c>Build()</c>.</summary>
    public static WebApplication UseNexoraServiceDefaults(this WebApplication app, string apiTitle)
    {
        // Before everything else, so logs, rate limiting and HSTS see the real client address and scheme.
        if (app.Configuration.GetSection(ForwardedHeadersSettings.SectionName).Get<ForwardedHeadersSettings>()?.Enabled == true)
        {
            app.UseForwardedHeaders();
        }

        // Observability next: the correlation id covers every log line and the request log sees the final status
        // code written by the exception handler (otherwise handled 4xx outcomes were logged as 500 errors, F12).
        app.UseNexoraObservability();
        app.UseExceptionHandler();
        app.UseNexoraStatusCodeEnvelope();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        var openApiEnabled = app.Configuration.GetSection(OpenApiSettings.SectionName).Get<OpenApiSettings>()?.Enabled == true;
        if (openApiEnabled)
        {
            app.UseNexoraSwaggerUi(apiTitle);
        }

        app.UseRouting();
        app.UseCors(CorsSettings.PolicyName);
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapNexoraHealthChecks();
        if (openApiEnabled)
        {
            app.MapNexoraOpenApi();
        }

        return app;
    }
}
