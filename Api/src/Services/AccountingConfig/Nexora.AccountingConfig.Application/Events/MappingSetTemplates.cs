using Microsoft.Extensions.Logging;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Events;
using Nexora.BuildingBlocks.Application.Abstractions;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>Error codes of mapping sets (OperationalAccountingEvents.md §2.4).</summary>
public static class MappingSetErrors
{
    public const string ChartMismatch = "mapping_set.chart_mismatch";
    public const string ChartMissing = "mapping_set.chart_missing";
    public const string Conflicts = "mapping_set.conflicts";
}

/// <summary>A mapping-set file (data, never code): accounts by code and company-wide rules.</summary>
public sealed record MappingSetFile(
    string Code,
    int Version,
    string Name,
    string? Description,
    string AccountingStandard,
    string ChartTemplate,
    IReadOnlyList<MappingSetFileAccount> Accounts,
    IReadOnlyList<MappingSetFileRule> Rules);

/// <summary>An account of the file: <c>New</c> = not in the chart standard (created by the apply).</summary>
public sealed record MappingSetFileAccount(string Code, string Name, string Group, string Type, string Classification, bool New = false);

/// <summary>A rule of the file: <c>Account</c> (a code of the file) or <c>Role</c>.</summary>
public sealed record MappingSetFileRule(string Event, string Component, string Side, string? Account = null, string? Role = null);

/// <summary>Structural checks of a file at load time; event, component and side are checked against the catalogue at preview / apply.</summary>
public static class MappingSetFileValidator
{
    private static readonly string[] Roles = [AccountRoles.PartyControl, AccountRoles.BankAccount];

    public static IReadOnlyList<string> Validate(MappingSetFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (string.IsNullOrWhiteSpace(file.Code) || file.Code.Length > MappingSetTemplate.CodeMaxLength || file.Version < 1 || string.IsNullOrWhiteSpace(file.Name)
            || !AccountingStandards.IsValid(file.AccountingStandard) || string.IsNullOrWhiteSpace(file.ChartTemplate) || file.Accounts is null || file.Rules is not { Count: > 0 })
        {
            return ["code, version (>= 1), name, a valid accountingStandard, chartTemplate, accounts and at least one rule are required"];
        }

        var errors = new List<string>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (account, index) in file.Accounts.Select((a, i) => (a, i + 1)))
        {
            if (!ChartCodes.IsValid(account.Code) || !ChartCodes.IsValid(account.Group) || string.IsNullOrWhiteSpace(account.Name) || account.Name.Length > LedgerAccount.NameMaxLength
                || !AccountTypeCodes.All.Contains(account.Type) || string.IsNullOrWhiteSpace(account.Classification) || !codes.Add(account.Code))
            {
                errors.Add($"account {index} ({account.Code}): code, group, name, type and classification are required and codes are unique");
            }
        }

        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (rule, index) in file.Rules.Select((r, i) => (r, i + 1)))
        {
            if (RuleProblem(rule, codes, slots) is { } problem)
            {
                errors.Add($"rule {index} ({rule.Event} {rule.Component} {rule.Side}): {problem}");
            }
        }

        return errors;
    }

    private static string? RuleProblem(MappingSetFileRule rule, HashSet<string> codes, HashSet<string> slots)
    {
        if (string.IsNullOrWhiteSpace(rule.Event) || string.IsNullOrWhiteSpace(rule.Component) || !MappingSides.All.Contains(rule.Side))
        {
            return "event, component and side Dr / Cr are required";
        }

        if ((rule.Account is null) == (rule.Role is null))
        {
            return "give either account or role";
        }

        if (rule.Account is not null && !codes.Contains(rule.Account))
        {
            return "the account must be listed in accounts";
        }

        if (rule.Role is not null && !Roles.Contains(rule.Role))
        {
            return "role must be PartyControl or BankAccount";
        }

        return slots.Add($"{rule.Event}|{rule.Component}|{rule.Side}") ? null : "duplicate event, component and side";
    }

    /// <summary>The template entity of a valid file.</summary>
    public static MappingSetTemplate ToTemplate(MappingSetFile file, DateTimeOffset loadedAt)
    {
        ArgumentNullException.ThrowIfNull(file);
        var accounts = file.Accounts.Select((a, i) => new MappingSetTemplateAccount(i + 1, ChartCodes.Normalize(a.Code), a.Name.Trim(), ChartCodes.Normalize(a.Group), a.Type, a.Classification, a.New));
        var rules = file.Rules.Select((r, i) => new MappingSetTemplateRule(i + 1, r.Event.Trim(), r.Component.Trim(), r.Side,
            r.Account is null ? AccountSources.Role : AccountSources.Fixed, r.Account is null ? null : ChartCodes.Normalize(r.Account), r.Role));
        return MappingSetTemplate.Create(file.Code.Trim(), file.Version, file.Name.Trim(), file.Description, file.AccountingStandard, file.ChartTemplate.Trim(), accounts, rules, loadedAt);
    }
}

