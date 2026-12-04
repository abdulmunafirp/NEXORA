using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Control kinds of ledger accounts (Accounting Configuration's <c>control_kind</c>).</summary>
public static class ControlKinds
{
    public const string Cash = "Cash";
    public const string Bank = "Bank";
    public const string Receivable = "Receivable";
    public const string Payable = "Payable";

    public static bool IsPartyKind(string? kind) => kind is Receivable or Payable;

    public static bool IsMoneyKind(string? kind) => kind is Cash or Bank;
}

/// <summary>
/// The party rule on control accounts (ReceivablesPayables.md §1.2, P2B-Q3): a Receivable line needs a customer, a Payable
/// line a supplier; any other line must not carry a party. Lines without party on a party account are refused with
/// <c>Block</c> and reported as warnings with <c>Warn</c>. Reversals mirror a posted journal and are not re-checked.
/// </summary>
public static class ControlAccountRules
{
    /// <summary>Save check without gRPC: every referenced party exists in the company.</summary>
    public static async Task EnsurePartiesExistAsync(Guid organizationId, IEnumerable<Guid?> partyIds, IPartyRepository parties, CancellationToken cancellationToken)
    {
        var ids = partyIds.Where(p => p is not null).Select(p => p!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var found = await parties.GetManyAsync(organizationId, ids, cancellationToken);
        if (ids.FirstOrDefault(id => !found.ContainsKey(id)) is var missing && missing != Guid.Empty)
        {
            throw PartyErrors.Invalid(PartyErrors.Unknown, "lines", $"Party {missing} does not exist in this company.");
        }
    }

    /// <returns>Line numbers on party accounts without a party (only when <paramref name="block"/> is false).</returns>
    public static async Task<IReadOnlyList<int>> CheckAsync(
        Journal journal, IReadOnlyDictionary<Guid, AccountFacts> facts, IPartyRepository parties, bool block, CancellationToken cancellationToken)
    {
        if (journal.JournalType == JournalTypes.Reversal)
        {
            return [];
        }

        var lookup = await parties.GetManyAsync(journal.OrganizationId, journal.Lines.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct().ToList(), cancellationToken);
        var missing = new List<int>();
        var problems = new List<(int Line, string Code, string Message)>();
        foreach (var line in journal.Lines)
        {
            var kind = facts.GetValueOrDefault(line.LedgerAccountId)?.ControlKind;
            if (Problem(line, kind, lookup) is { } problem)
            {
                problems.Add((line.LineNo, problem.Code, problem.Message));
            }
            else if (ControlKinds.IsPartyKind(kind) && line.PartyId is null)
            {
                missing.Add(line.LineNo);
            }
        }

        if (problems.Count > 0)
        {
            throw PartyErrors.Invalid(problems[0].Code, "lines", string.Join(" ", problems.Select(p => $"Line {p.Line}: {p.Message}.")));
        }

        if (missing.Count > 0 && block)
        {
            throw PartyErrors.Invalid(PartyErrors.PartyRequired, "lines",
                $"Lines {string.Join(", ", missing)} use a receivable or payable control account and need a customer or supplier.");
        }

        return missing;
    }

    public static JournalWarningDto MissingPartyWarning(IReadOnlyList<int> lines) =>
        new(PartyErrors.PartyMissing, "Some lines on receivable / payable control accounts have no customer or supplier; their amounts are not in any party's open items.", lines);

    private static (string Code, string Message)? Problem(JournalLine line, string? kind, IReadOnlyDictionary<Guid, Party> parties)
    {
        if (line.PartyId is not { } partyId)
        {
            return null;
        }

        if (!ControlKinds.IsPartyKind(kind))
        {
            return (PartyErrors.PartyNotAllowed, "only receivable or payable control-account lines carry a customer or supplier");
        }

        return parties.GetValueOrDefault(partyId) switch
        {
            null => (PartyErrors.Unknown, "the party does not exist in this company"),
            { Active: false } p => (PartyErrors.Inactive, $"party {p.Code} is inactive"),
            var p when !p.Accepts(kind!) => (PartyErrors.TypeMismatch, kind == ControlKinds.Receivable ? $"party {p.Code} is not a customer" : $"party {p.Code} is not a supplier"),
            _ => null,
        };
    }
}
