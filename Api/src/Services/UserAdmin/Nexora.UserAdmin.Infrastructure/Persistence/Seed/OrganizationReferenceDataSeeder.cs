using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Infrastructure.Persistence;
using Nexora.UserAdmin.Domain.Organizations;

namespace Nexora.UserAdmin.Infrastructure.Persistence.Seed;

/// <summary>
/// Reference data for every environment (OrganizationManagement.md §1.1 step 1, §1.2): the seeded unit types with
/// their parent rules and the ISO 4217 currency list. Idempotent: only missing codes are added; existing rows
/// (possibly edited by administrators) are never changed. Reference data is not audited.
/// </summary>
internal sealed class OrganizationReferenceDataSeeder : IDataSeeder<UserAdminDbContext>
{
    /// <summary>Seeded types: code, name, financial entity, sort order, allowed parent codes (none = root).</summary>
    private static readonly (string Code, string Name, bool Financial, int Order, string[] Parents)[] Types =
    [
        ("ENTERPRISE", "Enterprise", false, 10, []),
        ("LEGAL_ENTITY", "Legal Entity", false, 20, ["ENTERPRISE"]),
        ("COMPANY", "Company", true, 30, ["LEGAL_ENTITY", "ENTERPRISE"]),
        ("BUSINESS_UNIT", "Business Unit", false, 40, ["COMPANY"]),
        ("BRANCH", "Branch", false, 50, ["COMPANY", "BUSINESS_UNIT"]),
        ("DEPARTMENT", "Department", false, 60, ["COMPANY", "BUSINESS_UNIT", "BRANCH"]),
        ("WAREHOUSE", "Warehouse", false, 70, ["COMPANY", "BUSINESS_UNIT", "BRANCH"]),
    ];

    public int Order => 1;

    public async Task SeedAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        await SeedCurrenciesAsync(context, cancellationToken);
        await SeedTypesAsync(context, cancellationToken);
    }

    private static async Task SeedCurrenciesAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        var existing = (await context.Currencies.Select(c => c.Code).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var (code, name, minorUnits) in Iso4217.Currencies.Where(c => !existing.Contains(c.Code)))
        {
            context.Currencies.Add(new Currency(code, name, minorUnits));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedTypesAsync(UserAdminDbContext context, CancellationToken cancellationToken)
    {
        var byCode = await context.OrganizationUnitTypes.ToDictionaryAsync(t => t.Code, t => t.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);
        if (byCode.Count > 0 && !byCode.ContainsKey(Types[0].Code))
        {
            // Administrators replaced the hierarchy (a different root exists): never add a second root.
            return;
        }

        foreach (var (code, name, financial, order, parents) in Types.Where(t => !byCode.ContainsKey(t.Code)))
        {
            var parentIds = parents.Where(byCode.ContainsKey).Select(p => byCode[p]).ToList();
            if (parents.Length > 0 && parentIds.Count == 0)
            {
                continue; // parents were renamed or removed by administrators
            }

            var type = OrganizationUnitType.Create(code, name, financial, order, parentIds);
            context.OrganizationUnitTypes.Add(type);
            byCode[code] = type.Id;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