/// <summary>Persistence of mapping-set templates and applications.</summary>
public interface IMappingSetRepository
{
    /// <summary>Every template version, with accounts and rules.</summary>
    Task<IReadOnlyList<MappingSetTemplate>> ListTemplatesAsync(CancellationToken cancellationToken);

    /// <summary>The version of a template code (ignoring case), or its highest version when <paramref name="version"/> is null.</summary>
    Task<MappingSetTemplate?> GetTemplateAsync(string code, int? version, CancellationToken cancellationToken);

    Task<bool> TemplateExistsAsync(string code, int version, CancellationToken cancellationToken);

    void Add(MappingSetTemplate template);

    Task<IReadOnlyList<MappingSetApplication>> ListApplicationsAsync(Guid organizationId, CancellationToken cancellationToken);

    void Add(MappingSetApplication application);
}

/// <summary>Stores a mapping-set file loaded at start-up: an existing code + version is skipped; an invalid file is logged and skipped.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class MappingSetTemplateRegistrar(IMappingSetRepository repository, IUnitOfWork unitOfWork, TimeProvider timeProvider, ILogger<MappingSetTemplateRegistrar> logger)
{
    public async Task<bool> RegisterAsync(MappingSetFile file, string source, CancellationToken cancellationToken)
    {
        var errors = MappingSetFileValidator.Validate(file);
        if (errors.Count > 0)
        {
            LogInvalid(logger, source, string.Join("; ", errors.Take(10)));
            return false;
        }

        if (await repository.TemplateExistsAsync(file.Code.Trim(), file.Version, cancellationToken))
        {
            return false;
        }

        repository.Add(MappingSetFileValidator.ToTemplate(file, timeProvider.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogLoaded(logger, file.Code, file.Version, file.Accounts.Count, file.Rules.Count, source);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Mapping-set file {Source} is invalid and was skipped: {Errors}.")]
    private static partial void LogInvalid(ILogger logger, string source, string errors);

    [LoggerMessage(Level = LogLevel.Information, Message = "Mapping set {Code} version {Version} loaded ({Accounts} accounts, {Rules} rules) from {Source}.")]
    private static partial void LogLoaded(ILogger logger, string code, int version, int accounts, int rules, string source);
}

public sealed record MappingSetTemplateDto(
    string Code, int Version, string Name, string? Description, string AccountingStandard, string ChartTemplateCode,
    int AccountCount, int NewAccountCount, int RuleCount, int EventCount);

public sealed record MappingSetApplicationDto(
    Guid Id, string TemplateCode, int TemplateVersion, int AccountsCreated, int AccountsUsed, int RulesAdded, int RulesKept, DateTimeOffset AppliedAt, string? AppliedBy);

/// <summary>The templates on offer, the company's chart standard and its applications (newest first).</summary>
public sealed record MappingSetsDto(string? CompanyStandard, IReadOnlyList<MappingSetTemplateDto> Templates, IReadOnlyList<MappingSetApplicationDto> Applications);

/// <summary>Plan actions shown on the preview.</summary>
public static class MappingSetActions
{
    public const string Create = "Create";
    public const string Use = "Use";
    public const string Add = "Add";
    public const string Keep = "Keep";
    public const string Conflict = "Conflict";
}

public sealed record MappingSetAccountPlanDto(string Code, string Name, string GroupCode, string Action, string? Problem, Guid? LedgerAccountId);

public sealed record MappingSetRulePlanDto(string EventCode, string Component, string Side, string Target, string Action, string? Problem, string? ExistingTarget);

/// <summary>What an apply does (or did): accounts and rules with their action, conflicts and notes (MS-R8).</summary>
public sealed record MappingSetPlanDto(
    string TemplateCode, int Version, string Name, string AccountingStandard, string? CompanyStandard, bool CanApply,
    int AccountsToCreate, int AccountsUsed, int RulesToAdd, int RulesKept, int Conflicts,
    IReadOnlyList<MappingSetAccountPlanDto> Accounts, IReadOnlyList<MappingSetRulePlanDto> Rules, IReadOnlyList<string> Notes);

public sealed record ApplyMappingSetResultDto(Guid ApplicationId, MappingSetPlanDto Plan);

public sealed record ListMappingSets;

public sealed record PreviewMappingSet(string Code, int? Version);

public sealed record ApplyMappingSet(string Code, int? Version);
