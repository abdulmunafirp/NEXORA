using FluentValidation;
using Nexora.AccountingConfig.Domain.Events;

namespace Nexora.AccountingConfig.Application.Events;

/// <summary>Error codes of event definitions and mappings (AccountingEventMapping.md §1.1–§1.3).</summary>
public static class MappingErrors
{
    public const string EventUnknown = "mapping.event_unknown";
    public const string ComponentUnknown = "mapping.component_unknown";
    public const string SideInvalid = "mapping.side_invalid";
    public const string RoleInvalid = "mapping.role_invalid";
    public const string AccountInvalid = "mapping.account_invalid";
    public const string BranchInvalid = "mapping.branch_invalid";
    public const string Duplicate = "mapping.duplicate";
    public const string Ambiguous = "mapping.ambiguous";
    public const string Missing = "mapping.missing";
    public const string Unbalanced = "mapping.unbalanced";
}

/// <summary>Persistence of event definitions and mapping rules.</summary>
public interface IEventMappingRepository
{
    /// <summary>Every version of an event code (to decide whether a loaded file adds a version).</summary>
    Task<IReadOnlyList<AccountingEventDefinition>> ListVersionsAsync(string code, CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingEventDefinition>> ListActiveDefinitionsAsync(CancellationToken cancellationToken);

    Task<AccountingEventDefinition?> GetActiveDefinitionAsync(string code, CancellationToken cancellationToken);

    void Add(AccountingEventDefinition definition);

    Task<IReadOnlyList<AccountingEventMapping>> ListMappingsAsync(Guid organizationId, string? eventCode, CancellationToken cancellationToken);

    Task<AccountingEventMapping?> GetMappingAsync(Guid organizationId, Guid id, CancellationToken cancellationToken);

    void Add(AccountingEventMapping mapping);

    void ExpectVersion(AccountingEventMapping mapping, uint rowVersion);
}

public sealed record EventComponentDto(string Code, string Name, bool Required, IReadOnlyList<string> Sides);

public sealed record EventDefinitionDto(
    string Code, int Version, string Name, string SourceModule, string? Description, IReadOnlyList<EventComponentDto> Components,
    IReadOnlyList<string> Dimensions, IReadOnlyList<string> AccountRoles, string PostingPolicy, bool Complete, IReadOnlyList<string> Gaps);

public sealed record MappingRuleDto(
    Guid Id, string EventCode, string Component, string Side, string AccountSource, Guid? LedgerAccountId, string? AccountCode, string? AccountName,
    string? AccountRole, Guid? BranchId, string? BranchCode, string? PartyCategory, string? PaymentMethod, int Specificity, bool Active, uint RowVersion, string? ItemCategory = null);

/// <summary>A rule in a create or edit request.</summary>
public sealed record MappingRuleInput(
    string EventCode, string Component, string Side, string AccountSource, Guid? LedgerAccountId, string? AccountRole, Guid? BranchId, string? PartyCategory, string? PaymentMethod,
    string? ItemCategory = null)
{
    public MappingRuleDetails ToDetails() => new(EventCode, Component, Side, AccountSource, LedgerAccountId, AccountRole, BranchId, PartyCategory, PaymentMethod, ItemCategory);
}

/// <summary>Event dimensions of a resolution (null = not given).</summary>
public sealed record EventDimensions(Guid? BranchId, string? PartyCategory, string? PaymentMethod);

/// <summary>
/// One amount of an event: a component, optionally for an item category (W2). An event may carry several amounts of the same
/// component with different categories; amounts of the same component and category are added up.
/// </summary>
public sealed record EventAmountLine(string Component, decimal Amount, string? ItemCategory = null);

/// <summary>A resolved line: a component amount (of an item category, if given) on one side, to a fixed account (with its facts) or a role.</summary>
public sealed record ResolvedLine(string Component, string Side, decimal Amount, string AccountSource, Guid? LedgerAccountId, string? AccountRole, Guid RuleId,
    string? AccountCode, string? AccountName, bool AccountActive, bool AccountPostingAllowed, string? ControlKind, string? ItemCategory = null);

/// <summary>A component side (of an item category, if given) without a matching active rule.</summary>
public sealed record UnresolvedSide(string Component, string Side, string? ItemCategory = null);

/// <summary>The outcome of a resolution; <c>Problem</c> is a reason code (mapping.missing / unbalanced / event_unknown) or null.</summary>
public sealed record ResolutionResult(bool EventKnown, int Version, IReadOnlyList<ResolvedLine> Lines, IReadOnlyList<UnresolvedSide> Unresolved, string? Problem, string? Message);

public sealed record ListEventDefinitions;

public sealed record ListEventMappings(string? EventCode);

public sealed record CreateEventMapping(MappingRuleInput Rule);

public sealed record UpdateEventMapping(Guid Id, MappingRuleInput Rule, uint RowVersion);

public sealed record SetEventMappingStatus(Guid Id, bool Active, uint RowVersion);

/// <summary>gRPC <c>MappingResolver.Resolve</c> (the caller is a service client or a user of the organisation).</summary>
public sealed record ResolveMapping(Guid OrganizationId, string EventCode, int EventVersion, IReadOnlyList<EventAmountLine> Amounts, EventDimensions Dimensions);

/// <summary>A sample amount of a simulation with its item category.</summary>
public sealed record SimulateLine(string Component, decimal Amount, string? ItemCategory);

/// <summary>
/// Simulation of a sample payload in the caller's company; nothing is written. <c>Components</c> are amounts without a category;
/// <c>Lines</c> add amounts with an item category.
/// </summary>
public sealed record SimulateEvent(string EventCode, IReadOnlyDictionary<string, decimal>? Components, Guid? BranchId, string? PartyCategory, string? PaymentMethod,
    IReadOnlyList<SimulateLine>? Lines = null);

public sealed class MappingRuleInputValidator : AbstractValidator<MappingRuleInput>
{
    public MappingRuleInputValidator()
    {
        RuleFor(r => r.EventCode).NotEmpty().MaximumLength(AccountingEventDefinition.CodeMaxLength);
        RuleFor(r => r.Component).NotEmpty().MaximumLength(40);
        RuleFor(r => r.Side).Must(s => MappingSides.All.Contains(s)).WithErrorCode(MappingErrors.SideInvalid).WithMessage("Side must be Dr or Cr.");
        RuleFor(r => r.AccountSource).Must(s => s is AccountSources.Fixed or AccountSources.Role).WithMessage("Account source must be Fixed or Role.");
        RuleFor(r => r.LedgerAccountId).NotEmpty().When(r => r.AccountSource == AccountSources.Fixed).WithErrorCode(MappingErrors.AccountInvalid).WithMessage("Choose the ledger account.");
        RuleFor(r => r.AccountRole).NotEmpty().When(r => r.AccountSource == AccountSources.Role).WithErrorCode(MappingErrors.RoleInvalid).WithMessage("Choose the account role.");
        RuleFor(r => r.PartyCategory).MaximumLength(AccountingEventMapping.DimensionMaxLength);
        RuleFor(r => r.PaymentMethod).MaximumLength(AccountingEventMapping.DimensionMaxLength);
        RuleFor(r => r.ItemCategory).MaximumLength(AccountingEventMapping.DimensionMaxLength);
    }
}

public sealed class CreateEventMappingValidator : AbstractValidator<CreateEventMapping>
{
    public CreateEventMappingValidator() => RuleFor(c => c.Rule).NotNull().SetValidator(new MappingRuleInputValidator());
}

public sealed class UpdateEventMappingValidator : AbstractValidator<UpdateEventMapping>
{
    public UpdateEventMappingValidator() => RuleFor(c => c.Rule).NotNull().SetValidator(new MappingRuleInputValidator());
}

public sealed class SimulateEventValidator : AbstractValidator<SimulateEvent>
{
    public SimulateEventValidator()
    {
        RuleFor(c => c.EventCode).NotEmpty().MaximumLength(AccountingEventDefinition.CodeMaxLength);
        RuleFor(c => c.Lines).Must(l => l is null || l.Count <= 100).WithMessage("Give at most 100 sample lines.");
        RuleForEach(c => c.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Component).NotEmpty().MaximumLength(40);
            line.RuleFor(l => l.ItemCategory).MaximumLength(AccountingEventMapping.DimensionMaxLength);
        });
    }
}
