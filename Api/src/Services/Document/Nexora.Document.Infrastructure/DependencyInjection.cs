using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Infrastructure.Settings;
using Nexora.BuildingBlocks.Messaging;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Document.Application;
using Nexora.Document.Infrastructure.Persistence;
using Nexora.Document.Infrastructure.Storage;

namespace Nexora.Document.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the document store (migrations at start-up), the file store, the scanner (Development only in the
    /// Development environment – P3-Q15), the Engine owner client, the settings and the workers. Call before
    /// <c>AddNexoraMessaging</c>.
    /// </summary>
    public static IHostApplicationBuilder AddDocumentInfrastructure(this IHostApplicationBuilder builder)
    {
        var section = builder.Configuration.GetSection(DocumentOptions.SectionName);
        var settings = section.Get<DocumentOptions>() ?? new DocumentOptions();
        if (settings.Scanner == "Development" && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Documents:Scanner 'Development' does not check files and is refused outside the Development environment; configure ClamAV.");
        }

        builder.Services.AddOptions<DocumentOptions>().Bind(section)
            .Validate(o => o.Storage.Provider == "FileSystem" && !string.IsNullOrWhiteSpace(o.Storage.Root), "Documents:Storage: Provider FileSystem (S3 follows with the Docker work) and a Root are required.")
            .Validate(o => o.Scanner is "Development" or "ClamAV" && (o.Scanner != "ClamAV" || (!string.IsNullOrWhiteSpace(o.ClamAV.Host) && o.ClamAV.Port is >= 1 and <= 65535)),
                "Documents:Scanner must be Development or ClamAV (ClamAV needs Host and Port).")
            .Validate(o => o.MaxPerEntity is >= 1 and <= 200 && o.ScanAttempts is >= 1 and <= 10 && o.ScanPollSeconds is >= 1 and <= 600 && o.MaxUploadBytes is >= 1024 * 1024 and <= 200L * 1024 * 1024
                           && o.OrphanSweepMinutes is >= 1 and <= 10080 && o.CallTimeoutSeconds is >= 1 and <= 120 && Uri.TryCreate(o.EngineAddress, UriKind.Absolute, out _),
                "Documents: MaxPerEntity 1-200, ScanAttempts 1-10, ScanPollSeconds 1-600, MaxUploadBytes 1-200 MB, OrphanSweepMinutes 1-10080, CallTimeoutSeconds 1-120, EngineAddress an absolute URL.")
            .Validate(o => o.OwnerServices.All(s => s.Key.Length is >= 2 and <= 40 && s.Key.EndsWith('.') && Uri.TryCreate(s.Value, UriKind.Absolute, out _)),
                "Documents:OwnerServices maps owner-type prefixes ending in '.' to absolute gRPC addresses.")
            .Validate(o => o.Thumbnails.Size is >= 32 and <= 1024 && o.Thumbnails.Quality is >= 1 and <= 100 && o.Thumbnails.MaxSourcePixels is >= 1_000_000 and <= 200_000_000 && o.Thumbnails.MaxOwners is >= 1 and <= 200,
                "Documents:Thumbnails: Size 32-1024, Quality 1-100, MaxSourcePixels 1-200 million, MaxOwners 1-200.")
            .ValidateOnStart();

        builder.AddNexoraDbContext<DocumentDbContext>();
        builder.AddNexoraRedisCache();
        builder.AddNexoraSettingsProvider();
        builder.Services.AddHttpContextAccessor();
        // One DocumentOwner client per owning service, named by owner-type prefix (Y15): accounts. → Engine, purchasing. → Purchasing.
        foreach (var (prefix, address) in settings.EffectiveOwnerServices())
        {
            builder.Services.AddGrpcClient<DocumentOwner.DocumentOwnerClient>(prefix, c => c.Address = Uri.TryCreate(address, UriKind.Absolute, out var uri)
                ? uri
                : throw new InvalidOperationException($"Documents: the owner service address of '{prefix}' must be configured."));
        }


        builder.Services.AddScoped<IDocumentRepository, DocumentRepository>();
        builder.Services.AddSingleton<FileSystemFileStore>();
        builder.Services.AddSingleton<IFileStore>(sp => sp.GetRequiredService<FileSystemFileStore>());
        if (settings.Scanner == "Development")
        {
            builder.Services.AddSingleton<IFileScanner, DevelopmentFileScanner>();
        }
        else
        {
            builder.Services.AddSingleton<IFileScanner, ClamAvFileScanner>();
        }

        builder.Services.AddScoped<IDocumentOwner, GrpcDocumentOwner>();
        builder.Services.AddScoped<IDocumentSettings, DocumentSettings>();
        builder.Services.AddScoped<DocumentService>();
        builder.Services.AddSingleton<IThumbnailMaker, SkiaThumbnailMaker>();
        builder.Services.AddScoped<ThumbnailService>();
        builder.Services.AddScoped<ScanProcessor>();
        builder.Services.AddHostedService<ScanWorker>();
        builder.Services.AddHostedService<OrphanSweepWorker>();
        return builder;
    }
}
