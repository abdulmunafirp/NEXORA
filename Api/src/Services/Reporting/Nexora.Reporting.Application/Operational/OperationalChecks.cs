using System.Globalization;
using Nexora.Reporting.Domain.Runs;

namespace Nexora.Reporting.Application.Operational;

/// <summary>One difference or information row of a pass; the key identifies it across the two passes (OR-R3).</summary>
public sealed record OperationalFinding(string Key, OperationalDifferenceValues Values)
{
    public bool Information => OperationalKinds.IsInformation(Values.Kind);
}

/// <summary>
/// The stock (with the old-gold stock slots when mapped), metal payable, accrual and (C14b) customer metal payable accounts of the company's own
/// rules (O15), with their codes; <paramref name="CustomerMetal"/>: the accounts of every rule of the customer metal payable slots, active or not;
/// <paramref name="CustomerMetalUnmapped"/>: the old-gold slots (payable and stock) without an active rule, of <paramref name="CustomerMetalSlots"/> in all.
/// </summary>
public sealed record OperationalAccounts(
    IReadOnlyCollection<Guid> Stock, IReadOnlyCollection<Guid> Payable, IReadOnlyCollection<Guid> Accrual, IReadOnlyDictionary<Guid, string?> Codes,
    IReadOnlyCollection<Guid> CustomerMetal, IReadOnlyList<string>? CustomerMetalUnmapped = null, int CustomerMetalSlots = 0)
{
    public IReadOnlyCollection<Guid> All => Stock.Concat(Payable).Concat(Accrual).Concat(CustomerMetal).Distinct().ToList();

    public string? Code(Guid id) => Codes.GetValueOrDefault(id);
}

/// <summary>Everything one pass read from the sources (OperationalAccountingEvents.md §3.3 step 2).</summary>
public sealed record OperationalPassData(
    IReadOnlyDictionary<string, SourceEventSet> Sources, IReadOnlyDictionary<Guid, EngineEventFact> EngineById, IReadOnlyList<EngineEventFact> Orphans,
    IReadOnlyList<DuplicateJournalFact> Duplicates, StockTotalsFact Stock, JobWorkFact JobWork, IReadOnlyDictionary<Guid, AccountBalanceFact> Balances,
    IReadOnlyList<OpenItemCheckFact> OpenItems, IReadOnlyDictionary<Guid, (string Code, string Name)> OpenItemAccounts, IReadOnlyDictionary<string, IReadOnlyList<StockLegFact>> StockLegs,
    CustomerMetalFact CustomerMetal);

/// <summary>Counts of check D that are not differences (OR-R3, OR-R4).</summary>
public sealed record DocumentCounts(int Checked, int OpenExceptions, int Pending);

/// <summary>
/// Check D – documents ↔ journals (OperationalAccountingEvents.md §3.1): each source event joined by event id with the Engine's
/// processed row; in-flight events (younger than the pending age) are skipped, a Failed event with an Open posting exception is
/// counted, not drift (OR-R4).
/// </summary>
public static class DocumentCheck
{
    public static (List<OperationalFinding> Findings, DocumentCounts Counts) Run(OperationalPassData data, DateTimeOffset pendingBefore)
    {
        var findings = new List<OperationalFinding>();
        int open = 0, pending = 0, checkedCount = 0;
        foreach (var (module, set) in data.Sources)
        {
            checkedCount += set.Events.Count + set.WithoutEvent.Count;
            findings.AddRange(set.WithoutEvent.Select(d => new OperationalFinding($"D:EM:{module}:{d.DocumentType}:{d.DocumentId}",
                new OperationalDifferenceValues(OperationalChecks.Documents, OperationalKinds.EventMissing,
                    $"{Doc(d.DocumentType, d.DocumentNumber)} needs accounting (status {d.AccountingStatus}) but no accounting event was sent.",
                    module, d.DocumentType, d.DocumentId, d.DocumentNumber))));
            foreach (var e in set.Events)
            {
                pending += e.Status == "Pending" ? 1 : 0;
                var engine = data.EngineById.GetValueOrDefault(e.EventId);
                if (e.Status == "Failed" && engine is { Outcome: "Exception", ExceptionStatus: "Open" })
                {
                    open++;
                    continue;
                }

                if (Classify(e, engine, pendingBefore) is { } kind)
                {
                    findings.Add(Finding(module, e, engine, kind));
                }
            }
        }

        findings.AddRange(data.Orphans.Select(o => new OperationalFinding($"D:JW:{o.SourceEventId}", new OperationalDifferenceValues(OperationalChecks.Documents,
            OperationalKinds.JournalWithoutDocument, $"Journal {o.JournalNumber} ({o.EventCode}) was posted for a {o.SourceModule} document the module does not know.",
            o.SourceModule, o.DocumentType, o.DocumentId, null, o.SourceEventId, o.JournalId, o.JournalNumber))));
        findings.AddRange(data.Duplicates.Select(d => new OperationalFinding($"D:DJ:{d.SourceModule}:{d.DocumentType}:{d.DocumentId}:{d.EventCode}",
            new OperationalDifferenceValues(OperationalChecks.Documents, OperationalKinds.DuplicateJournal,
                $"{d.JournalIds.Count} posted journals ({string.Join(", ", d.JournalNumbers)}) for one {d.DocumentType} and event {d.EventCode}.",
                d.SourceModule, d.DocumentType, d.DocumentId, null, null, d.JournalIds.FirstOrDefault(), d.JournalNumbers.FirstOrDefault()))));
        return (findings, new DocumentCounts(checkedCount, open, pending));
    }

