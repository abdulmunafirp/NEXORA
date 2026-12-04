using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Companies;
using Nexora.Reporting.Infrastructure;

const string ServiceName = ReportingSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Reporting Service API";

var builder = WebApplication.CreateBuilder(args);

// Test seams are refused outside Development before anything else is configured (C2 Q4).
builder.EnsureReportingTestSeamsAllowed();
builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddReportingInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(GetProjectionStatus).Assembly);

// Permissions from the Redis cache / User Administration; permission and setting catalogues published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, ReportingPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, ReportingSettingCatalog.Definitions);

// Ledger projections (C2) are limited to the user's data scope: company, branches (Phase3_Overview.md §4.3).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): the sync worker reads the accounting services with the Reporting client-credentials token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code.
return await app.RunJasperFxCommands(args);
