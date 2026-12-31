using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Inventory.Api.Grpc;
using Nexora.Inventory.Application;
using Nexora.Inventory.Infrastructure;

// Inventory service (Phase 4 C3, InventoryMasters.md, BoardRates.md): metals, purities, item categories, designs, warehouses
// and locations of a company, the daily board rates and the rate locks; stock (C4, StockManagement.md): pieces, lots, stock
// documents, the stock ledger, reservations and the accounting events of adjustments and melts.
const string ServiceName = InventorySettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Inventory API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service tokens on internal gRPC: Sales and Purchasing read rates and categories with their client-credentials token.
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddInventoryInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(InventoryPermissions).Assembly);

builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, InventoryPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, InventorySettingCatalog.Definitions);

// Warehouses and locations follow the user's data scope (InventoryMasters.md §1.5).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): Inventory calls User Administration, Accounting Configuration, Party and Configuration with its own token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<RateGrpcService>();
app.MapGrpcService<CategoryLookupGrpcService>();
app.MapGrpcService<StockGrpcService>();
app.MapGrpcService<AccountingSourceLedgerGrpcService>();
app.MapGrpcService<StockValuationGrpcService>();
app.MapGrpcService<ReportingFeedGrpcService>();
app.MapGrpcService<DocumentOwnerGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
