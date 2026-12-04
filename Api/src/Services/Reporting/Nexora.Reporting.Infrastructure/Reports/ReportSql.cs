using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NpgsqlTypes;
using Nexora.Reporting.Application.Reports;
using Nexora.Reporting.Infrastructure.Persistence;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// Opens the report snapshot (D1): one <c>REPEATABLE READ READ ONLY</c> transaction on the context's connection; every report
/// statement (EF or ADO) runs inside it. Disposing rolls it back (nothing is written).
/// </summary>
public sealed class ReportSessionFactory(ReportingDbContext context) : IReportSessionFactory
{
    public async Task<IReportSession> BeginAsync(CancellationToken cancellationToken)
    {
        await LedgerSql.EnsureOpenAsync(context, cancellationToken);
        var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        try
        {
            await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            return new Session(transaction);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class Session(IDbContextTransaction transaction) : IReportSession
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await transaction.RollbackAsync();
            }
            finally
            {
                await transaction.DisposeAsync();
            }
        }
    }
}

/// <summary>
/// The only way to build report SQL on the ledger tables (D2): every statement must carry at least one <c>{scope:alias}</c>
/// placeholder, replaced by <c>AND alias.organization_unit_id = ANY(@scope_units)</c> (bound parameter) for a branch-limited
/// scope and removed for a company-wide one. A statement without the placeholder, or a branch scope without units, is refused
/// – fail closed.
/// </summary>
internal static partial class ReportCommand
{
    public static DbCommand Create(ReportingDbContext context, ReportScope scope, string sql)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!ScopePlaceholder().IsMatch(sql))
        {
            throw new InvalidOperationException("Report SQL on the ledger tables must carry the branch scope placeholder {scope:alias}.");
        }

        if (!scope.CompanyWide && scope.UnitIds.Count == 0)
        {
            throw new InvalidOperationException("A branch-limited report scope without units cannot run.");
        }

        var text = ScopePlaceholder().Replace(sql, m => scope.CompanyWide ? string.Empty : $"AND {m.Groups[1].Value}.organization_unit_id = ANY(@scope_units)");
        var command = LedgerSql.Command(context, text);
        if (!scope.CompanyWide)
        {
            LedgerSql.Add(command, "scope_units", NpgsqlDbType.Array | NpgsqlDbType.Uuid, scope.UnitIds.ToArray());
        }

        return command;
    }

    [GeneratedRegex(@"\{scope:([a-z_]+)\}")]
    private static partial Regex ScopePlaceholder();
}
