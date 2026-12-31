using System.Text.Json;
using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Chart;
using Nexora.AccountingConfig.Domain.Events;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>A planned account: the template line, its action and what it resolves to in the company's chart.</summary>
public sealed record PlannedAccount(MappingSetTemplateAccount Line, string Action, string? Problem, LedgerAccount? Existing, AccountGroup? Group);

/// <summary>A planned rule: the template line and its action.</summary>
public sealed record PlannedRule(MappingSetTemplateRule Line, string Action, string? Problem, string? ExistingTarget);

/// <summary>The plan of one apply (OperationalAccountingEvents.md MS-R2 / MS-R3); the same plan serves the preview.</summary>
public sealed record MappingSetPlan(MappingSetTemplate Template, string? CompanyStandard, IReadOnlyList<PlannedAccount> Accounts, IReadOnlyList<PlannedRule> Rules)
{
    public bool HasConflicts => Accounts.Any(a => a.Action == MappingSetActions.Conflict) || Rules.Any(r => r.Action == MappingSetActions.Conflict);

    public MappingSetPlanDto ToDto()
    {
        var accounts = Accounts.Select(a => new MappingSetAccountPlanDto(a.Line.Code, a.Line.Name, a.Line.GroupCode, a.Action, a.Problem, a.Existing?.Id)).ToList();
        var rules = Rules.Select(r => new MappingSetRulePlanDto(r.Line.EventCode, r.Line.Component, r.Line.Side, r.Line.Target, r.Action, r.Problem, r.ExistingTarget)).ToList();
        var conflicts = accounts.Count(a => a.Action == MappingSetActions.Conflict) + rules.Count(r => r.Action == MappingSetActions.Conflict);
        return new MappingSetPlanDto(Template.Code, Template.Version, Template.Name, Template.AccountingStandard, CompanyStandard, conflicts == 0,
            accounts.Count(a => a.Action == MappingSetActions.Create), accounts.Count(a => a.Action == MappingSetActions.Use),
            rules.Count(r => r.Action == MappingSetActions.Add), rules.Count(r => r.Action == MappingSetActions.Keep), conflicts, accounts, rules, MappingSetPlanner.Notes);
    }
}

