using Microsoft.Extensions.Logging;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Chart;

/// <summary>A template file (ChartOfAccounts.md §1.5): data, never code. <c>AccountingStandard</c> defaults to IFRS when absent.</summary>
public sealed record ChartTemplateFile(string Code, int Version, string Name, string? Description, IReadOnlyList<ChartTemplateFileLine> Lines, string? AccountingStandard = null)
{
    public string Standard => AccountingStandard ?? AccountingStandards.Ifrs;
}

/// <summary>One line of a template file. Groups: <c>Type</c> for roots, <c>Parent</c> for children. Accounts: <c>Parent</c> (a group) and the account attributes.</summary>
public sealed record ChartTemplateFileLine(
    string Kind,
    string Code,
    string Name,
    string? Parent = null,
    string? Type = null,
    string? Classification = null,
    string? CashFlow = null,
    string? Control = null,
    bool? Contra = null,
    bool? PostingAllowed = null);

/// <summary>Checks a template file with the same rules as manual entry; an invalid file is never applied (ChartOfAccounts.md §1.5).</summary>
public static class ChartTemplateValidator
{
    /// <summary>Deepest nesting a template may use (the highest value of <c>accounts.coa.max-depth</c>).</summary>
    public const int MaxDepth = 10;

    public static IReadOnlyList<string> Validate(ChartTemplateFile file, IReadOnlyList<StatementClassification> classifications)
    {
        ArgumentNullException.ThrowIfNull(file);
        var errors = new List<string>();
        if (!ChartCodes.IsValid(file.Code) || file.Version < 1 || string.IsNullOrWhiteSpace(file.Name) || file.Lines is not { Count: > 0 })
        {
            return ["code, version (>= 1), name and at least one line are required"];
        }

        if (!AccountingStandards.IsValid(file.Standard))
        {
            return [$"accountingStandard must be one of {string.Join(", ", AccountingStandards.All)}"];
        }

        var groups = new Dictionary<string, (string Type, int Depth)>(StringComparer.OrdinalIgnoreCase);
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (line, index) in file.Lines.Select((l, i) => (l, i + 1)))
        {
            var error = CheckLine(line, groups, codes, classifications);
            if (error is not null)
            {
                errors.Add($"line {index} ({line.Code}): {error}");
            }
        }

