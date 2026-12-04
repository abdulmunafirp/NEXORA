using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;
using Nexora.Identity.Application.Administration;
using Nexora.Identity.Api;
using Nexora.Identity.Application;
using Nexora.Identity.Application.Provisioning;
using Nexora.Identity.Infrastructure;

const string ServiceName = "nexora-identity";
const string ApiTitle = "NEXORA Identity API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();
builder.Services.Configure<CorsSettings>(builder.Configuration.GetSection(CorsSettings.SectionName));
builder.Services.AddScoped<IClientContext, HttpClientContext>();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddIdentityInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(UserCreatedHandler).Assembly);

// Every [HasPermission] is decided from the Redis cache / User Administration (RolePermissionManagement.md §1.5);
// the catalogue of the enforced permissions is published at startup (§1.1).
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, IdentityPermissions.Catalog);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
