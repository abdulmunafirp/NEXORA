using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Application.Stock;
using Nexora.Inventory.Domain.Masters;

namespace Nexora.Inventory.Application.Masters;

public sealed record ListMetals;

public sealed record CreateMetal(string Code, string Name);

public sealed record UpdateMetal(Guid Id, string Code, string Name, uint RowVersion);

public sealed record SetMetalStatus(Guid Id, bool Active, uint RowVersion);

public sealed record ListPurities(Guid? MetalId);

public sealed record PurityInput(string Code, string Name, decimal PurityPercent, bool IsRateBasis, string RateMode, int SortOrder);

public sealed record CreatePurity(Guid MetalId, PurityInput Purity);

public sealed record UpdatePurity(Guid Id, PurityInput Purity, uint RowVersion);

public sealed record SetPurityStatus(Guid Id, bool Active, uint RowVersion);

public sealed record PurityDto(
    Guid Id, Guid MetalId, string MetalCode, string Code, string Name, decimal PurityPercent, bool IsRateBasis, string RateMode, int SortOrder, bool Active,
    uint RowVersion);

public sealed record MetalDto(Guid Id, string Code, string Name, string WeightUnit, bool Active, uint RowVersion, IReadOnlyList<PurityDto> Purities);

/// <summary>Metals and purities of the active company (InventoryMasters.md §1.2).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class MetalService(CompanyGuard guard, IMasterRepository repository, IAuditPublisher audit, IUnitOfWork unitOfWork, IStockRepository stock)
{
    public async Task<IReadOnlyList<MetalDto>> ListAsync(CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var metals = await repository.ListMetalsAsync(company.Id, cancellationToken);
        var purities = await repository.ListPuritiesAsync(company.Id, cancellationToken);
        return metals.OrderBy(m => m.Code, StringComparer.OrdinalIgnoreCase)
            .Select(m => ToDto(m, purities.Where(p => p.MetalId == m.Id).OrderBy(p => p.SortOrder).ThenBy(p => p.Code, StringComparer.OrdinalIgnoreCase).Select(p => ToDto(p, m)).ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<PurityDto>> ListPuritiesAsync(Guid? metalId, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var metals = (await repository.ListMetalsAsync(company.Id, cancellationToken)).ToDictionary(m => m.Id);
        return (await repository.ListPuritiesAsync(company.Id, cancellationToken))
            .Where(p => metalId is null || p.MetalId == metalId)
            .OrderBy(p => metals[p.MetalId].Code, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.SortOrder)
            .Select(p => ToDto(p, metals[p.MetalId]))
            .ToList();
    }

    public Task<MetalDto> CreateAsync(CreateMetal command, CancellationToken cancellationToken) => MasterErrors.RunAsync("metal", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var metal = Metal.Create(company.Id, command.Code, command.Name);
        repository.Add(metal);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.metal.created", $"Metal {metal.Code} created.", "Metal", metal.Id, null, Snapshot(metal)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(metal, []);
    });

    public Task<MetalDto> UpdateAsync(UpdateMetal command, CancellationToken cancellationToken) => MasterErrors.RunAsync("metal", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var metal = await RequireMetalAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, metal, metal.RowVersion, command.RowVersion, "metal");
        var before = Snapshot(metal);
        metal.Apply(command.Code, command.Name);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.metal.updated", $"Metal {metal.Code} changed.", "Metal", metal.Id, before, Snapshot(metal)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ReadAsync(company.Id, metal, cancellationToken);
    });

    public Task<MetalDto> SetStatusAsync(SetMetalStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("metal", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var metal = await RequireMetalAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, metal, metal.RowVersion, command.RowVersion, "metal");
        if (!command.Active && metal.Active)
        {
            var purities = await repository.ListPuritiesAsync(company.Id, cancellationToken);
            var categories = await repository.ListCategoriesAsync(company.Id, cancellationToken);
            if (purities.Any(p => p.MetalId == metal.Id && p.Active) || categories.Any(c => c.MetalId == metal.Id && c.Active))
            {
                throw MasterErrors.Conflict(InventoryErrors.MetalInUse, "The metal has active purities or an active category uses it.");
            }
        }

        var before = Snapshot(metal);
        metal.SetActive(command.Active);
        var action = command.Active ? "inventory.metal.reactivated" : "inventory.metal.deactivated";
        await audit.RecordAsync(InventoryAudit.Entry(action, $"Metal {metal.Code} {(command.Active ? "reactivated" : "deactivated")}.", "Metal", metal.Id, before, Snapshot(metal)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await ReadAsync(company.Id, metal, cancellationToken);
    });

    public Task<PurityDto> CreatePurityAsync(CreatePurity command, CancellationToken cancellationToken) => MasterErrors.RunAsync("purity", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var metal = await repository.GetMetalAsync(company.Id, command.MetalId, cancellationToken);
        if (metal is not { Active: true })
        {
            throw InventoryValidation.Invalid(InventoryErrors.MetalInvalid, "metalId", "Choose an active metal of the company.");
        }

        var input = command.Purity;
        var purity = Purity.Create(company.Id, metal.Id, input.Code, input.Name, input.PurityPercent, input.RateMode, input.SortOrder);
        var basis = await BasisOfAsync(company.Id, metal.Id, cancellationToken);
        if (basis is null && !input.IsRateBasis)
        {
            throw MasterErrors.Conflict(InventoryErrors.BasisRequired, "The metal has no rate-basis purity yet: the first purity is the basis.");
        }

        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        if (input.IsRateBasis && basis is not null)
        {
            basis.SetBasis(false);
            await repository.FlushAsync(cancellationToken);
        }

        purity.SetBasis(input.IsRateBasis);
        repository.Add(purity);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.purity.created", $"Purity {metal.Code} {purity.Code} created.", "Purity", purity.Id, null, Snapshot(purity)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToDto(purity, metal);
    });

    public Task<PurityDto> UpdatePurityAsync(UpdatePurity command, CancellationToken cancellationToken) => MasterErrors.RunAsync("purity", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purity = await RequirePurityAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, purity, purity.RowVersion, command.RowVersion, "purity");
        var input = command.Purity;
        if (purity.IsRateBasis && !input.IsRateBasis)
        {
            throw MasterErrors.Conflict(InventoryErrors.BasisRequired, "A metal keeps one rate-basis purity: make another purity the basis instead.");
        }

        if (input.PurityPercent != purity.PurityPercent && await repository.PurityHasRatesAsync(purity.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.PurityInUse, "Board rates use this purity: its percentage cannot change. Create a new purity instead.");
        }

        if (input.PurityPercent != purity.PurityPercent && await stock.PurityHasStockAsync(purity.Id, cancellationToken))
        {
            throw MasterErrors.Conflict(InventoryErrors.PurityInUse, "Pieces or lots use this purity: its percentage cannot change. Create a new purity instead.");
        }

        var metal = await RequireMetalAsync(company.Id, purity.MetalId, cancellationToken);
        var before = Snapshot(purity);
        var basis = input.IsRateBasis && !purity.IsRateBasis ? await BasisOfAsync(company.Id, purity.MetalId, cancellationToken) : null;
        await using var transaction = await repository.BeginTransactionAsync(cancellationToken);
        purity.Apply(input.Code, input.Name, input.PurityPercent, input.RateMode, input.SortOrder);
        if (basis is not null)
        {
            basis.SetBasis(false);
            await repository.FlushAsync(cancellationToken);
        }

        purity.SetBasis(input.IsRateBasis);
        await audit.RecordAsync(InventoryAudit.Entry("inventory.purity.updated", $"Purity {metal.Code} {purity.Code} changed.", "Purity", purity.Id, before, Snapshot(purity)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToDto(purity, metal);
    });

    public Task<PurityDto> SetPurityStatusAsync(SetPurityStatus command, CancellationToken cancellationToken) => MasterErrors.RunAsync("purity", async () =>
    {
        var company = await guard.RequireActiveCompanyAsync(cancellationToken);
        var purity = await RequirePurityAsync(company.Id, command.Id, cancellationToken);
        MasterErrors.ExpectVersion(repository.ExpectVersion, purity, purity.RowVersion, command.RowVersion, "purity");
        var metal = await RequireMetalAsync(company.Id, purity.MetalId, cancellationToken);
        if (command.Active && !metal.Active)
        {
            throw InventoryValidation.Invalid(InventoryErrors.MetalInvalid, "metalId", "Reactivate the metal first.");
        }

        var before = Snapshot(purity);
        var siblings = (await repository.ListPuritiesAsync(company.Id, cancellationToken)).Where(p => p.MetalId == purity.MetalId && p.Id != purity.Id && p.Active).ToList();
        purity.SetActive(command.Active, lastActivePurity: siblings.Count == 0, otherActiveBasis: siblings.Any(p => p.IsRateBasis));
        var action = command.Active ? "inventory.purity.reactivated" : "inventory.purity.deactivated";
        await audit.RecordAsync(InventoryAudit.Entry(action, $"Purity {metal.Code} {purity.Code} {(command.Active ? "reactivated" : "deactivated")}.", "Purity", purity.Id, before, Snapshot(purity)), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(purity, metal);
    });

    internal static IReadOnlyDictionary<string, object?> Snapshot(Metal m) => new Dictionary<string, object?>
    {
        ["code"] = m.Code,
        ["name"] = m.Name,
        ["weightUnit"] = m.WeightUnit,
        ["active"] = m.Active,
    };

    internal static IReadOnlyDictionary<string, object?> Snapshot(Purity p) => new Dictionary<string, object?>
    {
        ["code"] = p.Code,
        ["name"] = p.Name,
        ["purityPercent"] = InventoryFormat.Number(p.PurityPercent),
        ["isRateBasis"] = p.IsRateBasis,
        ["rateMode"] = p.RateMode,
        ["sortOrder"] = p.SortOrder,
        ["active"] = p.Active,
    };

    internal static PurityDto ToDto(Purity p, Metal m) =>
        new(p.Id, p.MetalId, m.Code, p.Code, p.Name, p.PurityPercent, p.IsRateBasis, p.RateMode, p.SortOrder, p.Active, p.RowVersion);

    private static MetalDto ToDto(Metal m, IReadOnlyList<PurityDto> purities) => new(m.Id, m.Code, m.Name, m.WeightUnit, m.Active, m.RowVersion, purities);

    private async Task<MetalDto> ReadAsync(Guid organizationId, Metal metal, CancellationToken cancellationToken)
    {
        var purities = await repository.ListPuritiesAsync(organizationId, cancellationToken);
        return ToDto(metal, purities.Where(p => p.MetalId == metal.Id).OrderBy(p => p.SortOrder).Select(p => ToDto(p, metal)).ToList());
    }

    private async Task<Purity?> BasisOfAsync(Guid organizationId, Guid metalId, CancellationToken cancellationToken) =>
        (await repository.ListPuritiesAsync(organizationId, cancellationToken)).FirstOrDefault(p => p.MetalId == metalId && p.IsRateBasis && p.Active);

    private async Task<Metal> RequireMetalAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetMetalAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Metal", id);

    private async Task<Purity> RequirePurityAsync(Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetPurityAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Purity", id);
}

public static class MetalHandler
{
    public static Task<IReadOnlyList<MetalDto>> Handle(ListMetals query, MetalService service, CancellationToken cancellationToken) => service.ListAsync(cancellationToken);

    public static Task<MetalDto> Handle(CreateMetal command, MetalService service, CancellationToken cancellationToken) => service.CreateAsync(command, cancellationToken);

    public static Task<MetalDto> Handle(UpdateMetal command, MetalService service, CancellationToken cancellationToken) => service.UpdateAsync(command, cancellationToken);

    public static Task<MetalDto> Handle(SetMetalStatus command, MetalService service, CancellationToken cancellationToken) => service.SetStatusAsync(command, cancellationToken);

    public static Task<IReadOnlyList<PurityDto>> Handle(ListPurities query, MetalService service, CancellationToken cancellationToken) =>
        service.ListPuritiesAsync(query.MetalId, cancellationToken);

    public static Task<PurityDto> Handle(CreatePurity command, MetalService service, CancellationToken cancellationToken) => service.CreatePurityAsync(command, cancellationToken);

    public static Task<PurityDto> Handle(UpdatePurity command, MetalService service, CancellationToken cancellationToken) => service.UpdatePurityAsync(command, cancellationToken);

    public static Task<PurityDto> Handle(SetPurityStatus command, MetalService service, CancellationToken cancellationToken) =>
        service.SetPurityStatusAsync(command, cancellationToken);
}
