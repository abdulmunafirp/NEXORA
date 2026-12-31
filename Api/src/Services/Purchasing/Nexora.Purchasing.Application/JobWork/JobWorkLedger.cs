namespace Nexora.Purchasing.Application.JobWork;

/// <summary>Phase 4 C11b (E-C11-5): Σ owed metal value of one branch and metal (check M).</summary>
/// <remarks>Property names match the SQL column aliases of the reader.</remarks>
public sealed class OwedValueRow
{
    public Guid UnitId { get; init; }
    public Guid MetalId { get; init; }
    public decimal OwedValue { get; init; }
}

/// <summary>
/// Phase 4 C11b: per karigar, the job-work charges accrued by posted job receipts and the service charges of the karigar's
/// posted supplier bills (check J, information – bills are not linked to receipts, KarigarJobWork.md §1.4).
/// </summary>
public sealed class KarigarChargesRow
{
    public Guid PartyId { get; init; }
    public string? PartyCode { get; init; }
    public string? PartyName { get; init; }
    public decimal Accrued { get; init; }
    public decimal Billed { get; init; }
}

/// <summary>Read-only karigar balances for the Reporting reconciliation (gRPC <c>JobWorkLedger</c>, service token only).</summary>
public interface IJobWorkLedgerReader
{
    Task<IReadOnlyList<OwedValueRow>> OwedValuesAsync(Guid organizationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<KarigarChargesRow>> KarigarChargesAsync(Guid organizationId, CancellationToken cancellationToken);
}
