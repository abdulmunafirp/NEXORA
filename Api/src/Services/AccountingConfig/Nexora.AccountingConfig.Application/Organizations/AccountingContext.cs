namespace Nexora.AccountingConfig.Application.Organizations;

/// <summary>The accounting facts of the active organisation (<c>GET /api/v1/accounts/chart/context</c>).</summary>
public sealed record GetAccountingContext;

/// <param name="OrganizationId">Active organisation.</param>
/// <param name="Code">Organisation code.</param>
/// <param name="Name">Organisation name.</param>
/// <param name="IsFinancialEntity">Whether it is a company that owns books.</param>
/// <param name="BaseCurrencyCode">Base currency of the company.</param>
/// <param name="Active">Whether the organisation is active.</param>
/// <param name="CanHoldAccounts">True when Chart of Accounts and calendar changes are allowed (active financial entity).</param>
public sealed record AccountingContextDto(Guid OrganizationId, string Code, string Name, bool IsFinancialEntity, string? BaseCurrencyCode, bool Active, bool CanHoldAccounts);

public static class GetAccountingContextHandler
{
    public static async Task<AccountingContextDto> Handle(GetAccountingContext query, FinancialEntityGuard guard, CancellationToken cancellationToken)
    {
        var organization = await guard.ActiveOrganizationAsync(cancellationToken);
        return new AccountingContextDto(
            organization.Id,
            organization.Code,
            organization.Name,
            organization.IsFinancialEntity,
            organization.BaseCurrencyCode,
            organization.Active,
            organization is { IsFinancialEntity: true, Active: true });
    }
}
