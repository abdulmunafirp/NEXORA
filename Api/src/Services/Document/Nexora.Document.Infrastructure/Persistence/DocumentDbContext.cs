using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Document.Application;
using Nexora.Document.Domain;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Document.Infrastructure.Persistence;

/// <summary>
/// Database of the Document service (<c>nexora_document</c>, schema <c>document</c>; Phase3_Database_Design.md §8).
/// File content is in the file store, never in the database. Access is decided by the owning service, so there is no
/// data-scope filter here.
/// </summary>
public sealed class DocumentDbContext(DbContextOptions<DocumentDbContext> options) : DbContext(options)
{
    public const string Schema = "document";
    public const string WolverineSchema = "wolverine";

    public DbSet<StoredDocument> Documents => Set<StoredDocument>();

    public DbSet<DocumentAccessEntry> AccessLog => Set<DocumentAccessEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DocumentDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

internal sealed class DocumentDbContextDesignTimeFactory : IDesignTimeDbContextFactory<DocumentDbContext>
{
    public DocumentDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DocumentDbContext>();
        options.UseNexoraPostgres("Host=localhost;Database=nexora_document", typeof(DocumentDbContext).Assembly.GetName().Name!);
        return new DocumentDbContext(options.Options);
    }
}

internal sealed class StoredDocumentMapping : IEntityTypeConfiguration<StoredDocument>
{
    public void Configure(EntityTypeBuilder<StoredDocument> builder)
    {
        builder.ToTable("documents", t => t.HasCheckConstraint("ck_documents_scan_status", "scan_status IN ('Pending', 'Clean', 'Infected', 'ScanFailed')"));
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.OwnerType).HasMaxLength(StoredDocument.OwnerTypeMaxLength).IsRequired();
        builder.Property(d => d.FileName).HasMaxLength(StoredDocument.FileNameMaxLength).IsRequired();
        builder.Property(d => d.Extension).HasMaxLength(10).IsRequired();
        builder.Property(d => d.ContentType).HasMaxLength(StoredDocument.ContentTypeMaxLength).IsRequired();
        builder.Property(d => d.Sha256).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(d => d.StorageKey).HasMaxLength(200).IsRequired();
        builder.Property(d => d.ThumbnailKey).HasMaxLength(210);
        builder.Property(d => d.ScanStatus).HasMaxLength(12).IsRequired();
        builder.Property(d => d.UploadedBy).HasMaxLength(100).IsRequired();
        builder.Property(d => d.RemovedBy).HasMaxLength(100);
        builder.Property(d => d.RemovalReason).HasMaxLength(StoredDocument.ReasonMaxLength);
        builder.Ignore(d => d.IsRemoved);
        builder.HasIndex(d => new { d.OwnerType, d.OwnerId, d.RemovedAt }).HasDatabaseName("ix_documents_owner");
        builder.HasIndex(d => d.UploadedAt).HasFilter("scan_status = 'Pending'").HasDatabaseName("ix_documents_pending");
    }
}

internal sealed class DocumentAccessEntryMapping : IEntityTypeConfiguration<DocumentAccessEntry>
{
    public void Configure(EntityTypeBuilder<DocumentAccessEntry> builder)
    {
        builder.ToTable("document_access_log");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.UserId).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Action).HasMaxLength(20).IsRequired();
        builder.HasOne<StoredDocument>().WithMany().HasForeignKey(a => a.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.DocumentId, a.At }).HasDatabaseName("ix_document_access_log_document");
    }
}

public sealed class DocumentRepository(DocumentDbContext context) : IDocumentRepository
{
    public Task<StoredDocument?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        context.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<StoredDocument>> ListActiveAsync(string ownerType, Guid ownerId, CancellationToken cancellationToken) =>
        await context.Documents.AsNoTracking().Where(d => d.OwnerType == ownerType && d.OwnerId == ownerId && d.RemovedAt == null)
            .OrderByDescending(d => d.UploadedAt).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StoredDocument>> ListActiveAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, CancellationToken cancellationToken) =>
        await context.Documents.AsNoTracking().Where(d => d.OwnerType == ownerType && ownerIds.Contains(d.OwnerId) && d.RemovedAt == null)
            .OrderByDescending(d => d.UploadedAt).ToListAsync(cancellationToken);

    public Task<int> CountActiveAsync(string ownerType, Guid ownerId, CancellationToken cancellationToken) =>
        context.Documents.CountAsync(d => d.OwnerType == ownerType && d.OwnerId == ownerId && d.RemovedAt == null && d.ScanStatus != ScanStatuses.Infected, cancellationToken);

    public void Add(StoredDocument document) => context.Documents.Add(document);

    public void Add(DocumentAccessEntry entry) => context.AccessLog.Add(entry);
}
