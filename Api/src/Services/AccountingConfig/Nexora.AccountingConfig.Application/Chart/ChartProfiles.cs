using FluentValidation;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>An accounting standard offered on the empty-chart screen.</summary>
public sealed record AccountingStandardDto(string Code, string Name);

/// <summary>
/// The company's accounting standard (null fields while none is recorded), the global default that pre-selects the
/// empty-chart screen, whether the chart is still empty and the standards on offer.
/// </summary>
public sealed record ChartProfileDto(
    Guid OrganizationId,
    string? AccountingStandard,
    string? AccountingStandardName,
    string? Source,
    string? TemplateCode,
    int? TemplateVersion,
    DateTimeOffset? RecordedAt,
    string? RecordedByName,
    uint? RowVersion,
    string DefaultStandard,
    bool ChartIsEmpty,
    IReadOnlyList<AccountingStandardDto> Standards);

public sealed record GetChartProfile;

/// <summary>Starts an empty chart from scratch with the chosen standard (no groups are created).</summary>
public sealed record StartChartManually(string? AccountingStandard);

/// <summary>Records the standard of a company whose chart was built before standards were recorded (only while unset).</summary>
public sealed record DeclareChartStandard(string? AccountingStandard);

public sealed class StartChartManuallyValidator : AbstractValidator<StartChartManually>
{
    public StartChartManuallyValidator() => RuleFor(c => c.AccountingStandard).ValidStandard();
}

public sealed class DeclareChartStandardValidator : AbstractValidator<DeclareChartStandard>
{
    public DeclareChartStandardValidator() => RuleFor(c => c.AccountingStandard).ValidStandard();
}

internal static class AccountingStandardRules
{
    public static IRuleBuilderOptions<T, string?> ValidStandard<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(AccountingStandards.IsValid).WithErrorCode(ChartErrors.StandardInvalid)
            .WithMessage($"Accounting standard must be one of {string.Join(", ", AccountingStandards.All)}.");
}

/// <summary>Records a company's standard and audits it (<c>accounts.coa.standard-recorded</c>); the caller saves.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ChartProfileRecorder(IChartRepository repository, IAuditPublisher audit)
{
    public async Task<CompanyChartProfile> RecordAsync(Guid organizationId, string standard, string source, ChartTemplate? template, CancellationToken cancellationToken)
    {
        var profile = await repository.GetProfileAsync(organizationId, cancellationToken);
        var previous = profile?.AccountingStandard;
        if (profile is null)
        {
            profile = CompanyChartProfile.Record(organizationId, standard, source, template?.Code, template?.Version);
            repository.Add(profile);
        }
        else
        {
            profile.Replace(standard, source, template?.Code, template?.Version);
        }

        await audit.RecordAsync(Entry(profile, previous), cancellationToken);
        return profile;
    }

    private static AuditEntry Entry(CompanyChartProfile profile, string? previous) => new()
    {
        Category = AuditCategories.MasterData,
        Action = "accounts.coa.standard-recorded",
        Summary = $"Accounting standard {profile.AccountingStandard} recorded for the Chart of Accounts ({profile.Source}).",
        EntityType = "ChartOfAccounts",
        EntityId = profile.OrganizationId.ToString(),
        PreviousValues = previous is null ? null : new Dictionary<string, object?> { ["accountingStandard"] = previous },
        NewValues = new Dictionary<string, object?>
        {
            ["accountingStandard"] = profile.AccountingStandard,
            ["source"] = profile.Source,
            ["templateCode"] = profile.TemplateCode,
            ["templateVersion"] = profile.TemplateVersion,
        },
    };
}

/// <summary>Builds <see cref="ChartProfileDto"/> (default standard from the setting, recorder's name from User Administration).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class ChartProfileReader(IChartRepository repository, IChartSettings settings, IUserNameResolver users)
{
    private static readonly IReadOnlyList<AccountingStandardDto> Standards =
        AccountingStandards.All.Select(s => new AccountingStandardDto(s, AccountingStandards.Name(s))).ToList();

    public async Task<ChartProfileDto> ReadAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var profile = await repository.GetProfileAsync(organizationId, cancellationToken);
        var defaultStandard = await settings.DefaultStandardAsync(organizationId, cancellationToken);
        var empty = !await repository.HasAnyNodeAsync(organizationId, cancellationToken);
        if (profile is null)
        {
            return new ChartProfileDto(organizationId, null, null, null, null, null, null, null, null, defaultStandard, empty, Standards);
        }

        var people = await users.ResolveAsync(organizationId, [profile.ModifiedBy ?? profile.CreatedBy], cancellationToken);
        return new ChartProfileDto(organizationId, profile.AccountingStandard, AccountingStandards.Name(profile.AccountingStandard), profile.Source,
            profile.TemplateCode, profile.TemplateVersion, profile.ModifiedAt ?? profile.CreatedAt, people.NameOf(profile.ModifiedBy ?? profile.CreatedBy),
            profile.RowVersion, defaultStandard, empty, Standards);
    }
}

public static class GetChartProfileHandler
{
    public static async Task<ChartProfileDto> Handle(GetChartProfile query, FinancialEntityGuard guard, ChartProfileReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await reader.ReadAsync(company.Id, cancellationToken);
    }
}

public static class StartChartManuallyHandler
{
    public static async Task<ChartProfileDto> Handle(
        StartChartManually command, FinancialEntityGuard guard, IChartRepository repository, ChartProfileRecorder recorder, ChartProfileReader reader,
        IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            if (await repository.HasAnyNodeAsync(company.Id, cancellationToken))
            {
                throw new ConflictException(ChartErrors.NotEmpty, "The accounting standard can be chosen here only while the company has no account groups and no accounts.");
            }

            await recorder.RecordAsync(company.Id, command.AccountingStandard!, ChartProfileSources.Manual, null, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await reader.ReadAsync(company.Id, cancellationToken);
    }
}

public static class DeclareChartStandardHandler
{
    public static async Task<ChartProfileDto> Handle(
        DeclareChartStandard command, FinancialEntityGuard guard, IChartRepository repository, ChartProfileRecorder recorder, ChartProfileReader reader,
        IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            if (await repository.GetProfileAsync(company.Id, cancellationToken) is not null)
            {
                throw new ConflictException(ChartErrors.StandardRecorded, "The accounting standard of this company is already recorded; it can be set here only once while it is not recorded.");
            }

            await recorder.RecordAsync(company.Id, command.AccountingStandard!, ChartProfileSources.Declared, null, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return await reader.ReadAsync(company.Id, cancellationToken);
    }
}