/// <summary>Builds the plan of a mapping set for a company; writes nothing.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MappingSetPlanner(IMappingSetRepository sets, IChartRepository chart, IEventMappingRepository events)
{
    /// <summary>MS-R9: information shown with every preview.</summary>
    public static IReadOnlyList<string> Notes { get; } =
    [
        "Party control accounts are not created by the set: customers and suppliers must carry their receivable / payable control accounts (role PartyControl).",
        "Bank and cash accounts are not created by the set: each bank / cash account must point at its ledger account (role BankAccount).",
        "Rules the company already has for a slot are kept unchanged; conditional rules are never touched.",
    ];

    public async Task<MappingSetTemplate> TemplateAsync(string code, int? version, CancellationToken cancellationToken) =>
        await sets.GetTemplateAsync(code.Trim(), version, cancellationToken) ?? throw new NotFoundException("Mapping set", version is null ? code : $"{code} v{version}");

    public async Task<MappingSetPlan> PlanAsync(Guid organizationId, MappingSetTemplate template, CancellationToken cancellationToken)
    {
        var standard = await RequireStandardAsync(organizationId, template, cancellationToken);
        var groups = (await chart.ListGroupsAsync(organizationId, cancellationToken)).ToDictionary(g => g.Code, StringComparer.OrdinalIgnoreCase);
        var ledger = (await chart.ListAccountsAsync(organizationId, cancellationToken)).ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);
        var classifications = await chart.ListClassificationsAsync(cancellationToken);
        var accounts = template.Accounts.OrderBy(a => a.LineNo).Select(a => PlanAccount(a, groups, ledger, classifications)).ToList();
        var byCode = accounts.ToDictionary(a => a.Line.Code, StringComparer.OrdinalIgnoreCase);
        var definitions = (await events.ListActiveDefinitionsAsync(cancellationToken)).ToDictionary(d => d.Code, StringComparer.Ordinal);
        var existing = (await events.ListMappingsAsync(organizationId, null, cancellationToken)).Where(r => r.Active && r.Specificity == 0).ToList();
        var codesById = ledger.Values.ToDictionary(a => a.Id, a => a.Code);
        var rules = template.Rules.OrderBy(r => r.LineNo).Select(r => PlanRule(r, definitions, existing, byCode, codesById)).ToList();
        return new MappingSetPlan(template, standard, accounts, rules);
    }

    /// <summary>MS-R1: the company's chart must exist and follow the set's standard.</summary>
    private async Task<string> RequireStandardAsync(Guid organizationId, MappingSetTemplate template, CancellationToken cancellationToken)
    {
        var profile = await chart.GetProfileAsync(organizationId, cancellationToken);
        if (profile is null || !await chart.HasAnyNodeAsync(organizationId, cancellationToken))
        {
            throw new ConflictException(MappingSetErrors.ChartMissing, $"The company has no Chart of Accounts yet. Apply the {template.ChartTemplateCode} chart template first.");
        }

        return profile.AccountingStandard == template.AccountingStandard
            ? profile.AccountingStandard
            : throw new ConflictException(MappingSetErrors.ChartMismatch,
                $"The mapping set {template.Code} is written for the {AccountingStandards.Name(template.AccountingStandard)} chart ({template.ChartTemplateCode}); this company's chart follows {AccountingStandards.Name(profile.AccountingStandard)}.");
    }

    private static PlannedAccount PlanAccount(MappingSetTemplateAccount line, Dictionary<string, AccountGroup> groups, Dictionary<string, LedgerAccount> ledger, IReadOnlyList<StatementClassification> classifications)
    {
        if (groups.ContainsKey(line.Code))
        {
            return new PlannedAccount(line, MappingSetActions.Conflict, "is_group", null, null);
        }

        if (ledger.TryGetValue(line.Code, out var account))
        {
            var problem = !account.Active ? "account_inactive" : !account.IsPostingAllowed ? "not_posting" : account.AccountTypeCode != line.AccountTypeCode ? "account_type_differs" : null;
            return new PlannedAccount(line, problem is null ? MappingSetActions.Use : MappingSetActions.Conflict, problem, account, null);
        }

        if (!groups.TryGetValue(line.GroupCode, out var group))
        {
            return new PlannedAccount(line, MappingSetActions.Conflict, "group_missing", null, null);
        }

        var groupProblem = !group.Active ? "group_inactive"
            : group.AccountTypeCode != line.AccountTypeCode ? "account_type_differs"
            : classifications.Any(c => c.Code == line.StatementClassificationCode && c.AccountTypeCode == line.AccountTypeCode) ? null : "classification_invalid";
        return new PlannedAccount(line, groupProblem is null ? MappingSetActions.Create : MappingSetActions.Conflict, groupProblem, null, group);
    }

    private static PlannedRule PlanRule(MappingSetTemplateRule line, Dictionary<string, AccountingEventDefinition> definitions, List<AccountingEventMapping> existing,
        Dictionary<string, PlannedAccount> accounts, Dictionary<Guid, string> codesById)
    {
        if (CatalogueProblem(line, definitions) is { } problem)
        {
            return new PlannedRule(line, MappingSetActions.Conflict, problem, null);
        }

        if (existing.FirstOrDefault(r => r.EventCode == line.EventCode && r.Component == line.Component && r.Side == line.Side) is { } kept)
        {
            var target = kept.AccountSource == AccountSources.Role ? kept.AccountRole : kept.LedgerAccountId is { } id ? codesById.GetValueOrDefault(id) : null;
            return new PlannedRule(line, MappingSetActions.Keep, null, target);
        }

        return line.AccountSource == AccountSources.Fixed && accounts[line.AccountCode!].Action == MappingSetActions.Conflict
            ? new PlannedRule(line, MappingSetActions.Conflict, "account_conflict", null)
            : new PlannedRule(line, MappingSetActions.Add, null, null);
    }

    /// <summary>The same checks as a manually created rule (event active, component, side, role offered).</summary>
    private static string? CatalogueProblem(MappingSetTemplateRule line, Dictionary<string, AccountingEventDefinition> definitions)
    {
        if (!definitions.TryGetValue(line.EventCode, out var definition))
        {
            return "event_unknown";
        }

        if (definition.Component(line.Component) is not { } component)
        {
            return "component_unknown";
        }

        if (!component.Sides.Contains(line.Side))
        {
            return "side_invalid";
        }

        return line.AccountSource == AccountSources.Role && !definition.AccountRoles.Contains(line.AccountRole ?? string.Empty) ? "role_invalid" : null;
    }
}

