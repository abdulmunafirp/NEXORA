using Nexora.AccountingConfig.Application.Chart;
using Nexora.AccountingConfig.Application.Organizations;
using Nexora.AccountingConfig.Domain.Events;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>Checks, DTOs and audit of mapping rules (AccountingEventMapping.md §1.2).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class EventMappingRules(IEventMappingRepository repository, IChartRepository chart, AccountingOrganizationResolver organizations)
{
    public IEventMappingRepository Repository => repository;

    /// <summary>Event, component, side, role, fixed account (active, posting allowed) and branch (in the company) must be valid.</summary>
    public async Task EnsureValidAsync(Guid organizationId, MappingRuleDetails rule, CancellationToken cancellationToken)
    {
        var definition = await repository.GetActiveDefinitionAsync(rule.EventCode, cancellationToken)
            ?? throw ChartErrors.Invalid(MappingErrors.EventUnknown, "eventCode", $"'{rule.EventCode}' is not an accounting event of the catalogue.");
        var component = definition.Component(rule.Component)
            ?? throw ChartErrors.Invalid(MappingErrors.ComponentUnknown, "component", $"{definition.Code} has no component '{rule.Component}'.");
        if (!component.Sides.Contains(rule.Side))
        {
            throw ChartErrors.Invalid(MappingErrors.SideInvalid, "side", $"{component.Code} is mapped on {string.Join(" / ", component.Sides)} only.");
        }

        if (rule.AccountSource == AccountSources.Role && !definition.AccountRoles.Contains(rule.AccountRole ?? string.Empty))
        {
            throw ChartErrors.Invalid(MappingErrors.RoleInvalid, "accountRole", $"{definition.Code} offers the roles {string.Join(", ", definition.AccountRoles)}.");
        }

        await EnsureAccountAsync(organizationId, rule, cancellationToken);
        await EnsureBranchAsync(organizationId, rule.BranchId, cancellationToken);
    }

    private async Task EnsureAccountAsync(Guid organizationId, MappingRuleDetails rule, CancellationToken cancellationToken)
    {
        if (rule.AccountSource != AccountSources.Fixed)
        {
            return;
        }

        var account = (await chart.GetAccountsAsync(organizationId, [rule.LedgerAccountId!.Value], cancellationToken)).FirstOrDefault();
        if (account is not { Active: true, IsPostingAllowed: true })
        {
            throw ChartErrors.Invalid(MappingErrors.AccountInvalid, "ledgerAccountId", "The ledger account must be an active account that allows postings.");
        }
    }

    /// <summary>The branch must be the company or a unit below it (walks the organisation projection upwards).</summary>
    private async Task EnsureBranchAsync(Guid organizationId, Guid? branchId, CancellationToken cancellationToken)
    {
        var current = branchId;
        for (var hops = 0; current is { } id && hops < 20; hops++)
        {
            if (id == organizationId)
            {
                return;
            }

            current = (await organizations.FindAsync(id, cancellationToken))?.ParentId;
        }

        if (branchId is not null)
        {
            throw ChartErrors.Invalid(MappingErrors.BranchInvalid, "branchId", "The branch must belong to this company.");
        }
    }

    /// <summary>Another active rule for the same slot: same target → 409 duplicate, other target → 409 ambiguous (P2B-Q8 ties are refused).</summary>
    public async Task EnsureNoConflictAsync(AccountingEventMapping candidate, CancellationToken cancellationToken)
    {
        var others = (await repository.ListMappingsAsync(candidate.OrganizationId, candidate.EventCode, cancellationToken)).Where(r => r.Active && r.Id != candidate.Id);
        if (others.FirstOrDefault(candidate.SameSlot) is { } other)
        {
            throw other.SameTarget(candidate)
                ? new ConflictException(MappingErrors.Duplicate, "An active rule with the same event, component, side, conditions and account already exists.")
                : new ConflictException(MappingErrors.Ambiguous, $"An active rule with the same event, component, side and conditions (specificity {candidate.Specificity}) maps to another account; both would match. Change the conditions or deactivate the other rule.");
        }
    }

    public async Task<IReadOnlyList<MappingRuleDto>> ToDtosAsync(Guid organizationId, IReadOnlyList<AccountingEventMapping> rules, CancellationToken cancellationToken)
    {
        var accounts = (await chart.GetAccountsAsync(organizationId, rules.Where(r => r.LedgerAccountId is not null).Select(r => r.LedgerAccountId!.Value).Distinct().ToList(), cancellationToken)).ToDictionary(a => a.Id);
        var branches = new Dictionary<Guid, string?>();
        foreach (var id in rules.Where(r => r.BranchId is not null).Select(r => r.BranchId!.Value).Distinct())
        {
            branches[id] = (await organizations.FindAsync(id, cancellationToken))?.Code;
        }

        return rules.Select(r => new MappingRuleDto(r.Id, r.EventCode, r.Component, r.Side, r.AccountSource, r.LedgerAccountId,
            r.LedgerAccountId is { } a ? accounts.GetValueOrDefault(a)?.Code : null, r.LedgerAccountId is { } b ? accounts.GetValueOrDefault(b)?.Name : null,
            r.AccountRole, r.BranchId, r.BranchId is { } c ? branches.GetValueOrDefault(c) : null, r.PartyCategory, r.PaymentMethod, r.Specificity, r.Active, r.RowVersion, r.ItemCategory)).ToList();
    }

    public static Dictionary<string, object?> Snapshot(AccountingEventMapping r) => new()
    {
        ["eventCode"] = r.EventCode, ["component"] = r.Component, ["side"] = r.Side, ["accountSource"] = r.AccountSource, ["ledgerAccountId"] = r.LedgerAccountId,
        ["accountRole"] = r.AccountRole, ["branchId"] = r.BranchId, ["partyCategory"] = r.PartyCategory, ["paymentMethod"] = r.PaymentMethod, ["itemCategory"] = r.ItemCategory, ["active"] = r.Active,
    };

    public static AccountingMappingChangedV1 Changed(AccountingEventMapping r, string change) =>
        new(r.Id, r.EventCode, r.Component, r.Side, change) { OrganizationId = r.OrganizationId };
}

