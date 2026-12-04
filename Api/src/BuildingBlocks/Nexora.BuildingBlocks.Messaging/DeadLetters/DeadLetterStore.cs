using System.Text.RegularExpressions;
using Npgsql;

namespace Nexora.BuildingBlocks.Messaging.DeadLetters;

/// <summary>A dead-lettered message as shown to operators.</summary>
/// <param name="Id">Original Wolverine envelope (message) id; preserved through replay.</param>
/// <param name="MessageType">Message type name.</param>
/// <param name="ExceptionType">Exception that exhausted the retry policy.</param>
/// <param name="ExceptionMessage">Exception message.</param>
/// <param name="FailedAt">When the message was dead-lettered.</param>
/// <param name="ReplayCount">How many times the message has already been replayed.</param>
/// <param name="ReplayPending">A replay was requested and is waiting for the durability agent.</param>
/// <param name="ReceivedAt">Listener that received the message.</param>
public sealed record DeadLetterSummary(
    Guid Id,
    string MessageType,
    string? ExceptionType,
    string? ExceptionMessage,
    DateTimeOffset? FailedAt,
    int ReplayCount,
    bool ReplayPending,
    string? ReceivedAt);

/// <summary>Outcome of a replay request.</summary>
public enum DeadLetterReplayResult
{
    /// <summary>The message is scheduled; Wolverine moves it back to the inbox with its original id.</summary>
    Scheduled,

    /// <summary>A replay is already pending (for example a concurrent request won).</summary>
    AlreadyPending,

    /// <summary>No dead-lettered message with this id (never failed, already replayed, or discarded).</summary>
    NotFound,
}

/// <summary>
/// Reads Wolverine's database dead-letter storage and schedules replays. Replay only flips the
/// <c>replayable</c> flag; Wolverine's durability agent moves the message back into the inbox with its
/// <b>original envelope id and body</b> (headers and correlation id preserved), deletes the dead-letter row and
/// increments <c>replay_count</c> in <c>wolverine_dead_letter_history</c>, all in one database batch.
/// The flag is set with a conditional update, so of several concurrent requests exactly one succeeds.
/// </summary>
public sealed partial class DeadLetterStore
{
    private readonly string _connectionString;
    private readonly string _deadLetters;
    private readonly string _history;

    public DeadLetterStore(string connectionString, string durabilitySchema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        if (!SchemaName().IsMatch(durabilitySchema))
        {
            throw new ArgumentException($"Invalid durability schema name '{durabilitySchema}'.", nameof(durabilitySchema));
        }

        _connectionString = connectionString;
        _deadLetters = $"\"{durabilitySchema}\".wolverine_dead_letters";
        _history = $"\"{durabilitySchema}\".wolverine_dead_letter_history";
    }

    public async Task<IReadOnlyList<DeadLetterSummary>> ListAsync(int limit, CancellationToken cancellationToken)
    {
        var sql = $"""
            select dl.id, dl.message_type, dl.exception_type, dl.exception_message,
                   coalesce(dl.failed_at, dl.sent_at), coalesce(dl.replay_count, h.replay_count, 0),
                   coalesce(dl.replayable, false), dl.received_at
            from {_deadLetters} dl left join {_history} h on h.id = dl.id
            where dl.archived_at is null
            order by coalesce(dl.failed_at, dl.sent_at) desc nulls last
            limit @limit
            """;
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("limit", Math.Clamp(limit, 1, 500));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<DeadLetterSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Read(reader));
        }

        return results;
    }

    public async Task<DeadLetterReplayResult> RequestReplayAsync(Guid id, CancellationToken cancellationToken)
    {
        // Row lock + re-evaluated predicate: a concurrent second update sees replayable = true and changes nothing.
        var update = $"""
            update {_deadLetters} set replayable = true
            where id = @id and archived_at is null and coalesce(replayable, false) = false
            """;
        await using var connection = await OpenAsync(cancellationToken);
        await using (var command = new NpgsqlCommand(update, connection))
        {
            command.Parameters.AddWithValue("id", id);
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
            {
                return DeadLetterReplayResult.Scheduled;
            }
        }

        await using var exists = new NpgsqlCommand($"select 1 from {_deadLetters} where id = @id and archived_at is null", connection);
        exists.Parameters.AddWithValue("id", id);
        return await exists.ExecuteScalarAsync(cancellationToken) is null
            ? DeadLetterReplayResult.NotFound
            : DeadLetterReplayResult.AlreadyPending;
    }

    private static DeadLetterSummary Read(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
        reader.GetInt32(5),
        reader.GetBoolean(6),
        reader.IsDBNull(7) ? null : reader.GetString(7));

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex SchemaName();
}