public static class ListMappingSetsHandler
{
    public static async Task<MappingSetsDto> Handle(ListMappingSets query, FinancialEntityGuard guard, IMappingSetRepository sets, IChartRepository chart, IUserNameResolver users, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var templates = (await sets.ListTemplatesAsync(cancellationToken)).OrderBy(t => t.Code, StringComparer.OrdinalIgnoreCase).ThenByDescending(t => t.Version)
            .Select(t => new MappingSetTemplateDto(t.Code, t.Version, t.Name, t.Description, t.AccountingStandard, t.ChartTemplateCode,
                t.Accounts.Count, t.Accounts.Count(a => a.IsNew), t.Rules.Count, t.Rules.Select(r => r.EventCode).Distinct().Count())).ToList();
        var applications = (await sets.ListApplicationsAsync(company.Id, cancellationToken)).OrderByDescending(a => a.CreatedAt).ToList();
        var names = await users.ResolveAsync(company.Id, applications.Select(a => a.CreatedBy), cancellationToken);
        var profile = await chart.GetProfileAsync(company.Id, cancellationToken);
        return new MappingSetsDto(profile?.AccountingStandard, templates, applications.Select(a => new MappingSetApplicationDto(a.Id, a.TemplateCode, a.TemplateVersion,
            a.AccountsCreated, a.AccountsUsed, a.RulesAdded, a.RulesKept, a.CreatedAt, names.NameOf(a.CreatedBy))).ToList());
    }
}

public static class PreviewMappingSetHandler
{
    public static async Task<MappingSetPlanDto> Handle(PreviewMappingSet query, FinancialEntityGuard guard, MappingSetPlanner planner, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var template = await planner.TemplateAsync(query.Code, query.Version, cancellationToken);
        return (await planner.PlanAsync(company.Id, template, cancellationToken)).ToDto();
    }
}

/// <summary>Applies a mapping set atomically (MS-R1..R7): missing accounts, then missing rules, the application record and one audit.</summary>
public static class ApplyMappingSetHandler
{
    public static async Task<ApplyMappingSetResultDto> Handle(
        ApplyMappingSet command, FinancialEntityGuard guard, MappingSetPlanner planner, MappingSetWriter writer, IChartRepository chart, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var currency = LedgerAccountEvents.BaseCurrency(company);
        var template = await planner.TemplateAsync(command.Code, command.Version, cancellationToken);
        await using (await chart.LockChartAsync(company.Id, cancellationToken))
        {
            var plan = await planner.PlanAsync(company.Id, template, cancellationToken);
            if (plan.HasConflicts)
            {
                throw new ConflictException(MappingSetErrors.Conflicts, ConflictMessage(plan));
            }

            var application = await writer.WriteAsync(company.Id, currency, plan, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            return new ApplyMappingSetResultDto(application.Id, plan.ToDto());
        }
    }

    private static string ConflictMessage(MappingSetPlan plan)
    {
        var items = plan.Accounts.Where(a => a.Action == MappingSetActions.Conflict).Select(a => $"account {a.Line.Code}: {a.Problem}")
            .Concat(plan.Rules.Where(r => r.Action == MappingSetActions.Conflict).Select(r => $"rule {r.Line.EventCode} {r.Line.Component} {r.Line.Side}: {r.Problem}")).ToList();
        return $"The mapping set cannot be applied; nothing was changed. Conflicts ({items.Count}): {string.Join("; ", items.Take(20))}{(items.Count > 20 ? "; …" : string.Empty)}";
    }
}

/// <summary>Writes the accounts and rules of a conflict-free plan through the normal domain methods; the caller saves.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MappingSetWriter(ChartRules rules, IChartRepository chart, IEventMappingRepository events, IMappingSetRepository sets, IIntegrationEventPublisher publisher, IAuditPublisher audit)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<MappingSetApplication> WriteAsync(Guid organizationId, string currency, MappingSetPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var accountIds = plan.Accounts.Where(a => a.Existing is not null).ToDictionary(a => a.Line.Code, a => a.Existing!.Id, StringComparer.OrdinalIgnoreCase);
        var created = new List<Guid>();
        foreach (var planned in plan.Accounts.Where(a => a.Action == MappingSetActions.Create))
        {
            var account = await CreateAccountAsync(planned, currency, cancellationToken);
            accountIds[planned.Line.Code] = account.Id;
            created.Add(account.Id);
        }

