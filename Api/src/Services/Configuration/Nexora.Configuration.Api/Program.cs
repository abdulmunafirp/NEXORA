using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;
using Nexora.Configuration.Api.Grpc;
using Nexora.Configuration.Application;
using Nexora.Configuration.Application.Settings;
using Nexora.Configuration.Infrastructure;

const string ServiceName = "nexora-config";
const string ApiTitle = "NEXORA Configuration Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service identity (P2B-Q17): the settings gRPC also accepts service tokens (config.setting.view).
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddConfigurationInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(SetSettingValue).Assembly);

// Permissions from the Redis cache / User Administration (RolePermissionManagement.md §1.5); catalogue published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, ConfigurationPermissions.Catalog);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.MapControllers();
app.MapGrpcService<SettingsGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
