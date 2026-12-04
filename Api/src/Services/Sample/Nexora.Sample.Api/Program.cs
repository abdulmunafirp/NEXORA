using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Sample.Application;
using Nexora.Sample.Api.Grpc;
using Nexora.Sample.Application.SampleItems;
using Nexora.Sample.Infrastructure;

const string ServiceName = "nexora-sample";
const string ApiTitle = "NEXORA Sample Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddSampleInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(CreateSampleItem).Assembly);

// Every [HasPermission] is decided from the Redis cache / User Administration (RolePermissionManagement.md §1.5);
// the catalogue of the enforced permissions is published at startup (§1.1).
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, SamplePermissions.Catalog);

// Sample items are limited to the user's data scope (DataAccessScopes.md §1.3, reference implementation).
builder.AddNexoraDataScope();

// Development-only accounting event harness (AccountingEventMapping.md §1.7): off unless Harness:Enabled and Development.
builder.Services.AddOptions<Nexora.Sample.Application.Harness.HarnessOptions>().Bind(builder.Configuration.GetSection(Nexora.Sample.Application.Harness.HarnessOptions.SectionName));

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapGrpcService<SampleItemsGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