        var added = new List<Guid>();
        foreach (var planned in plan.Rules.Where(r => r.Action == MappingSetActions.Add))
        {
            added.Add(await AddRuleAsync(organizationId, planned.Line, accountIds, cancellationToken));
        }

        var summary = JsonSerializer.Serialize(new { accounts = created, rules = added }, Json);
        var dto = plan.ToDto();
        var application = MappingSetApplication.Record(organizationId, plan.Template, created.Count, dto.AccountsUsed, added.Count, dto.RulesKept, summary);
        sets.Add(application);
        await audit.RecordAsync(Audit(application), cancellationToken);
        return application;
    }

    private async Task<LedgerAccount> CreateAccountAsync(PlannedAccount planned, string currency, CancellationToken cancellationToken)
    {
        var type = await rules.TypeAsync(planned.Group!.AccountTypeCode, cancellationToken);
        var line = planned.Line;
        var details = await rules.CheckAccountDetailsAsync(type, new LedgerAccountDetails(line.Code, line.Name, null, false, line.StatementClassificationCode ?? string.Empty,
            CashFlowCategories.DefaultFor(type.Code), true, null, line.LineNo), cancellationToken);
        var account = LedgerAccount.Create(planned.Group, type, details, currency);
        chart.Add(account);
        await publisher.PublishAsync(LedgerAccountEvents.Created(account));
        await audit.RecordAsync(ChartAudit.Entry("accounts.coa.account-created", $"Ledger account {account.Code} created by the mapping set.", "LedgerAccount", account.Id, null, ChartAudit.Snapshot(account)), cancellationToken);
        return account;
    }

    private async Task<Guid> AddRuleAsync(Guid organizationId, MappingSetTemplateRule line, Dictionary<string, Guid> accountIds, CancellationToken cancellationToken)
    {
        var fixedAccount = line.AccountSource == AccountSources.Fixed ? accountIds[line.AccountCode!] : (Guid?)null;
        var rule = AccountingEventMapping.Create(organizationId, new MappingRuleDetails(line.EventCode, line.Component, line.Side, line.AccountSource, fixedAccount, line.AccountRole, null, null, null));
        events.Add(rule);
        await publisher.PublishAsync(EventMappingRules.Changed(rule, "Created"));
        return rule.Id;
    }

    private static AuditEntry Audit(MappingSetApplication application) => new()
    {
        Category = AuditCategories.MasterData,
        Action = "accounts.mapping-set.applied",
        Summary = $"Mapping set {application.TemplateCode} v{application.TemplateVersion} applied ({application.AccountsCreated} accounts created, {application.RulesAdded} rules added, {application.RulesKept} kept).",
        EntityType = "MappingSetApplication",
        EntityId = application.Id.ToString(),
        NewValues = new Dictionary<string, object?>
        {
            ["templateCode"] = application.TemplateCode,
            ["templateVersion"] = application.TemplateVersion,
            ["accountsCreated"] = application.AccountsCreated,
            ["accountsUsed"] = application.AccountsUsed,
            ["rulesAdded"] = application.RulesAdded,
            ["rulesKept"] = application.RulesKept,
        },
    };
}
