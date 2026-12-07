using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Web;
using Nexora.UserAdmin.Api.Controllers;
using Nexora.UserAdmin.Api.Grpc;
using Nexora.UserAdmin.Application.Organizations;
using Nexora.UserAdmin.Infrastructure;

const string ServiceName = "nexora-useradmin";
const string ApiTitle = "NEXORA User Administration API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);

// X13 Plan 3: the internal OrganizationService also accepts service tokens (Reporting's organisation re-sync); only
// GetOrganization / GetDescendants, and only with admin.organization.view in the token (OrganizationGrpcService).
builder.AddNexoraServiceAuthentication();
builder.Services.AddNexoraControllers();
builder.AddNexoraSetupPolicy(); // first-time setup endpoints only (TemporarySetupAccount.md)
builder.Services.AddGrpc();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddUserAdminInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(CreateOrganizationUnit).Assembly);

// Permissions are evaluated through the shared Redis cache with an in-process loader instead of the gRPC call to
// itself (RolePermissionManagement.md §1.5); the own catalogue is registered in-process by the startup initializer.
builder.AddNexoraPermissionEvaluation(useRemoteSource: false);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.MapControllers();
app.MapGrpcService<OrganizationGrpcService>();
app.MapGrpcService<PermissionGrpcService>();
app.MapGrpcService<ApproverCheckGrpcService>();
app.MapGrpcService<UserDirectoryGrpcService>();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