    /// <summary>The difference kind of a source event and its Engine row, or null when they agree (or the event is in flight).</summary>
    public static string? Classify(SourceEventFact e, EngineEventFact? engine, DateTimeOffset pendingBefore) => e.Status switch
    {
        "Pending" when e.PublishedAt is { } sent && sent > pendingBefore => null,
        "Pending" => engine is null ? OperationalKinds.JournalMissing : OperationalKinds.AnswerMissing,
        "Posted" when engine is null => OperationalKinds.JournalMissing,
        "Posted" when engine.Outcome != "Posted" || (e.JournalId is { } j && engine.JournalId != j) => OperationalKinds.StatusMismatch,
        "Failed" when engine is null => OperationalKinds.JournalMissing,
        "Failed" when engine.Outcome == "Posted" => OperationalKinds.AnswerMissing,
        _ => null,
    };

    private static OperationalFinding Finding(string module, SourceEventFact e, EngineEventFact? engine, string kind)
    {
        var doc = Doc(e.DocumentType, e.DocumentNumber);
        var message = kind switch
        {
            OperationalKinds.JournalMissing => $"{doc}: event {e.EventCode} is {e.Status} in {module} but the Accounting Engine has not processed it.",
            OperationalKinds.AnswerMissing when engine?.Outcome == "Posted" => $"{doc}: the Accounting Engine posted journal {engine.JournalNumber} but {module} still shows {e.Status}.",
            OperationalKinds.AnswerMissing => $"{doc}: the Accounting Engine recorded a posting exception ({engine?.ExceptionReason}) but {module} still shows {e.Status}.",
            _ => $"{doc}: {module} shows {e.Status} (journal {e.JournalNumber ?? "-"}) but the Accounting Engine shows {engine?.Outcome} (journal {engine?.JournalNumber ?? "-"}).",
        };
        return new OperationalFinding($"D:{kind}:{e.EventId}", new OperationalDifferenceValues(OperationalChecks.Documents, kind, message, module, e.DocumentType, e.DocumentId,
            e.DocumentNumber, e.EventId, engine?.JournalId ?? e.JournalId, engine?.JournalNumber ?? e.JournalNumber));
    }

    private static string Doc(string type, string? number) => string.IsNullOrEmpty(number) ? type : $"{type} {number}";
}

/// <summary>
/// Check S – stock ↔ GL (OR-R1): Inventory's company total against Σ (Dr − Cr) of the stock accounts; one <c>StockValue</c> row
/// when they differ, information rows per stock account and per location type.
/// </summary>
public static class StockCheck
{
    public static (List<OperationalFinding> Findings, decimal Expected, decimal Gl) Run(OperationalPassData data, OperationalAccounts accounts)
    {
        var gl = accounts.Stock.Sum(a => data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m);
        var findings = new List<OperationalFinding>();
        if (gl != data.Stock.Total)
        {
            findings.Add(new OperationalFinding("S:value", new OperationalDifferenceValues(OperationalChecks.Stock, OperationalKinds.StockValue,
                $"Stock value {Money(data.Stock.Total)} in Inventory, {Money(gl)} on the stock accounts.", Expected: data.Stock.Total, Actual: gl, Difference: gl - data.Stock.Total)));
        }

        findings.AddRange(accounts.Stock.OrderBy(a => accounts.Code(a), StringComparer.Ordinal).Select(a => new OperationalFinding($"S:acct:{a}",
            new OperationalDifferenceValues(OperationalChecks.Stock, OperationalKinds.StockAccount, $"Stock account {accounts.Code(a)}: balance {Money(data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m)}.",
                LedgerAccountId: a, AccountCode: accounts.Code(a), Actual: data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m))));
        findings.AddRange(data.Stock.ByLocationType.Select(l => new OperationalFinding($"S:loc:{l.Key}",
            new OperationalDifferenceValues(OperationalChecks.Stock, OperationalKinds.StockLocation, $"Stock in {l.Name} locations: {Money(l.Value)}.", Expected: l.Value))));
        return (findings, data.Stock.Total, gl);
    }