public static class CreateEventMappingHandler
{
    public static async Task<MappingRuleDto> Handle(
        CreateEventMapping command, FinancialEntityGuard guard, EventMappingRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var details = command.Rule.ToDetails();
        await rules.EnsureValidAsync(company.Id, details, cancellationToken);
        var rule = AccountingEventMapping.Create(company.Id, details);
        await rules.EnsureNoConflictAsync(rule, cancellationToken);
        rules.Repository.Add(rule);
        await publisher.PublishAsync(EventMappingRules.Changed(rule, "Created"));
        await audit.RecordAsync(ChartAudit.Entry("accounts.event-mapping.created", $"Mapping rule {rule.EventCode} {rule.Component} {rule.Side} created.", "AccountingEventMapping", rule.Id, null, EventMappingRules.Snapshot(rule)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await rules.ToDtosAsync(company.Id, [rule], cancellationToken))[0];
    }
}

public static class UpdateEventMappingHandler
{
    public static async Task<MappingRuleDto> Handle(
        UpdateEventMapping command, FinancialEntityGuard guard, EventMappingRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var rule = await rules.Repository.GetMappingAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Mapping rule", command.Id);
        EventMappingSteps.ExpectVersion(rules.Repository, rule, command.RowVersion);
        var details = command.Rule.ToDetails();
        await rules.EnsureValidAsync(company.Id, details, cancellationToken);
        var before = EventMappingRules.Snapshot(rule);
        rule.Apply(details);
        if (rule.Active)
        {
            await rules.EnsureNoConflictAsync(rule, cancellationToken);
        }

        var (previous, current) = AuditChanges.Diff(before, EventMappingRules.Snapshot(rule));
        if (current is { Count: > 0 })
        {
            await publisher.PublishAsync(EventMappingRules.Changed(rule, "Updated"));
            await audit.RecordAsync(ChartAudit.Entry("accounts.event-mapping.updated", $"Mapping rule {rule.EventCode} {rule.Component} {rule.Side} updated.", "AccountingEventMapping", rule.Id, previous, current), cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return (await rules.ToDtosAsync(company.Id, [rule], cancellationToken))[0];
    }
}

public static class SetEventMappingStatusHandler
{
    public static async Task<MappingRuleDto> Handle(
        SetEventMappingStatus command, FinancialEntityGuard guard, EventMappingRules rules, IIntegrationEventPublisher publisher, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var rule = await rules.Repository.GetMappingAsync(company.Id, command.Id, cancellationToken) ?? throw new NotFoundException("Mapping rule", command.Id);
        EventMappingSteps.ExpectVersion(rules.Repository, rule, command.RowVersion);
        if (rule.Active == command.Active)
        {
            return (await rules.ToDtosAsync(company.Id, [rule], cancellationToken))[0];
        }

        if (command.Active)
        {
            await rules.EnsureNoConflictAsync(rule, cancellationToken);
        }

        rule.SetActive(command.Active);
        await publisher.PublishAsync(EventMappingRules.Changed(rule, command.Active ? "Reactivated" : "Deactivated"));
        await audit.RecordAsync(ChartAudit.Entry("accounts.event-mapping.status-changed", $"Mapping rule {rule.EventCode} {rule.Component} {rule.Side} {(command.Active ? "reactivated" : "deactivated")}.",
            "AccountingEventMapping", rule.Id, new Dictionary<string, object?> { ["active"] = !command.Active }, new Dictionary<string, object?> { ["active"] = command.Active }), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await rules.ToDtosAsync(company.Id, [rule], cancellationToken))[0];
    }
}

/// <summary>Shared step of the mapping handlers.</summary>
public static class EventMappingSteps
{
    public static void ExpectVersion(IEventMappingRepository repository, AccountingEventMapping rule, uint rowVersion)
    {
        if (rule.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The mapping rule was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(rule, rowVersion);
    }
}

/// <summary>The catalogue with the caller company's completeness per event.</summary>
public static class ListEventDefinitionsHandler
{
    public static async Task<IReadOnlyList<EventDefinitionDto>> Handle(ListEventDefinitions query, FinancialEntityGuard guard, IEventMappingRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var rules = await repository.ListMappingsAsync(company.Id, null, cancellationToken);
        return (await repository.ListActiveDefinitionsAsync(cancellationToken)).OrderBy(d => d.Code).Select(d =>
        {
            var gaps = EventResolver.Gaps(d, rules.Where(r => r.EventCode == d.Code).ToList());
            return new EventDefinitionDto(d.Code, d.Version, d.Name, d.SourceModule, d.Description, d.Components.Select(c => new EventComponentDto(c.Code, c.Name, c.Required, c.Sides)).ToList(),
                d.Dimensions, d.AccountRoles, d.PostingPolicy, gaps.Count == 0, gaps);
        }).ToList();
    }
}

public static class ListEventMappingsHandler
{
    public static async Task<IReadOnlyList<MappingRuleDto>> Handle(ListEventMappings query, FinancialEntityGuard guard, EventMappingRules rules, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var list = (await rules.Repository.ListMappingsAsync(company.Id, query.EventCode, cancellationToken))
            .OrderBy(r => r.EventCode).ThenBy(r => r.Component).ThenBy(r => r.Side).ThenByDescending(r => r.Specificity).ToList();
        return await rules.ToDtosAsync(company.Id, list, cancellationToken);
    }
}

/// <summary>Resolution for the Engine (gRPC); the organisation comes from the request.</summary>
public static class ResolveMappingHandler
{
    public static async Task<ResolutionResult> Handle(ResolveMapping query, ICurrentUser currentUser, EventResolver resolver, CancellationToken cancellationToken)
    {
        LookupScope.EnsureCallerOrganization(currentUser, query.OrganizationId);
        return await resolver.ResolveAsync(query.OrganizationId, query.EventCode, query.Amounts, query.Dimensions, cancellationToken);
    }
}

/// <summary>Simulates a sample payload in the caller's company: the lines that would be posted and the problems; nothing is written.</summary>
public static class SimulateEventHandler
{
    public static async Task<ResolutionResult> Handle(SimulateEvent query, FinancialEntityGuard guard, EventResolver resolver, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var amounts = EventResolver.Uncategorised(query.Components ?? new Dictionary<string, decimal>())
            .Concat((query.Lines ?? []).Select(l => new EventAmountLine(l.Component, l.Amount, l.ItemCategory))).ToList();
        return await resolver.ResolveAsync(company.Id, query.EventCode, amounts, new EventDimensions(query.BranchId, query.PartyCategory, query.PaymentMethod), cancellationToken);
    }
}

/// <summary>An account the mapping form offers.</summary>
public sealed record MappingAccountOption(Guid Id, string Code, string Name, string AccountTypeCode, string? ControlKind);

public sealed record ListMappingAccountOptions;

/// <summary>Active posting accounts of the caller's company for fixed mapping targets (under <c>accounts.event.view</c>).</summary>
public static class ListMappingAccountOptionsHandler
{
    public static async Task<IReadOnlyList<MappingAccountOption>> Handle(ListMappingAccountOptions query, FinancialEntityGuard guard, IChartRepository chart, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return (await chart.ListAccountsAsync(company.Id, cancellationToken)).Where(a => a.Active && a.IsPostingAllowed).OrderBy(a => a.Code, StringComparer.OrdinalIgnoreCase)
            .Select(a => new MappingAccountOption(a.Id, a.Code, a.Name, a.AccountTypeCode, a.ControlKind)).ToList();
    }
}
