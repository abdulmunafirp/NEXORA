namespace Nexora.Gateway.OpenApi;

/// <summary>One downstream service shown in the gateway Swagger UI.</summary>
public sealed class GatewaySwaggerDocument
{
    /// <summary>Name in the Swagger UI service drop-down, e.g. <c>Identity</c>.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gateway-relative URL of the service's OpenAPI document, e.g. <c>/openapi/identity/v1.json</c>. The matching
    /// anonymous GET route must exist in the Ocelot route file.
    /// </summary>
    public string Url { get; set; } = string.Empty;
}

/// <summary>Gateway Swagger settings (section <c>Gateway:Swagger</c>). Enabled outside Production only.</summary>
public sealed class GatewaySwaggerOptions
{
    public const string SectionName = "Gateway:Swagger";

    /// <summary>Serves the combined Swagger UI at <c>/swagger</c>.</summary>
    public bool Enabled { get; set; }

    /// <summary>Downstream service documents, in drop-down order.</summary>
    public List<GatewaySwaggerDocument> Documents { get; set; } = [];
}

/// <summary>
/// Combined Swagger UI for the gateway: one drop-down entry per service. The documents are fetched through Ocelot,
/// and the services publish them without a server list, so "Try it out" calls go through the gateway.
/// </summary>
public static class GatewaySwaggerExtensions
{
    public static WebApplication UseGatewaySwagger(this WebApplication app, string title)
    {
        var options = app.Configuration.GetSection(GatewaySwaggerOptions.SectionName).Get<GatewaySwaggerOptions>();
        if (options is not { Enabled: true } || options.Documents.Count == 0)
        {
            return app;
        }

        app.UseSwaggerUI(ui =>
        {
            foreach (var document in options.Documents)
            {
                ui.SwaggerEndpoint(document.Url, document.Name);
            }

            ui.DocumentTitle = title;
        });
        return app;
    }
}
