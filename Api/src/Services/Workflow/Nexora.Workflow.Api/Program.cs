using JasperFx;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Workflow.Api.Approvals;
using Nexora.Workflow.Application;
using Nexora.Workflow.Application.Approvals;
using Nexora.Workflow.Infrastructure;

const string ServiceName = WorkflowPermissions.ServiceName;
const string ApiTitle = "NEXORA Workflow API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();

// Database first: its startup migrations must finish before Wolverine starts processing messages.
builder.AddWorkflowInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(CreateApprovalRule).Assembly);

// Permissions from the Redis cache / User Administration; permission catalogue published at startup.
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, WorkflowPermissions.Catalog);

// Approvals are limited to the approver's data scope: company and branches (ApprovalWorkflow.md §1.3).
builder.AddNexoraDataScope();

// Bulk approval runs the single-approval use case per item through the bus (next_step 2026-11-24).
builder.Services.AddScoped<IApprovalCommandSender, BusApprovalCommandSender>();
builder.Services.AddScoped<BulkApprovalCoordinator>();

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code (Dockerfile).
return await app.RunJasperFxCommands(args);
