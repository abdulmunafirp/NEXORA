using JasperFx;
using Microsoft.AspNetCore.Http.Features;
using Nexora.BuildingBlocks.Messaging;
using Nexora.BuildingBlocks.Messaging.Authorization;
using Nexora.BuildingBlocks.Messaging.DeadLetters;
using Nexora.BuildingBlocks.Messaging.Settings;
using Nexora.BuildingBlocks.Security;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.BuildingBlocks.Web;
using Nexora.Document.Application;
using Nexora.Document.Infrastructure;

const string ServiceName = DocumentCatalogs.ServiceName;
const string ApiTitle = "NEXORA Document Service API";

var builder = WebApplication.CreateBuilder(args);

builder.AddNexoraServiceDefaults(ServiceName, ApiTitle);
builder.Services.AddNexoraControllers();

// Database first: its startup migrations must finish before Wolverine starts.
builder.AddDocumentInfrastructure();
builder.AddNexoraMessaging(ServiceName, typeof(DocumentService).Assembly);
builder.AddNexoraPermissionEvaluation();
builder.AddNexoraPermissionCatalog(ServiceName, DocumentCatalogs.Permissions);
builder.AddNexoraSettingCatalog(ServiceName, DocumentCatalogs.Settings);
builder.AddNexoraDataScope();

// Upload ceiling (technical, Documents:MaxUploadBytes); the business limit is the document.max-size-mb setting.
var maxUpload = builder.Configuration.GetValue<long?>($"{DocumentOptions.SectionName}:{nameof(DocumentOptions.MaxUploadBytes)}") ?? new DocumentOptions().MaxUploadBytes;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxUpload + (1024 * 1024));
builder.Services.Configure<FormOptions>(f => f.MultipartBodyLengthLimit = maxUpload);

var app = builder.Build();

app.UseNexoraServiceDefaults(ApiTitle);
app.UseNexoraDataScope();
app.MapControllers();
app.MapNexoraDeadLetterEndpoints();

// JasperFx command line: plain start by default; 'codegen write' pre-generates Wolverine handler code.
return await app.RunJasperFxCommands(args);