    internal static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.InvariantCulture);
}

/// <summary>Check M – karigar metal payable ↔ GL: Purchasing's Σ owed value against Σ (Cr − Dr) of the metal payable accounts.</summary>
public static class PayableCheck
{
    public static (List<OperationalFinding> Findings, decimal Expected, decimal Gl) Run(OperationalPassData data, OperationalAccounts accounts)
    {
        var gl = accounts.Payable.Sum(a => -(data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m));
        var expected = data.JobWork.OwedTotal;
        var findings = gl == expected
            ? []
            : new List<OperationalFinding>
            {
                new("M:value", new OperationalDifferenceValues(OperationalChecks.Payable, OperationalKinds.MetalPayable,
                    $"Metal owed to karigars {StockCheck.Money(expected)} in Purchasing, {StockCheck.Money(gl)} on the metal payable accounts ({string.Join(", ", accounts.Payable.Select(accounts.Code))}).",
                    Expected: expected, Actual: gl, Difference: gl - expected)),
            };
        return (findings, expected, gl);
    }
}

/// <summary>
/// Check C (C14b, OldGoldExchange.md OG-13) – customers' old-gold metal balances ↔ GL: Sales' Σ carried value of the balances against Σ (Cr − Dr)
/// of the customer metal payable accounts (the accounts of every rule of the payable slots, active or not; none = 0). With every old-gold slot
/// mapped by an active rule it compares; with a slot unmapped: <b>Not applicable</b> (information <c>CustomerMetalNotApplicable</c>, neither drift
/// nor Matched) when Sales has no old-gold activity and the payable accounts have no balance, else one <c>CustomerMetalMapping</c> difference
/// naming the slots plus the comparison (G3-C14b item 2).
/// </summary>
public static class CustomerMetalCheck
{
    public const string NotUsedMessage = "Old gold is not used by this company.";

    public static (List<OperationalFinding> Findings, decimal Expected, decimal Gl, bool Applicable) Run(OperationalPassData data, OperationalAccounts accounts)
    {
        var gl = accounts.CustomerMetal.Sum(a => -(data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m));
        var expected = data.CustomerMetal.CarriedTotal;
        var where = accounts.CustomerMetal.Count == 0 ? "no account is mapped" : $"{StockCheck.Money(gl)} on the old gold payable accounts ({string.Join(", ", accounts.CustomerMetal.Select(accounts.Code))})";
        var findings = new List<OperationalFinding>();
        var unused = !data.CustomerMetal.HasActivity && expected == 0m && accounts.CustomerMetal.All(a => (data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m) == 0m);
        if (accounts.CustomerMetalUnmapped is { Count: > 0 } missing && unused)
        {
            var message = missing.Count >= accounts.CustomerMetalSlots
                ? NotUsedMessage
                : $"Old-gold set-up is incomplete; not used yet. No active mapping rule for {string.Join("; ", missing)}.";
            findings.Add(new OperationalFinding("C:na", new OperationalDifferenceValues(OperationalChecks.CustomerMetal, OperationalKinds.CustomerMetalNotApplicable, message)));
            return (findings, expected, gl, false);
        }

        if (accounts.CustomerMetalUnmapped is { Count: > 0 } unmapped)
        {
            findings.Add(new OperationalFinding("C:mapping", new OperationalDifferenceValues(OperationalChecks.CustomerMetal, OperationalKinds.CustomerMetalMapping,
                $"Old gold cannot be reconciled: no active mapping rule for {string.Join("; ", unmapped)}. Map them (or apply the mapping set) to reconcile old gold.")));
        }

        if (gl != expected)
        {
            findings.Add(new OperationalFinding("C:value", new OperationalDifferenceValues(OperationalChecks.CustomerMetal, OperationalKinds.CustomerMetalPayable,
                $"Old gold held for customers {StockCheck.Money(expected)} in Sales (carried value of the metal balances), {where}.",
                Expected: expected, Actual: gl, Difference: gl - expected)));
        }

        return (findings, expected, gl, true);
    }
}

