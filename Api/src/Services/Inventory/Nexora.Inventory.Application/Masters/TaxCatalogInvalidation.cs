using Nexora.Contracts.IntegrationEvents.Accounting;

namespace Nexora.Inventory.Application.Masters;

/// <summary>
/// Drops the company's cached tax catalogue when Accounting Configuration changes a tax code or an HSN / SAC code
/// (Phase4_C4_Task_Plan.md W18, G3-C3 R-C3-b), so a category saved right after the change sees it. The short cache lifetime
/// (<c>Inventory:TaxCatalogCacheSeconds</c>) stays as the backstop when several instances run (only one receives the event).
/// </summary>
public static class TaxCatalogInvalidationHandler
{
    public static void Handle(TaxCodeChangedV1 message, ITaxCatalog catalog) => Invalidate(message.OrganizationId, catalog);

    public static void Handle(HsnCodeChangedV1 message, ITaxCatalog catalog) => Invalidate(message.OrganizationId, catalog);

    private static void Invalidate(Guid? organizationId, ITaxCatalog catalog)
    {
        if (organizationId is { } id)
        {
            catalog.Invalidate(id);
        }
    }
}
