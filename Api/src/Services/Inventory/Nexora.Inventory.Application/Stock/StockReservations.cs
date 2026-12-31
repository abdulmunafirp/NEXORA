using FluentValidation;
using Microsoft.Extensions.Logging;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Inventory.Application.Organizations;
using Nexora.Inventory.Domain.Stock;

namespace Nexora.Inventory.Application.Stock;

/// <summary>Facts of a piece for other services (no cost).</summary>
public sealed record StockPieceFacts(
    Guid Id, Guid UnitId, string TagNo, Guid CategoryId, string CategoryCode, Guid? DesignId, string Description, Guid MetalId, Guid PurityId, string PurityCode, decimal PurityPercent,
    decimal GrossWeight, decimal StoneWeight, decimal NetWeight, decimal FineWeight, string? Huid, Guid LocationId, string Status, string? ReservedByType, Guid? ReservedById,
    Guid? SourceLotId = null);

/// <summary>Facts of an open lot for other services (no cost).</summary>
public sealed record StockLotFacts(
    Guid Id, Guid UnitId, string LotNo, Guid CategoryId, string CategoryCode, Guid MetalId, Guid PurityId, string PurityCode, decimal PurityPercent, decimal OpenGrossWeight,
    decimal OpenFineWeight, Guid LocationId, string LocationType = "");

/// <summary>
/// Reserve pieces for a document of another service (all or nothing; StockManagement.md §1.7). With <paramref name="TakeOverOwnerType"/> /
/// <paramref name="TakeOverOwnerId"/> (C9b, E-C9-5) pieces held by that owner move to the new owner in the same transaction.
/// </summary>
public sealed record ReserveStock(
    Guid OrganizationId, string OwnerType, Guid OwnerId, IReadOnlyList<Guid>? PieceIds, IReadOnlyList<string>? TagNos, bool Expires, string? TakeOverOwnerType = null,
    Guid? TakeOverOwnerId = null);

/// <summary>Release the owner's reservations (all when no ids).</summary>
public sealed record ReleaseStock(Guid OrganizationId, string OwnerType, Guid OwnerId, IReadOnlyList<Guid>? PieceIds);

public sealed record ReleaseStockResult(int Released);

public sealed class ReserveStockValidator : AbstractValidator<ReserveStock>
{
    public const int MaxPieces = 500;

    public ReserveStockValidator()
    {
        RuleFor(c => c.OrganizationId).NotEmpty();
        RuleFor(c => c.OwnerType).NotEmpty().MaximumLength(StockReservation.OwnerTypeMaxLength);
        RuleFor(c => c.OwnerId).NotEmpty();
        RuleFor(c => c).Must(c => (c.PieceIds?.Count ?? 0) + (c.TagNos?.Count ?? 0) is > 0 and <= MaxPieces)
            .WithErrorCode(StockErrors.LineInvalid).WithMessage($"Reserve 1 to {MaxPieces} pieces (ids or tag nos).").OverridePropertyName("pieceIds");
        RuleFor(c => c.TakeOverOwnerType).MaximumLength(StockReservation.OwnerTypeMaxLength);
        RuleFor(c => c).Must(c => string.IsNullOrWhiteSpace(c.TakeOverOwnerType) == (c.TakeOverOwnerId is null || c.TakeOverOwnerId == Guid.Empty))
            .WithMessage("Name both the owner type and the owner id to take over from.").OverridePropertyName("takeOverOwnerId");
    }
}

public sealed class ReleaseStockValidator : AbstractValidator<ReleaseStock>
{
    public ReleaseStockValidator()
    {
        RuleFor(c => c.OrganizationId).NotEmpty();
        RuleFor(c => c.OwnerType).NotEmpty().MaximumLength(StockReservation.OwnerTypeMaxLength);
        RuleFor(c => c.OwnerId).NotEmpty();
        RuleFor(c => c.PieceIds).Must(ids => ids is null || ids.Count <= ReserveStockValidator.MaxPieces);
    }
}