/// <summary>Check O – open items ↔ control accounts (exit X5 rule): party lines against open items per account, and lines without a party.</summary>
public static class OpenItemCheck
{
    public static List<OperationalFinding> Run(OperationalPassData data)
    {
        var findings = new List<OperationalFinding>();
        foreach (var row in data.OpenItems)
        {
            var code = data.OpenItemAccounts.TryGetValue(row.LedgerAccountId, out var account) ? account.Code : null;
            var label = code is null ? $"account {row.LedgerAccountId.ToString()[..8]}" : $"account {code}";
            if (row.PartyLines != row.OpenItems)
            {
                findings.Add(new OperationalFinding($"O:{row.LedgerAccountId}", new OperationalDifferenceValues(OperationalChecks.OpenItems, OperationalKinds.OpenItems,
                    $"Open items of {label} total {StockCheck.Money(row.OpenItems)}; its party lines {StockCheck.Money(row.PartyLines)}.",
                    LedgerAccountId: row.LedgerAccountId, AccountCode: code, Expected: row.OpenItems, Actual: row.PartyLines, Difference: row.PartyLines - row.OpenItems)));
            }

            if (row.Unassigned != 0m)
            {
                findings.Add(new OperationalFinding($"O:{row.LedgerAccountId}:unassigned", new OperationalDifferenceValues(OperationalChecks.OpenItems, OperationalKinds.OpenItems,
                    $"Lines without a party on {label} total {StockCheck.Money(row.Unassigned)}.", LedgerAccountId: row.LedgerAccountId, AccountCode: code,
                    Expected: 0m, Actual: row.Unassigned, Difference: row.Unassigned)));
            }
        }

        return findings;
    }
}

/// <summary>Check K – stock legs (O31): posted Sales / Purchasing documents whose Inventory answer is Failed or Pending too long.</summary>
public static class StockLegCheck
{
    public static List<OperationalFinding> Run(OperationalPassData data) =>
        data.StockLegs.SelectMany(m => m.Value.Select(l =>
        {
            var kind = l.StockStatus == "Failed" ? OperationalKinds.StockFailed : OperationalKinds.StockPending;
            var doc = string.IsNullOrEmpty(l.DocumentNumber) ? l.DocumentType : $"{l.DocumentType} {l.DocumentNumber}";
            var message = kind == OperationalKinds.StockFailed
                ? $"{doc}: the stock leg failed{(string.IsNullOrWhiteSpace(l.Message) ? "." : $" – {l.Message}")}"
                : $"{doc}: the stock leg is still pending (posted {l.PostedAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC).";
            return new OperationalFinding($"K:{kind}:{m.Key}:{l.DocumentType}:{l.DocumentId}",
                new OperationalDifferenceValues(OperationalChecks.StockLegs, kind, message, m.Key, l.DocumentType, l.DocumentId, l.DocumentNumber));
        })).ToList();
}

/// <summary>Check J – job-work accrual, information only (O32): unbilled job work per karigar and in total beside the accrual accounts.</summary>
public static class AccrualCheck
{
    public static (List<OperationalFinding> Findings, decimal Unbilled, decimal? Gl) Run(OperationalPassData data, OperationalAccounts accounts)
    {
        var unbilled = data.JobWork.Karigars.Sum(k => k.Unbilled);
        decimal? gl = accounts.Accrual.Count == 0 ? null : accounts.Accrual.Sum(a => -(data.Balances.GetValueOrDefault(a)?.DebitBalance ?? 0m));
        var codes = accounts.Accrual.Count == 0 ? "no accrual account mapped" : $"accrual accounts {string.Join(", ", accounts.Accrual.Select(accounts.Code))} {StockCheck.Money(gl ?? 0m)}";
        var findings = new List<OperationalFinding>
        {
            new("J:total", new OperationalDifferenceValues(OperationalChecks.Accrual, OperationalKinds.JobWorkAccrual,
                $"Unbilled job work {StockCheck.Money(unbilled)} in Purchasing; {codes} (the accrual accounts also hold other accruals).", Expected: unbilled, Actual: gl,
                Difference: gl is { } g ? g - unbilled : null)),
        };
        findings.AddRange(data.JobWork.Karigars.Where(k => k.Unbilled != 0m).Select(k => new OperationalFinding($"J:{k.PartyId}",
            new OperationalDifferenceValues(OperationalChecks.Accrual, OperationalKinds.UnbilledJobWork,
                $"Karigar {k.PartyCode} {k.PartyName}: job work accrued {StockCheck.Money(k.Accrued)}, billed {StockCheck.Money(k.Billed)}, unbilled {StockCheck.Money(k.Unbilled)}.",
                SourceModule: SourceModules.Purchasing, Expected: k.Unbilled, Actual: k.Billed))));
        return (findings, unbilled, gl);
    }
}
