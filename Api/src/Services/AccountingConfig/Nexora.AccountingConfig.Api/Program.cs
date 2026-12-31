using JasperFx;
using Nexora.AccountingConfig.Api.Grpc;
using Nexora.AccountingConfig.Application;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Infrastructure;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;

const string ServiceName = AccountingConfigSettingCatalog.ServiceName;
const string ApiTitle = "NEXORA Accounting Configuration Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// Service identity (P2B-Q17): internal gRPC methods also accept service tokens (audience nexora-internal).
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddAccountingConfigInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(GetAccountingContext).Assembly);

// Permissions from the Redis cache / User Administration; permission and setting catalogues published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, AccountingConfigPermissions.Catalog);
builder.AddNexoraSettingCatalog(ServiceName, AccountingConfigSettingCatalog.Definitions);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.MapControllers();
app.MapGrpcService<AccountLookupGrpcService>();
app.MapGrpcService<PeriodGrpcService>();
app.MapGrpcService<MappingResolverGrpcService>();
app.MapGrpcService<TaxGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
