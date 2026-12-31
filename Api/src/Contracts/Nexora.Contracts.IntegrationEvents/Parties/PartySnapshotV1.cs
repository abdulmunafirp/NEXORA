using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Nexora.Contracts.IntegrationEvents.Parties;

/// <summary>
/// Full state of a party, published by the Party service after every change (PartyMaster.md §1.9, refinement R1). Consumers
/// (the Accounting Engine's party projection) apply it only when <see cref="Version"/> is higher than the version they hold,
/// so duplicates and out-of-order deliveries are harmless. Tax identifiers are never carried – only <see cref="HasGstin"/>
/// and the state code. <c>OrganizationId</c> (base record) is the company. <c>MigrationCompleted</c> of the approved design
/// is not part of the contract: the Engine is switched synchronously (Phase4_C1_Task_Plan.md K2, deviation DB-4).
/// </summary>
/// <param name="PartyId">Party id (the 2B Engine id for migrated parties).</param>
/// <param name="Version">Snapshot version, +1 on every change (the import publishes the current version).</param>
/// <param name="Code">Party code.</param>
/// <param name="Name">Legal / full name.</param>
/// <param name="DisplayName">Name printed on documents.</param>
/// <param name="PartyType"><c>Customer</c>, <c>Supplier</c> or <c>Both</c>.</param>
/// <param name="SupplierType"><c>Trade</c>, <c>BullionDealer</c>, <c>JobWorker</c> or <c>Service</c>; null for customers.</param>
/// <param name="Category">Category code, when any.</param>
/// <param name="IsWalkIn">Walk-in customer.</param>
/// <param name="WalkInUnitId">Branch of a walk-in customer (null = company-wide).</param>
/// <param name="RegistrationType">GST registration type.</param>
/// <param name="StateCode">GST state code (place of supply), when known.</param>
/// <param name="HasGstin">Whether a GSTIN is recorded (the value is never sent).</param>
/// <param name="CreditDays">Days to due date.</param>
/// <param name="CreditLimit">Credit limit in base currency (null = unlimited).</param>
/// <param name="ReceivableAccountIds">Receivable control accounts, the default first.</param>
/// <param name="PayableAccountIds">Payable control accounts, the default first.</param>
/// <param name="DefaultReceivableAccountId">Default receivable account (customers).</param>
/// <param name="DefaultPayableAccountId">Default payable account (suppliers).</param>
/// <param name="BranchUnitIds">Branch restriction (empty = every branch).</param>
/// <param name="Active">Selectable on new documents.</param>
public sealed record PartySnapshotV1(
    Guid PartyId,
    long Version,
    string Code,
    string Name,
    string DisplayName,
    string PartyType,
    string? SupplierType,
    string? Category,
    bool IsWalkIn,
    Guid? WalkInUnitId,
    string RegistrationType,
    string? StateCode,
    bool HasGstin,
    int CreditDays,
    decimal? CreditLimit,
    IReadOnlyList<Guid> ReceivableAccountIds,
    IReadOnlyList<Guid> PayableAccountIds,
    Guid? DefaultReceivableAccountId,
    Guid? DefaultPayableAccountId,
    IReadOnlyList<Guid> BranchUnitIds,
    bool Active) : IntegrationEvent;

/// <summary>One control account of a party in the migration checksum.</summary>
/// <param name="Kind"><c>Receivable</c> or <c>Payable</c>.</param>
/// <param name="LedgerAccountId">The ledger account.</param>
/// <param name="IsDefault">Whether it is the default of its kind.</param>
public sealed record PartyChecksumAccount(string Kind, Guid LedgerAccountId, bool IsDefault);

/// <summary>One address of a party in the migration checksum.</summary>
public sealed record PartyChecksumAddress(string TypeCode, string Line1, string? Line2, string? City, string? Region, string? PostalCode, string? CountryCode);

/// <summary>The fields of a Phase 2B Engine party that the migration compares (PartyMaster.md §1.8 step 2b).</summary>
public sealed record PartyChecksumRow(
    Guid Id,
    string Code,
    string Name,
    string PartyType,
    string? Category,
    string? TaxId,
    string? Email,
    string? Phone,
    int CreditDays,
    bool Active,
    IReadOnlyList<PartyChecksumAccount> ControlAccounts,
    IReadOnlyList<PartyChecksumAddress> Addresses);

/// <summary>
/// The shared migration checksum (Phase4_C1_Task_Plan.md §2.3): the Party service computes it over the 2B rows it imported,
/// the Engine recomputes it over <c>engine.parties</c> under a row lock before switching the company. A row hash is SHA-256
/// over a canonical text of the row (accounts and addresses in a fixed order); the company checksum is SHA-256 over the row
/// hashes ordered by party id. The text never leaves the process, so tax ids are not exposed by the hash exchange.
/// </summary>
public static class PartyMigrationChecksum
{
    public static string RowHash(PartyChecksumRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var text = new StringBuilder()
            .Append(row.Id.ToString("N")).Append('|').Append(row.Code).Append('|').Append(row.Name).Append('|').Append(row.PartyType).Append('|')
            .Append(row.Category).Append('|').Append(row.TaxId).Append('|').Append(row.Email).Append('|').Append(row.Phone).Append('|')
            .Append(row.CreditDays.ToString(CultureInfo.InvariantCulture)).Append('|').Append(row.Active ? '1' : '0');
        foreach (var account in row.ControlAccounts.OrderBy(a => a.Kind, StringComparer.Ordinal).ThenBy(a => a.LedgerAccountId))
        {
            text.Append("|A:").Append(account.Kind).Append(':').Append(account.LedgerAccountId.ToString("N")).Append(':').Append(account.IsDefault ? '1' : '0');
        }

        foreach (var address in row.Addresses.OrderBy(a => a.TypeCode, StringComparer.Ordinal))
        {
            text.Append("|D:").Append(address.TypeCode).Append(':').Append(address.Line1).Append(':').Append(address.Line2).Append(':').Append(address.City)
                .Append(':').Append(address.Region).Append(':').Append(address.PostalCode).Append(':').Append(address.CountryCode);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>The company checksum over row hashes (any order; ordered by party id here).</summary>
    public static string Combine(IEnumerable<KeyValuePair<Guid, string>> rowHashes)
    {
        var text = string.Join('\n', rowHashes.OrderBy(r => r.Key).Select(r => $"{r.Key:N}:{r.Value}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
