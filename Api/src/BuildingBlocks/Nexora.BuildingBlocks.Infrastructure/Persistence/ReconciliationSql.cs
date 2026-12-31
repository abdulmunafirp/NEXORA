using Npgsql;
using NpgsqlTypes;

namespace Nexora.BuildingBlocks.Infrastructure.Persistence;

/// <summary>
/// Phase 4 C11b: typed parameters of the operational reconciliation reads of Sales, Purchasing and Inventory (raw SQL composed
/// from a shared event query; a null id needs its type for <c>@after IS NULL</c>).
/// </summary>
public static class ReconciliationSql
{
    public static NpgsqlParameter Org(Guid id) => new("org", NpgsqlDbType.Uuid) { Value = id };

    public static NpgsqlParameter Date(string name, DateOnly value) => new(name, NpgsqlDbType.Date) { Value = value };

    public static NpgsqlParameter Time(string name, DateTimeOffset value) => new(name, NpgsqlDbType.TimestampTz) { Value = value.ToUniversalTime() };

    public static NpgsqlParameter OptionalId(string name, Guid? value) => new(name, NpgsqlDbType.Uuid) { Value = value is { } id ? id : DBNull.Value };

    public static NpgsqlParameter Ids(IReadOnlyCollection<Guid> ids) => new("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids.Distinct().ToArray() };

    public static NpgsqlParameter Limit(int limit) => new("limit", NpgsqlDbType.Integer) { Value = limit };
}
