using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

/// <summary>Copies the inventory template into the active company (InventoryMasters.md §1.2 step 1).</summary>
public sealed record ApplyInventoryTemplate;

/// <param name="Created">Codes created (<c>XAU</c>, <c>XAU/22K</c>, <c>RING</c>; main categories as <c>MAIN/GOLD</c>).</param>
/// <param name="Skipped">Codes that already existed (case ignored).</param>
/// <param name="NeedsHsn">Categories created without their HSN / SAC code (missing or inactive in the company's tax configuration).</param>
public sealed record TemplateResultDto(IReadOnlyList<string> Created, IReadOnlyList<string> Skipped, IReadOnlyList<string> NeedsHsn);

/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class TemplateService(
    CompanyGuard guard, IMasterRepository repository, IInventoryTemplateSource source, ITaxCatalog taxCatalog, IIntegrationEventPublisher publisher, IAuditPublisher audit,
    IUnitOfWork unitOfWork)
{
    public Task<TemplateResultDto> ApplyAsync(CancellationToken cancellationToken) => MasterErrors.RunAsync("template", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var template = await source.GetAsync(cancellationToken);
        var created = new List<string>();
        var skipped = new List<string>();
        var needsHsn = new List<string>();

        var metals = (await repository.ListMetalsAsync(company.Id, cancellationToken)).ToList();
        var purities = (await repository.ListPuritiesAsync(company.Id, cancellationToken)).ToList();
        foreach (var item in template.Metals)
        {
            var metal = metals.FirstOrDefault(m => Same(m.Code, item.Code));
            if (metal is null)
            {
                metal = Metal.Create(company.Id, item.Code, item.Name);
                repository.Add(metal);
                metals.Add(metal);
                created.Add(metal.Code);
            }
            else
            {
                skipped.Add(metal.Code);
            }

            var hasBasis = purities.Any(p => p.MetalId == metal.Id && p.IsRateBasis && p.Active);
            foreach (var p in item.Purities)
            {
                if (purities.Any(x => x.MetalId == metal.Id && Same(x.Code, p.Code)))
                {
                    skipped.Add($"{metal.Code}/{p.Code}");
                    continue;
                }

                var purity = Purity.Create(company.Id, metal.Id, p.Code, p.Name, p.PurityPercent, p.RateMode, p.SortOrder);

                // A metal that already has a basis keeps it; the template's basis is then an ordinary purity.
                if (p.IsRateBasis && !hasBasis)
                {
                    purity.SetBasis(true);
                    hasBasis = true;
                }

                repository.Add(purity);
                purities.Add(purity);
                created.Add($"{metal.Code}/{purity.Code}");
            }
        }

        var mainCategories = (await repository.ListMainCategoriesAsync(company.Id, cancellationToken)).ToList();
        foreach (var item in template.MainCategories)
        {
            if (mainCategories.Any(m => Same(m.Code, item.Code)))
            {
                skipped.Add($"MAIN/{item.Code}");
                continue;
            }

            var main = MainCategory.Create(company.Id, item.Code, item.Name, item.SortOrder);
            repository.Add(main);
            mainCategories.Add(main);
            created.Add($"MAIN/{main.Code}");
        }

        var categories = await repository.ListCategoriesAsync(company.Id, cancellationToken);
        var pending = template.Categories.Where(c => !categories.Any(x => Same(x.Code, c.Code))).ToList();
        skipped.AddRange(template.Categories.Where(c => !pending.Contains(c)).Select(c => c.Code));
        var taxFacts = pending.Any(c => c.HsnCode is not null) ? await taxCatalog.GetAsync(company.Id, cancellationToken) : null;
        foreach (var item in pending)
        {
            var metal = item.MetalCode is null ? null : metals.FirstOrDefault(m => Same(m.Code, item.MetalCode));
            var purity = metal is null || item.PurityCode is null ? null : purities.FirstOrDefault(p => p.MetalId == metal.Id && Same(p.Code, item.PurityCode));
            var hsn = item.HsnCode;
            if (hsn is not null && taxFacts?.HsnCodes.Any(h => h.Code == hsn && h.Active && h.Kind == TaxContractKinds.ClassificationFor(item.Kind)) != true)
            {
                needsHsn.Add(item.Code);
                hsn = null;
            }

            var category = ItemCategory.Create(company.Id, new CategoryValues(
                item.Code, item.Name, item.Kind, metal?.Id, purity?.Id, item.MakingBasis, item.MakingValue, item.WastagePercent, item.HallmarkCharge, item.HuidRequired,
                hsn, null, item.SortOrder, item.MainCategoryCode is null ? null : mainCategories.FirstOrDefault(m => m.Active && Same(m.Code, item.MainCategoryCode))?.Id));
            repository.Add(category);
            await publisher.PublishAsync(new Contracts.IntegrationEvents.Inventory.ItemCategoryChangedV1(
                category.Id, category.Code, category.Kind, category.HsnCode, category.TaxCodeId, category.Active, CategoryChanges.Created)
            {
                OrganizationId = company.Id,
            });
            created.Add(category.Code);
        }

        if (created.Count > 0)
        {
            var values = new Dictionary<string, object?> { ["created"] = created, ["skipped"] = skipped, ["needsHsn"] = needsHsn };
            await audit.RecordAsync(
                InventoryAudit.Entry("inventory.template-applied", $"Inventory template applied: {created.Count} created, {skipped.Count} skipped.", "InventoryTemplate", company.Id, null, values),
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new TemplateResultDto(created, skipped, needsHsn);
    });

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

public static class TemplateHandler
{
    public static Task<TemplateResultDto> Handle(ApplyInventoryTemplate command, TemplateService service, CancellationToken cancellationToken) => service.ApplyAsync(cancellationToken);
}
