using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Purchasing.Api.Grpc;
using Nexora.Purchasing.Application;
using Nexora.Purchasing.Infrastructure;

// Purchasing service (Phase 4 C5, SupplierBills.md): supplier bills of a branch – drafts with metal, jewellery, stone and service
// lines, tax by Accounting Configuration, approval by Workflow, gapless numbers, the accounting event and the stock receipt.
const string ServiceName = PurchasingSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Purchasing API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service tokens on internal gRPC: the Document service checks bill attachments with its client-credentials token.
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddPurchasingInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(PurchasingPermissions).Assembly);

builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, PurchasingPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, PurchasingSettingCatalog.Definitions);

// Bills follow the user's data scope (branches).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): Purchasing calls User Administration, Party, Accounting Configuration, Inventory and Configuration
// with its own token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<DocumentOwnerGrpcService>();
app.MapGrpcService<AccountingSourceLedgerGrpcService>();
app.MapGrpcService<JobWorkLedgerGrpcService>();
app.MapGrpcService<ReportingFeedGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
