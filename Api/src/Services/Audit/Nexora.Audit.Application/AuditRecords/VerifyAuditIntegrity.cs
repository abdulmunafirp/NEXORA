using FluentValidation;
using Nexora.Audit.Domain.AuditRecords;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;

namespace Nexora.Audit.Application.AuditRecords;

/// <summary>
/// Recomputes the hash chain for the records that occurred in <c>[From, To)</c> (AuditTrail.md §1.3).
/// The check covers the full sequence range spanned by those records, links the first one to its predecessor
/// (or to the genesis hash / the nearest checkpoint) and reports the first broken sequence number.
/// </summary>
public sealed record VerifyAuditIntegrity(DateTimeOffset From, DateTimeOffset To);

public sealed class VerifyAuditIntegrityValidator : AbstractValidator<VerifyAuditIntegrity>
{
    public VerifyAuditIntegrityValidator()
    {
        RuleFor(c => c.From).NotEmpty().WithMessage("'from' is required.");
        RuleFor(c => c.To).NotEmpty().WithMessage("'to' is required.")
            .GreaterThan(c => c.From).WithMessage("'to' must be after 'from'.");
        RuleFor(c => c).Must(c => c.To - c.From <= AuditQueryLimits.MaxIntegrityRange)
            .WithName("to").WithMessage("The range between 'from' and 'to' may not exceed 366 days.");
    }
}

public static class VerifyAuditIntegrityHandler
{
    public const string StatusValid = "Valid";
    public const string StatusBroken = "Broken";
    public const string StatusEmpty = "Empty";

    private const int BatchSize = 500;

    public static async Task<IntegrityCheckResult> Handle(
        VerifyAuditIntegrity command,
        IAuditRecordStore store,
        IAuditPublisher audit,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken)
    {
        var result = await VerifyAsync(store, command.From, command.To, cancellationToken);

        await audit.RecordAsync(
            new AuditEntry
            {
                Category = AuditCategories.Security,
                Action = "audit.integrity.checked",
                Outcome = result.Status == StatusBroken ? AuditOutcomes.Failed : AuditOutcomes.Succeeded,
                Summary = $"Audit chain integrity check: {result.Status} ({result.Checked} records).",
                EntityType = "AuditRecord",
                Metadata = new Dictionary<string, object?>
                {
                    ["from"] = command.From,
                    ["to"] = command.To,
                    ["status"] = result.Status,
                    ["checked"] = result.Checked,
                    ["firstSequence"] = result.FirstSequence,
                    ["lastSequence"] = result.LastSequence,
                    ["firstBrokenSequence"] = result.FirstBrokenSequence,
                    ["reason"] = result.Reason,
                },
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }

    private static async Task<IntegrityCheckResult> VerifyAsync(
        IAuditRecordStore store,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken)
    {
        var (first, last) = await store.GetSequenceRangeAsync(from, to, cancellationToken);
        if (first is null || last is null)
        {
            return new IntegrityCheckResult(StatusEmpty, 0, null, null, null, null);
        }

        // Records at or below the latest checkpoint may have been removed by retention (whole partitions).
        var checkpoint = await store.GetLatestCheckpointBeforeAsync(last.Value + 1, cancellationToken);
        var retainedFrom = checkpoint?.LastSequenceNumber ?? 0;
        var expectedPreviousHash = await PredecessorHashAsync(store, first.Value, cancellationToken);
        if (expectedPreviousHash.Missing && first.Value - 1 > retainedFrom)
        {
            return Broken(0, first, last, first.Value - 1, "The preceding record is missing.");
        }

        string? previousHash = expectedPreviousHash.Hash;
        var expectedSequence = first.Value;
        long checkedCount = 0;

        while (expectedSequence <= last.Value)
        {
            var batch = await store.GetBySequenceAsync(expectedSequence, last.Value, BatchSize, cancellationToken);
            if (batch.Count == 0)
            {
                return Broken(checkedCount, first, last, expectedSequence, "Record missing from the chain.");
            }

            foreach (var record in batch)
            {
                if (record.SequenceNumber != expectedSequence)
                {
                    if (expectedSequence > retainedFrom)
                    {
                        return Broken(checkedCount, first, last, expectedSequence, "Record missing from the chain.");
                    }

                    previousHash = null; // predecessor removed by retention: its link cannot be checked
                }

                if (!string.Equals(AuditHashChain.ComputeHash(record), record.RecordHash, StringComparison.Ordinal))
                {
                    return Broken(checkedCount, first, last, record.SequenceNumber, "Record content does not match its hash.");
                }

                if (previousHash is not null && !string.Equals(previousHash, record.PreviousHash, StringComparison.Ordinal))
                {
                    return Broken(checkedCount, first, last, record.SequenceNumber, "Previous hash does not match the preceding record.");
                }

                previousHash = record.RecordHash;
                expectedSequence = record.SequenceNumber + 1;
                checkedCount++;
            }
        }

        return new IntegrityCheckResult(StatusValid, checkedCount, first, last, null, null);
    }

    private static async Task<(string? Hash, bool Missing)> PredecessorHashAsync(
        IAuditRecordStore store,
        long firstSequence,
        CancellationToken cancellationToken)
    {
        if (firstSequence == 1)
        {
            return (AuditHashChain.GenesisHash, false);
        }

        var predecessor = await store.GetBySequenceAsync(firstSequence - 1, firstSequence - 1, 1, cancellationToken);
        if (predecessor.Count == 1)
        {
            return (predecessor[0].RecordHash, false);
        }

        var checkpoint = await store.GetLatestCheckpointBeforeAsync(firstSequence, cancellationToken);
        return checkpoint?.LastSequenceNumber == firstSequence - 1 ? (checkpoint.LastRecordHash, false) : (null, true);
    }

    private static IntegrityCheckResult Broken(long checkedCount, long? first, long? last, long brokenAt, string reason) =>
        new(StatusBroken, checkedCount, first, last, brokenAt, reason);
}
