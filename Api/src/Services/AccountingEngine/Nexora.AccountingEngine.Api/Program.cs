using JasperFx;
using Nexora.AccountingEngine.Application;
using Nexora.AccountingEngine.Api.Grpc;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Infrastructure;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;

const string ServiceName = EngineSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Accounting Engine API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service tokens on internal gRPC (Phase 3): the Reporting service reads the ledger feed with its client-credentials token.
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddAccountingEngineInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(CreateJournal).Assembly);

// Permissions from the Redis cache / User Administration; permission and setting catalogues published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, EnginePermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, EngineSettingCatalog.Definitions);

// Journals are limited to the user's data scope: company, branches, own records (JournalManagement.md §1.1).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): message consumers call Accounting Configuration with the Engine's client-credentials token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<PostingStatusGrpcService>();
app.MapGrpcService<LedgerFeedGrpcService>();
app.MapGrpcService<PartyMigrationGrpcService>();
app.MapGrpcService<PartyUsageGrpcService>();
// Phase 3 C9: attachment access for the Document service (user token forwarded).
app.MapGrpcService<DocumentOwnerGrpcService>();
// Phase 4 C6: open items and bank accounts for the Purchasing payment screen (service tokens with accounts.payables.lookup).
app.MapGrpcService<OpenItemsGrpcService>();
app.MapGrpcService<BankAccountLookupGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
