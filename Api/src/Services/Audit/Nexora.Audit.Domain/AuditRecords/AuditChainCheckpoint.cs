using Nexora.BuildingBlocks.Domain;

namespace Nexora.Audit.Domain.AuditRecords;

/// <summary>
/// Verification anchor of the hash chain (AuditTrail.md §1.2): the last sequence number and hash covered at the time
/// it was taken. Written before whole monthly partitions are dropped by retention, so integrity checks can continue
/// from it after the earlier records are gone.
/// </summary>
public sealed class AuditChainCheckpoint : Entity<Guid>
{
    public const string ReasonPartitionDropped = "PartitionDropped";
    public const string ReasonManual = "Manual";

    private AuditChainCheckpoint()
    {
    }

    public long LastSequenceNumber { get; private set; }

    public string LastRecordHash { get; private set; } = string.Empty;

    public string Reason { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static AuditChainCheckpoint Create(long lastSequenceNumber, string lastRecordHash, string reason, DateTimeOffset createdAt)
    {
        if (lastSequenceNumber < 1 || lastRecordHash.Length != AuditRecord.HashLength)
        {
            throw new DomainException("audit.checkpoint_invalid", "A checkpoint needs a recorded sequence number and hash.");
        }

        if (reason is not (ReasonPartitionDropped or ReasonManual))
        {
            throw new DomainException("audit.checkpoint_reason_invalid", $"Unknown checkpoint reason '{reason}'.");
        }

        return new AuditChainCheckpoint
        {
            Id = Guid.CreateVersion7(),
            LastSequenceNumber = lastSequenceNumber,
            LastRecordHash = lastRecordHash,
            Reason = reason,
            CreatedAt = AuditHashChain.ToStoragePrecision(createdAt),
        };
    }
}