        return errors;
    }

    private static string? CheckLine(ChartTemplateFileLine line, Dictionary<string, (string Type, int Depth)> groups, HashSet<string> codes, IReadOnlyList<StatementClassification> classifications)
    {
        if (!ChartCodes.IsValid(line.Code) || string.IsNullOrWhiteSpace(line.Name) || line.Name.Length > AccountGroup.NameMaxLength)
        {
            return "invalid code or name";
        }

        if (!codes.Add(line.Code))
        {
            return "duplicate code";
        }

        return line.Kind switch
        {
            TemplateLineKinds.Group => CheckGroup(line, groups),
            TemplateLineKinds.Account => CheckAccount(line, groups, classifications),
            _ => "kind must be Group or Account",
        };
    }

    private static string? CheckGroup(ChartTemplateFileLine line, Dictionary<string, (string Type, int Depth)> groups)
    {
        if (line.Parent is null)
        {
            if (!AccountTypeCodes.All.Contains(line.Type))
            {
                return "a root group needs a valid type";
            }

            groups[line.Code] = (line.Type!, 1);
            return null;
        }

        if (!groups.TryGetValue(line.Parent, out var parent))
        {
            return "parent group must appear earlier";
        }

        groups[line.Code] = (parent.Type, parent.Depth + 1);
        return parent.Depth + 1 > MaxDepth ? "nested too deep" : null;
    }

    private static string? CheckAccount(ChartTemplateFileLine line, Dictionary<string, (string Type, int Depth)> groups, IReadOnlyList<StatementClassification> classifications)
    {
        if (line.Parent is null || !groups.TryGetValue(line.Parent, out var group))
        {
            return "an account needs a parent group that appears earlier";
        }

        if (classifications.FirstOrDefault(c => c.Code == line.Classification) is not { } classification || classification.AccountTypeCode != group.Type)
        {
            return "classification missing or of another type";
        }

        var cashFlow = line.CashFlow ?? CashFlowCategories.DefaultFor(group.Type);
        if (!CashFlowCategories.All.Contains(cashFlow) || (line.Control is not null && !ControlKinds.All.Contains(line.Control)))
        {
            return "invalid cash-flow category or control kind";
        }

        return ControlKinds.RequiresCashCategory(line.Control) && cashFlow != CashFlowCategories.Cash ? "cash and bank accounts need cash-flow category Cash" : null;
    }

    /// <summary>The template entity of a valid file.</summary>
    public static ChartTemplate ToTemplate(ChartTemplateFile file, DateTimeOffset loadedAt)
    {
        ArgumentNullException.ThrowIfNull(file);
        var groupTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<ChartTemplateLine>();
        foreach (var (line, index) in file.Lines.Select((l, i) => (l, i + 1)))
        {
            if (line.Kind == TemplateLineKinds.Group)
            {
                groupTypes[line.Code] = line.Parent is null ? line.Type! : groupTypes[line.Parent];
                lines.Add(new ChartTemplateLine(index, line.Kind, line.Parent, line.Parent is null ? line.Type : null, line.Code, line.Name, null));
                continue;
            }

            var cashFlow = line.CashFlow ?? CashFlowCategories.DefaultFor(groupTypes[line.Parent!]);
            var details = new LedgerAccountDetails(line.Code, line.Name, null, line.Contra ?? false, line.Classification!, cashFlow, line.PostingAllowed ?? true, line.Control, index);
            lines.Add(new ChartTemplateLine(index, line.Kind, line.Parent, null, line.Code, line.Name, details));
        }

        return ChartTemplate.Create(file.Code, file.Version, file.Name, file.Description, file.Standard, lines, loadedAt);
    }
}

/// <summary>
/// Stores a template file loaded at start-up: an unchanged code + version is skipped; a new version is added and older
/// versions are retired; an invalid file is logged and skipped (ChartOfAccounts.md §1.5 step 1).
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed partial class ChartTemplateRegistrar(IChartRepository repository, IUnitOfWork unitOfWork, TimeProvider timeProvider, ILogger<ChartTemplateRegistrar> logger)
{
    public async Task<bool> RegisterAsync(ChartTemplateFile file, string source, CancellationToken cancellationToken)
    {
        var errors = ChartTemplateValidator.Validate(file, await repository.ListClassificationsAsync(cancellationToken));
        if (errors.Count > 0)
        {
            LogInvalid(logger, source, string.Join("; ", errors.Take(10)));
            return false;
        }

        var versions = await repository.ListTemplateVersionsAsync(file.Code, cancellationToken);
        if (versions.Any(v => v.Version == file.Version))
        {
            return false;
        }

        foreach (var older in versions.Where(v => v.Active))
        {
            older.Retire();
        }

        repository.Add(ChartTemplateValidator.ToTemplate(file, timeProvider.GetUtcNow()));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        LogLoaded(logger, file.Code, file.Version, file.Lines.Count, source);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Chart of Accounts template file {Source} is invalid and was skipped: {Errors}.")]
    private static partial void LogInvalid(ILogger logger, string source, string errors);

    [LoggerMessage(Level = LogLevel.Information, Message = "Chart of Accounts template {Code} version {Version} loaded ({Count} lines) from {Source}.")]
    private static partial void LogLoaded(ILogger logger, string code, int version, int count, string source);
}

public sealed record ListChartTemplates;

/// <summary>Applies a template to the active company (only while it has no groups and no accounts).</summary>
public sealed record ApplyChartTemplate(string TemplateCode);

public static class ListChartTemplatesHandler
{
    public static async Task<IReadOnlyList<ChartTemplateDto>> Handle(ListChartTemplates query, IChartRepository repository, CancellationToken cancellationToken) =>
        (await repository.ListTemplatesAsync(cancellationToken)).Where(t => t.Active).OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => new ChartTemplateDto(t.Code, t.Version, t.Name, t.Description,
                t.Lines.Count(l => l.Kind == TemplateLineKinds.Group), t.Lines.Count(l => l.Kind == TemplateLineKinds.Account), t.AccountingStandard))
            .ToList();
}

