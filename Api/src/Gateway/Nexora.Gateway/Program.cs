using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;
using Nexora.BuildingBlocks.Web.Health;
using Nexora.Gateway.OpenApi;
using Nexora.Gateway.RateLimiting;
using Ocelot.DependencyInjection;
using Ocelot.Middleware;

const string ServiceName = "nexora-gateway";
const string ApiTitle = "NEXORA API Gateway";

var builder = WebApplication.CreateBuilder(args);

// Route definitions: ocelot.json (global settings) + ocelot.{profile}.json (routes and downstream hosts).
// The profile defaults to the environment name and can be overridden with Gateway:RouteProfile (e.g. "Docker").
var routeProfile = builder.Configuration["Gateway:RouteProfile"] ?? builder.Environment.EnvironmentName;
builder.Configuration
    .AddJsonFile("ocelot.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"ocelot.{routeProfile}.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables();

// Ocelot authorizes per route (AuthenticationOptions in the route files), so no global fallback policy here.
builder.AddNexoraServiceDefaults(ServiceName, ApiTitle, requireAuthenticatedUserByDefault: false);

// Only the first-time setup route (/api/v1/setup/*) authenticates with this scheme: setup-session tokens carry no
// organisation and are refused by the default scheme on every other route (TemporarySetupAccount.md).
builder.AddNexoraSetupSessionAuthentication();
builder.AddGatewayRateLimiting();
builder.Services.AddOcelot(builder.Configuration);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseGatewaySwagger(ApiTitle);
app.UseRateLimiter();

// Gateway-local endpoints (health) run first; every other request falls through to Ocelot.
app.UseEndpoints(_ => { });
await app.UseOcelot();

await app.RunAsync();

/// <summary>Entry point marker (used by tooling).</summary>
public partial class Program;
