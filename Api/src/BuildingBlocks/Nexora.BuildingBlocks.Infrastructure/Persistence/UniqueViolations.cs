using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Nexora.BuildingBlocks.Application.Exceptions;
using Npgsql;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Turns a PostgreSQL unique violation (SQLSTATE 23505) into <see cref="ConflictException"/> (HTTP 409) instead of
/// an unhandled 500. The application checks duplicates before saving, but two concurrent requests can both pass that
/// check; the unique index then rejects the second. Each service registers its unique constraints at start-up with
/// the same error code its own duplicate check uses, so both paths answer identically; other unique violations get
/// <see cref="DuplicateCode"/>. Constraint names are never sent to the client.
/// </summary>
public static class UniqueViolations
{
    public const string DuplicateCode = "duplicate";
    public const string DuplicateMessage = "A record with the same unique value already exists.";

    private static readonly ConcurrentDictionary<string, (string Code, string Message)> Known = new(StringComparer.Ordinal);

    /// <summary>Maps a unique index / constraint name to an error code and message (idempotent; call at start-up).</summary>
    public static void Register(string constraintName, string code, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);
        Known[constraintName] = (code, message);
    }

    /// <summary>
    /// The 409 for a unique violation (23505) or an exclusion-constraint violation (23P01, e.g. overlapping date ranges)
    /// inside <paramref name="exception"/>, or null for any other failure.
    /// </summary>
    public static ConflictException? Translate(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception.InnerException is not PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation } violation)
        {
            return null;
        }

        return Known.TryGetValue(violation.ConstraintName ?? string.Empty, out var known)
            ? new ConflictException(known.Code, known.Message, exception)
            : new ConflictException(DuplicateCode, DuplicateMessage, exception);
    }
}