public static class ApplyChartTemplateHandler
{
    public static async Task<ApplyChartTemplateResultDto> Handle(
        ApplyChartTemplate command, FinancialEntityGuard guard, ChartRules rules, IChartRepository repository, ChartProfileRecorder profiles,
        IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var currency = LedgerAccountEvents.BaseCurrency(company);
        var template = await repository.GetActiveTemplateAsync(command.TemplateCode ?? string.Empty, cancellationToken)
            ?? throw new NotFoundException("Chart of Accounts template", command.TemplateCode ?? string.Empty);
        await using (await repository.LockChartAsync(company.Id, cancellationToken))
        {
            if (await repository.HasAnyNodeAsync(company.Id, cancellationToken))
            {
                throw new ConflictException(ChartErrors.NotEmpty, "The standard template can only be applied while the company has no account groups and no accounts.");
            }

            var (groups, accounts) = await TemplateNodes.BuildAsync(template, company.Id, currency, rules, cancellationToken);
            foreach (var group in groups)
            {
                repository.Add(group);
                await publisher.PublishAsync(AccountGroupEvents.Changed(group, AccountGroupChanges.Created));
            }

            foreach (var account in accounts)
            {
                repository.Add(account);
                await publisher.PublishAsync(LedgerAccountEvents.Created(account));
            }

            await audit.RecordAsync(TemplateNodes.Audit(template, company.Id, groups.Count, accounts.Count), cancellationToken);
            await profiles.RecordAsync(company.Id, template.AccountingStandard, ChartProfileSources.Template, template, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new ApplyChartTemplateResultDto(template.Code, template.Version, groups.Count, accounts.Count, template.AccountingStandard);
        }
    }
}

/// <summary>Turns template lines into groups and accounts of a company (file order: parents first).</summary>
public static class TemplateNodes
{
    public static async Task<(List<AccountGroup> Groups, List<LedgerAccount> Accounts)> BuildAsync(ChartTemplate template, Guid organizationId, string currency, ChartRules rules, CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, AccountGroup>(StringComparer.OrdinalIgnoreCase);
        var accounts = new List<LedgerAccount>();
        foreach (var line in template.Lines.OrderBy(l => l.LineNo))
        {
            if (line.Kind == TemplateLineKinds.Group)
            {
                groups[line.Code] = line.ParentCode is null
                    ? AccountGroup.CreateRoot(organizationId, line.AccountTypeCode!, line.Code, line.Name, line.LineNo)
                    : AccountGroup.CreateChild(groups[line.ParentCode], line.Code, line.Name, line.LineNo);
                continue;
            }

            var group = groups[line.ParentCode!];
            accounts.Add(LedgerAccount.Create(group, await rules.TypeAsync(group.AccountTypeCode, cancellationToken), line.ToAccountDetails(), currency));
        }

        var deepest = groups.Values.Select(g => g.Depth).DefaultIfEmpty(1).Max();
        await rules.EnsureDepthAsync(organizationId, deepest, cancellationToken);
        return (groups.Values.ToList(), accounts);
    }

    public static AuditEntry Audit(ChartTemplate template, Guid organizationId, int groupCount, int accountCount) => new()
    {
        Category = AuditCategories.MasterData,
        Action = "accounts.coa.template-applied",
        Summary = $"Chart of Accounts template {template.Code} v{template.Version} applied ({groupCount} groups, {accountCount} accounts).",
        EntityType = "ChartOfAccounts",
        EntityId = organizationId.ToString(),
        NewValues = new Dictionary<string, object?>
        {
            ["templateCode"] = template.Code,
            ["templateVersion"] = template.Version,
            ["accountingStandard"] = template.AccountingStandard,
            ["groupCount"] = groupCount,
            ["accountCount"] = accountCount,
        },
    };
}
