using JasperFx;
using Nexora.Audit.Application.AuditRecords;
using Nexora.Audit.Infrastructure;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Audit.Application;
using Nexora.Contracts.IntegrationEvents.Audit;

const string ServiceName = "nexora-audit";
const string ApiTitle = "NEXORA Audit Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddAuditInfrastructure();

// The hash chain is built one record at a time: the AuditRecordedV1 listener is sequential (AuditTrail.md §1.2).
var messaging = new NexoraMessagingSetup();
messaging.SequentialListeners.Add(typeof(AuditRecordedV1));
builder.AddNexoraMessaging(ServiceName, messaging, typeof(AuditRecordedHandler).Assembly);

// Every [HasPermission] is decided from the Redis cache / User Administration (RolePermissionManagement.md §1.5);
// the catalogue of the enforced permissions is published at startup (§1.1).
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, AuditPermissions.Catalog);

// Queries see the active organisation's records; records without an organisation only System Administrators
// (AuditTrail.md §1.3, S5-Q1). The request's scope comes from the data-scope building block.
builder.AddNexoraDataScope();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
