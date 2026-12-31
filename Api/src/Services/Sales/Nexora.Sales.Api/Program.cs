using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Sales.Api.Grpc;
using Nexora.Sales.Application;
using Nexora.Sales.Infrastructure;

// Sales service (Phase 4 C8, SalesOrders.md): the price engine and customer orders of a branch – drafts with category defaults,
// estimates with output GST, confirmation with Inventory rate locks and gapless numbers, design photos through the Document service.
const string ServiceName = SalesSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Sales API";

var builder = WebApplication.CreateBuilder(args);

// Test seams (Sales:Testing:*) are refused outside Development before anything else is configured (TC-C10b-5).
builder.EnsureSalesTestSeamsAllowed();
builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service tokens on internal gRPC: the Document service checks design photos with the user's token through DocumentOwner.
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddSalesInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(SalesPermissions).Assembly);

builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, SalesPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, SalesSettingCatalog.Definitions);

// Orders follow the user's data scope (branches).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): Sales calls User Administration, Party, Accounting Configuration, Inventory and Configuration with its own token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<DocumentOwnerGrpcService>();
app.MapGrpcService<AccountingSourceLedgerGrpcService>();
app.MapGrpcService<ReportingFeedGrpcService>();
app.MapGrpcService<CustomerMetalLedgerGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
