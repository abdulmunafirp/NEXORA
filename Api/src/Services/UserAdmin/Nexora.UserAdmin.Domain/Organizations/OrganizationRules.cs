using System.Text.RegularExpressions;

namespace Nexora.UserAdmin.Domain.Organizations;

/// <summary>A broken organisation rule: stable code, the field it concerns and a message for the user.</summary>
public sealed record RuleViolation(string Code, string Field, string Message);

/// <summary>
/// Organisation business rules (OrganizationManagement.md §1.1–§1.2) in one place. The application layer reports the
/// violations as a 400 validation error; the aggregates call the same rules and refuse to enter an invalid state.
/// The hierarchy levels are never hard-coded: rules use unit types and their financial-entity flag only.
/// </summary>
public static partial class OrganizationRules
{
    public const int CodeMaxLength = 50;
    public const int NameMaxLength = 200;
    public const int LegalNameMaxLength = 300;
    public const int RegistrationNumberMaxLength = 100;

    /// <summary>Letters (A-Z, a-z), digits, '-' and '_' (max 50); stored exactly as typed, unique ignoring case.</summary>
    public static bool IsValidCode(string? code) => code is not null && CodePattern().IsMatch(code);

    /// <summary>Normalises a code as entered: surrounding spaces removed, letter case kept (next_step.md 2026-11-21).</summary>
    public static string NormaliseCode(string? code) => (code ?? string.Empty).Trim();

    /// <summary>Rules for placing a new unit of <paramref name="type"/> under <paramref name="parent"/>.</summary>
    public static IReadOnlyList<RuleViolation> CheckPlacement(OrganizationUnitType type, OrganizationUnit? parent, string? baseCurrencyCode)
    {
        ArgumentNullException.ThrowIfNull(type);
        var violations = new List<RuleViolation>();
        if (!type.Active)
        {
            violations.Add(new("organization.type_inactive", "typeId", $"Unit type '{type.Code}' is inactive."));
        }

        if (type.IsRoot)
        {
            if (parent is not null)
            {
                violations.Add(new("organization.root_has_no_parent", "parentId", $"A '{type.Name}' unit is the root of the hierarchy and cannot have a parent."));
            }
        }
        else if (parent is null)
        {
            violations.Add(new("organization.parent_required", "parentId", $"A '{type.Name}' unit needs a parent unit."));
        }
        else
        {
            if (!type.AllowsParentType(parent.TypeId))
            {
                violations.Add(new("organization.parent_type_not_allowed", "parentId", $"A '{type.Name}' unit cannot be placed under this parent's unit type."));
            }

            if (!parent.Active)
            {
                violations.Add(new("organization.parent_inactive", "parentId", "The parent unit is inactive."));
            }
        }

        violations.AddRange(CheckCurrency(type, baseCurrencyCode));
        return violations;
    }

    /// <summary>Financial entities must have a base currency; other units must not.</summary>
    public static IReadOnlyList<RuleViolation> CheckCurrency(OrganizationUnitType type, string? baseCurrencyCode)
    {
        ArgumentNullException.ThrowIfNull(type);
        var hasCurrency = !string.IsNullOrWhiteSpace(baseCurrencyCode);
        if (type.IsFinancialEntity && !hasCurrency)
        {
            return [new("organization.base_currency_required", "baseCurrencyCode", $"A '{type.Name}' unit is a financial entity and needs a base currency.")];
        }

        if (!type.IsFinancialEntity && hasCurrency)
        {
            return [new("organization.base_currency_not_allowed", "baseCurrencyCode", $"A '{type.Name}' unit is not a financial entity and cannot have a base currency.")];
        }

        return [];
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,50}$")]
    private static partial Regex CodePattern();
}