/// <summary>
/// Reservations of pieces for documents of other services (service identities with <c>inventory.stock.reserve</c>; the gRPC frame
/// checks the token). Runs without the data scope (the caller is a service); the company is the one in the call.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockReservationService(
    CompanyGuard guard, IStockRepository stock, StockEngine engine, IStockSettings settings, IAuditPublisher audit, IUnitOfWork unitOfWork, IDataScope dataScope,
    ICurrentUser currentUser, TimeProvider clock)
{
    private string Actor => currentUser.ClientId ?? currentUser.UserId ?? "unknown";

    public async Task<IReadOnlyList<StockPieceFacts>> ReserveAsync(ReserveStock command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.CompanyAsync(command.OrganizationId, cancellationToken);
        using var scope = dataScope.IgnoreDataScope("stock reservation by a service identity (inventory.stock.reserve)");
        var pieces = await PiecesAsync(company.Id, command.PieceIds, command.TagNos, cancellationToken);
        var at = clock.GetUtcNow();
        var minutes = (await settings.GetAsync(company.Id, cancellationToken)).ReservationMinutes;
        DateTimeOffset? expiresAt = command.Expires ? at.AddMinutes(minutes) : null;
        var (heldPieces, _) = await stock.HeldAsync(company.Id, null, cancellationToken);
        var active = (await stock.ActiveReservationsAsync(company.Id, pieces.Select(p => p.Id).ToList(), cancellationToken)).ToDictionary(r => r.PieceId);
        var reserved = new List<StockPiece>();
        var renewed = new List<StockPiece>();
        var takenOver = new List<StockPiece>();
        var takeOverType = string.IsNullOrWhiteSpace(command.TakeOverOwnerType) ? null : command.TakeOverOwnerType.Trim();
        await using var transaction = await stock.BeginTransactionAsync(cancellationToken);
        foreach (var piece in pieces)
        {
            if (active.GetValueOrDefault(piece.Id) is { } existing)
            {
                if (takeOverType is not null && command.TakeOverOwnerId is { } fromId && existing.IsOwnedBy(takeOverType, fromId))
                {
                    // C9b (E-C9-5): the order's hold ends as TakenOver and the invoice's starts in the same transaction – no gap for another counter.
                    existing.Release(piece, ReleaseReasons.TakenOver, at);
                    await stock.FlushAsync(cancellationToken);
                    stock.Add(StockReservation.Create(piece, command.OwnerType.Trim(), command.OwnerId, at, expiresAt, Actor));
                    takenOver.Add(piece);
                    continue;
                }

                if (!existing.IsOwnedBy(command.OwnerType, command.OwnerId))
                {
                    throw new ConflictException(StockErrors.PieceUnavailable, $"Piece {piece.TagNo} is reserved by another document.");
                }

                // C9 (SalesInvoices.md §1.3): the owner reserving again renews an expiring reservation (a new expiry, or none when the owner
                // now holds it until posting), and a reservation without expiry gets one when the owner asks (an invoice back to Draft after its
                // approval was refused, C9a). A reservation row is immutable except its release, so the old row is released and a new one written.
                if (existing.ExpiresAt is not null || command.Expires)
                {
                    existing.Release(piece, ReleaseReasons.Owner, at);
                    await stock.FlushAsync(cancellationToken);
                    stock.Add(StockReservation.Create(piece, command.OwnerType.Trim(), command.OwnerId, at, expiresAt, Actor));
                    renewed.Add(piece);
                }

                continue;
            }

            if (piece.Status != PieceStatuses.InStock || heldPieces.Contains(piece.Id))
            {
                throw new ConflictException(StockErrors.PieceUnavailable, $"Piece {piece.TagNo} is {(heldPieces.Contains(piece.Id) ? "on a document awaiting approval" : piece.Status)}.");
            }

            stock.Add(StockReservation.Create(piece, command.OwnerType.Trim(), command.OwnerId, at, expiresAt, Actor));
            reserved.Add(piece);
        }

        if (reserved.Count > 0)
        {
            await audit.RecordAsync(StockAudit.Entry("inventory.stock.reserved", $"{reserved.Count} piece(s) reserved for {command.OwnerType} {command.OwnerId}.", "StockReservation",
                command.OwnerId, null, new Dictionary<string, object?>
                {
                    ["ownerType"] = command.OwnerType,
                    ["ownerId"] = command.OwnerId,
                    ["tags"] = reserved.Select(p => p.TagNo).ToList(),
                    ["expiresAt"] = expiresAt is { } e ? InventoryFormat.Time(e) : null,
                }) with { OrganizationId = company.Id }, cancellationToken);
        }

        if (renewed.Count > 0)
        {
            await audit.RecordAsync(StockAudit.Entry("inventory.stock.reservation-renewed", $"{renewed.Count} reservation(s) renewed for {command.OwnerType} {command.OwnerId}.",
                "StockReservation", command.OwnerId, null, new Dictionary<string, object?>
                {
                    ["ownerType"] = command.OwnerType,
                    ["ownerId"] = command.OwnerId,
                    ["tags"] = renewed.Select(p => p.TagNo).ToList(),
                    ["expiresAt"] = expiresAt is { } e ? InventoryFormat.Time(e) : null,
                }) with { OrganizationId = company.Id }, cancellationToken);
        }

        if (takenOver.Count > 0)
        {
            await audit.RecordAsync(StockAudit.Entry("inventory.stock.reservation-taken-over",
                $"{takenOver.Count} reservation(s) of {takeOverType} {command.TakeOverOwnerId} taken over by {command.OwnerType} {command.OwnerId}.", "StockReservation",
                command.OwnerId, null, new Dictionary<string, object?>
                {
                    ["ownerType"] = command.OwnerType,
                    ["ownerId"] = command.OwnerId,
                    ["fromOwnerType"] = takeOverType,
                    ["fromOwnerId"] = command.TakeOverOwnerId,
                    ["tags"] = takenOver.Select(p => p.TagNo).ToList(),
                }) with { OrganizationId = company.Id }, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await FactsAsync(company.Id, pieces, cancellationToken);
    }

    public async Task<ReleaseStockResult> ReleaseAsync(ReleaseStock command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var company = await guard.CompanyAsync(command.OrganizationId, cancellationToken);
        using var scope = dataScope.IgnoreDataScope("stock reservation release by a service identity (inventory.stock.reserve)");
        var reservations = (await stock.OwnerReservationsAsync(company.Id, command.OwnerType.Trim(), command.OwnerId, cancellationToken))
            .Where(r => r.IsActive && (command.PieceIds is not { Count: > 0 } ids || ids.Contains(r.PieceId))).ToList();
        var released = await ReleaseAsync(company.Id, reservations, ReleaseReasons.Owner, cancellationToken);
        if (released.Count > 0)
        {
            await audit.RecordAsync(StockAudit.Entry("inventory.stock.released", $"{released.Count} piece(s) released by {command.OwnerType} {command.OwnerId}.", "StockReservation",
                command.OwnerId, null, new Dictionary<string, object?> { ["ownerType"] = command.OwnerType, ["ownerId"] = command.OwnerId, ["tags"] = released })
                with { OrganizationId = company.Id }, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ReleaseStockResult(released.Count);
    }

    /// <summary>Pieces by ids or tag nos; with <paramref name="anyScope"/> (service callers) every branch of the company.</summary>
    public async Task<IReadOnlyList<StockPieceFacts>> GetPiecesAsync(Guid organizationId, IReadOnlyList<Guid>? ids, IReadOnlyList<string>? tags, bool anyScope, CancellationToken cancellationToken,
        IReadOnlyList<string>? huids = null)
    {
        var company = await guard.CompanyAsync(organizationId, cancellationToken);
        using var scope = anyScope ? dataScope.IgnoreDataScope("stock facts for a service identity") : null;
        var pieces = (ids?.Count ?? 0) + (tags?.Count ?? 0) > 0 ? (await PiecesAsync(company.Id, ids, tags, cancellationToken, anyScope)).ToList() : [];

        // C7: pieces holding any of these HUIDs (any status, missing HUIDs are simply not returned) – the HUID check of a job-work receipt.
        var wantedHuids = (huids ?? []).Select(h => h.Trim().ToUpperInvariant()).Where(h => h.Length > 0).Distinct().ToList();
        if (wantedHuids.Count > 0)
        {
            pieces = pieces.Concat(await stock.GetPiecesByHuidAsync(company.Id, wantedHuids, anyScope, cancellationToken)).DistinctBy(p => p.Id).ToList();
        }

        return await FactsAsync(company.Id, pieces, cancellationToken);
    }

    /// <summary>Open lots, optionally of one location / metal / category, or only the given lots (C6b: a bill's lots).</summary>
    public async Task<IReadOnlyList<StockLotFacts>> GetLotsAsync(Guid organizationId, Guid? locationId, Guid? metalId, Guid? categoryId, bool anyScope, CancellationToken cancellationToken,
        IReadOnlyCollection<Guid>? lotIds = null)
    {
        var company = await guard.CompanyAsync(organizationId, cancellationToken);
        using var scope = anyScope ? dataScope.IgnoreDataScope("stock facts for a service identity") : null;
        var lots = lotIds is { Count: > 0 }
            ? (IReadOnlyList<Nexora.Inventory.Domain.Stock.StockLot>)(await stock.GetLotsAsync(company.Id, lotIds, anyScope, cancellationToken))
                .Where(l => l.Status == LotStatuses.Open && (locationId is null || l.LocationId == locationId) && (metalId is null || l.MetalId == metalId)
                            && (categoryId is null || l.CategoryId == categoryId)).ToList()
            : await stock.OpenLotsAsync(company.Id, locationId, metalId, categoryId, anyScope, cancellationToken);
        var masters = await engine.MastersAsync(company.Id, cancellationToken);
        return lots.Select(l => new StockLotFacts(l.Id, l.OrganizationUnitId, l.LotNo, l.CategoryId, masters.Categories.GetValueOrDefault(l.CategoryId)?.Code ?? string.Empty, l.MetalId,
            l.PurityId, masters.Purities.GetValueOrDefault(l.PurityId)?.Code ?? string.Empty, l.PurityPercent, l.OpenGrossWeight, l.OpenFineWeight, l.LocationId,
            masters.Locations.GetValueOrDefault(l.LocationId)?.Type ?? string.Empty)).ToList();
    }

    private async Task<IReadOnlyList<string>> ReleaseAsync(Guid organizationId, IReadOnlyList<StockReservation> reservations, string reason, CancellationToken cancellationToken)
    {
        if (reservations.Count == 0)
        {
            return [];
        }

        var pieces = (await stock.GetPiecesAsync(organizationId, reservations.Select(r => r.PieceId).ToList(), anyScope: true, cancellationToken)).ToDictionary(p => p.Id);
        var at = clock.GetUtcNow();
        var released = new List<string>();
        foreach (var reservation in reservations)
        {
            if (pieces.GetValueOrDefault(reservation.PieceId) is { } piece)
            {
                reservation.Release(piece, reason, at);
                released.Add(piece.TagNo);
            }
        }

        return released;
    }

    private async Task<IReadOnlyList<StockPiece>> PiecesAsync(Guid organizationId, IReadOnlyList<Guid>? ids, IReadOnlyList<string>? tags, CancellationToken cancellationToken,
        bool anyScope = true)
    {
        var wantedIds = (ids ?? []).Distinct().ToList();
        var wantedTags = (tags ?? []).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = new List<StockPiece>();
        if (wantedIds.Count > 0)
        {
            found.AddRange(await stock.GetPiecesAsync(organizationId, wantedIds, anyScope, cancellationToken));
        }

        if (wantedTags.Count > 0)
        {
            found.AddRange(await stock.GetPiecesByTagAsync(organizationId, wantedTags, anyScope, cancellationToken));
        }

        var pieces = found.DistinctBy(p => p.Id).ToList();
        var missingIds = wantedIds.Where(id => pieces.All(p => p.Id != id)).Select(id => id.ToString());
        var missingTags = wantedTags.Where(t => pieces.All(p => !string.Equals(p.TagNo, t, StringComparison.OrdinalIgnoreCase)));
        var missing = missingIds.Concat(missingTags).ToList();
        return missing.Count == 0 ? pieces : throw new NotFoundException($"Pieces not found: {string.Join(", ", missing.Take(10))}.");
    }

    private async Task<IReadOnlyList<StockPieceFacts>> FactsAsync(Guid organizationId, IReadOnlyList<StockPiece> pieces, CancellationToken cancellationToken)
    {
        var masters = await engine.MastersAsync(organizationId, cancellationToken);
        var reservations = (await stock.ActiveReservationsAsync(organizationId, pieces.Select(p => p.Id).ToList(), cancellationToken)).ToDictionary(r => r.PieceId);
        return pieces.Select(p =>
        {
            var reservation = reservations.GetValueOrDefault(p.Id);
            return new StockPieceFacts(p.Id, p.OrganizationUnitId, p.TagNo, p.CategoryId, masters.Categories.GetValueOrDefault(p.CategoryId)?.Code ?? string.Empty, p.DesignId,
                p.Description, p.MetalId, p.PurityId, masters.Purities.GetValueOrDefault(p.PurityId)?.Code ?? string.Empty, p.PurityPercent, p.GrossWeight, p.StoneWeight, p.NetWeight,
                p.FineWeight, p.Huid, p.LocationId, p.Status, reservation?.OwnerType, reservation?.OwnerId, p.SourceLotId);
        }).ToList();
    }
}

/// <summary>
/// Releases expired reservations (StockManagement.md §1.7 step 2), a batch at a time; run by the hosted job at the configured
/// interval. Each reservation is released on its own row version: a piece issued meanwhile is skipped.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class StockReservationExpiry(IStockRepository stock, IAuditPublisher audit, IUnitOfWork unitOfWork, IDataScope dataScope, TimeProvider clock,
    ILogger<StockReservationExpiry> logger)
{
    public const string Actor = "system:inventory-reservations";

    /// <returns>The number of reservations released.</returns>
    public async Task<int> RunAsync(int batchSize, CancellationToken cancellationToken)
    {
        using var actor = SystemActor.Enter(Actor);
        using var scope = dataScope.IgnoreDataScope("reservation expiry job (no user)");
        var now = clock.GetUtcNow();
        var expired = await stock.ExpiredReservationsAsync(now, batchSize, cancellationToken);
        if (expired.Count == 0)
        {
            return 0;
        }

        var released = 0;
        foreach (var company in expired.GroupBy(r => r.OrganizationId))
        {
            var pieces = (await stock.GetPiecesAsync(company.Key, company.Select(r => r.PieceId).ToList(), anyScope: true, cancellationToken)).ToDictionary(p => p.Id);
            var tags = new List<string>();
            foreach (var reservation in company)
            {
                if (pieces.GetValueOrDefault(reservation.PieceId) is { } piece)
                {
                    reservation.Release(piece, ReleaseReasons.Expired, now);
                    tags.Add(piece.TagNo);
                }
            }

            await audit.RecordAsync(StockAudit.Entry("inventory.stock.reservation-expired", $"{tags.Count} expired reservation(s) released.", "StockReservation", company.Key, null,
                new Dictionary<string, object?> { ["tags"] = tags }) with { UserId = Actor, OrganizationId = company.Key }, cancellationToken);
            released += tags.Count;
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException ex)
        {
            // A piece changed meanwhile (issued / released by its owner); the next run picks up what is still expired.
            logger.LogInformation("Reservation expiry skipped a changed batch: {Code}.", ex.Code);
            stock.ClearChanges();
            return 0;
        }

        return released;
    }
}

public static class StockReservationHandler
{
    public static Task<IReadOnlyList<StockPieceFacts>> Handle(ReserveStock command, StockReservationService service, CancellationToken cancellationToken) =>
        StockFailures.RunAsync(() => service.ReserveAsync(command, cancellationToken));

    public static Task<ReleaseStockResult> Handle(ReleaseStock command, StockReservationService service, CancellationToken cancellationToken) =>
        StockFailures.RunAsync(() => service.ReleaseAsync(command, cancellationToken));
}
