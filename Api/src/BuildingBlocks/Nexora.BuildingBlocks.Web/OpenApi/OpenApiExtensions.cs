using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Nexora.BuildingBlocks.Web.OpenApi;

/// <summary>OpenAPI settings (section <c>OpenApi</c>).</summary>
public sealed class OpenApiSettings
{
    public const string SectionName = "OpenApi";

    /// <summary>Expose <c>/openapi/v1.json</c> and the Swagger UI at <c>/swagger</c>. Normally enabled outside Production only.</summary>
    public bool Enabled { get; set; }
}

/// <summary>OpenAPI document generation with the bearer security scheme.</summary>
public static class OpenApiExtensions
{
    private const string DocumentName = "v1";
    private const string DocumentPath = "/openapi/v1.json";
    private const string BearerSchemeId = "Bearer";

    public static IServiceCollection AddNexoraOpenApi(this IServiceCollection services, string title)
    {
        services.AddOpenApi(DocumentName, options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo
            {
                Title = title,
                Version = DocumentName,
                Description = $"{title}. All responses use the standard envelope {{ success, statusCode, data, message, errors[] }}.",
            };

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[BearerSchemeId] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Access token issued by the NEXORA Identity service.",
            };
            document.Security =
            [
                new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerSchemeId, document)] = [] },
            ];

            // No server list: Swagger UI then calls the host the page was opened from, so "Try it out" goes
            // through the gateway when the document is viewed there, and straight to the service otherwise.
            document.Servers = [];
            return Task.CompletedTask;
        }));
        return services;
    }

    /// <summary>
    /// Swagger UI static pages. Must run before authentication/authorization: the pages are not endpoints,
    /// so the authenticated-user fallback policy would otherwise answer 401 for <c>/swagger</c>.
    /// </summary>
    public static WebApplication UseNexoraSwaggerUi(this WebApplication app, string title)
    {
        app.UseSwaggerUI(ui =>
        {
            ui.SwaggerEndpoint(DocumentPath, title);
            ui.DocumentTitle = title;
        });
        return app;
    }

    /// <summary>The OpenAPI document endpoint (<c>/openapi/v1.json</c>), anonymous.</summary>
    public static WebApplication MapNexoraOpenApi(this WebApplication app)
    {
        app.MapOpenApi(DocumentPath).AllowAnonymous();
        return app;
    }
}
