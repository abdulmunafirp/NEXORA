using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Party.Api.Grpc;
using Nexora.Party.Application;
using Nexora.Party.Infrastructure;

// Party service (Phase 4 C1, PartyMaster.md): customers, suppliers and karigars of a company; owns the party master
// that the Accounting Engine held in Phase 2B (same ids, PartySnapshotV1 projection).
const string ServiceName = PartySettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Party API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service tokens on internal gRPC: Sales, Purchasing and Reporting look parties up with their client-credentials token.
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddPartyInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(PartyPermissions).Assembly);

builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, PartyPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, PartySettingCatalog.Definitions);

// Branch restriction of parties follows the user's data scope (PartyMaster.md §1.6).
builder.AddNexoraDataScope();

// Service identity (P2B-Q17): the Party service calls Accounting Configuration, the Engine and User Administration with its own token.
builder.AddNexoraServiceIdentity();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<PartyLookupGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
