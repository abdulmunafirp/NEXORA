using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Infrastructure;
using Nexora.BuildingBlocks.Messaging.Idempotency;
using Nexora.Identity.Domain.LoginHistory;
using Nexora.Identity.Domain.Passwords;
using Nexora.Identity.Domain.Sessions;
using Nexora.Identity.Domain.Users;
using Wolverine.EntityFrameworkCore;

namespace Nexora.Identity.Infrastructure.Persistence;

/// <summary>
/// Database of the Identity Service (<c>nexora_identity</c>, schema <c>identity</c>): credentials, sessions, refresh
/// tokens and login history. Sessions live here; there is no separate session store (§1.1).
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public const string Schema = "identity";
    public const string WolverineSchema = "wolverine";

    public DbSet<IdentityUser> Users => Set<IdentityUser>();

    public DbSet<UserCredential> Credentials => Set<UserCredential>();

    public DbSet<PasswordHistoryEntry> PasswordHistory => Set<PasswordHistoryEntry>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<LoginAttempt> LoginAttempts => Set<LoginAttempt>();

    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
        modelBuilder.AddProcessedIntegrationEvents();
        modelBuilder.MapWolverineEnvelopeStorage(WolverineSchema);
    }
}

/// <summary>Used only by <c>dotnet ef</c> to generate migrations. It never connects, so it holds no credentials.</summary>
internal sealed class IdentityDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    private const string DesignTimeConnectionString = "Host=localhost;Database=nexora_identity";

    public IdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseNexoraPostgres(DesignTimeConnectionString, typeof(IdentityDbContext).Assembly.GetName().Name!);
        return new IdentityDbContext(options.Options);
    }
}
