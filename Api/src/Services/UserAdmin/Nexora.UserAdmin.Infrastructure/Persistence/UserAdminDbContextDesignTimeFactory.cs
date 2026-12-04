using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Nexora.BuildingBlocks.Infrastructure;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to generate migrations. It never connects, so it holds no credentials.</summary>
internal sealed class UserAdminDbContextDesignTimeFactory : IDesignTimeDbContextFactory<UserAdminDbContext>
{
    private const string DesignTimeConnectionString = "Host=localhost;Database=nexora_useradmin";

    public UserAdminDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<UserAdminDbContext>();
        options.UseNexoraPostgres(DesignTimeConnectionString, typeof(UserAdminDbContext).Assembly.GetName().Name!);
        return new UserAdminDbContext(options.Options);
    }
}
