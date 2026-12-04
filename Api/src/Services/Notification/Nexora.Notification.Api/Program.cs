using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Notification.Application;
using Nexora.Notification.Infrastructure;

const string ServiceName = NotificationSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Notification Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();

// Database first: its startup migrations and the catalogue seed must finish before Wolverine starts processing messages.
builder.AddNotificationInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(NotificationDispatcher).Assembly);

// Permissions from the Redis cache / User Administration; permission and setting catalogues published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, NotificationPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, NotificationSettingCatalog.Definitions);
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): recipients and contacts are read from User Administration with the client nexora-notification.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code.
return await app.RunJasperFxCommands(args);
