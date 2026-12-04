using FluentValidation;
using FluentValidation.Results;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>One line of a save request; party fields apply to Receivable / Payable control-account lines (ReceivablesPayables.md §1.2).</summary>
public sealed record JournalLineRequest(
    Guid LedgerAccountId,
    Guid? OrganizationUnitId,
    decimal Debit,
    decimal Credit,
    string? Description,
    Guid? PartyId = null,
    string? DocumentRef = null,
    DateOnly? DocumentDate = null,
    DateOnly? DueDate = null)
{
    public JournalLineInput ToInput() => new(LedgerAccountId, OrganizationUnitId, Debit, Credit, Description, PartyId, DocumentRef, DocumentDate, DueDate);
}

/// <summary>The content of a draft in a create or edit request (no gRPC checks at save, JournalManagement.md §1.3).</summary>
public sealed record JournalInput(DateOnly JournalDate, Guid? OrganizationUnitId, string Narration, IReadOnlyList<JournalLineRequest> Lines)
{
    public JournalDraft ToDraft(Guid headerUnitId) => new(JournalDate, headerUnitId, Narration, Lines.Select(l => l.ToInput()).ToList());

    /// <summary>Every branch the journal touches (header and lines).</summary>
    public IReadOnlyList<Guid> Units(Guid headerUnitId) =>
        Lines.Select(l => l.OrganizationUnitId ?? headerUnitId).Append(headerUnitId).Distinct().ToList();
}

/// <summary>Error codes of journals (JournalManagement.md §1.3).</summary>
public static class JournalErrors
{
    public const string LineOneSide = "journal.line_one_side";
    public const string AmountPrecision = "amount_precision";
    public const string AccountRequired = "journal.line_account_required";
    public const string TooManyLines = "journal.too_many_lines";
    public const string TooFewLines = "journal.too_few_lines";
    public const string Unbalanced = "journal.unbalanced";
    public const string AccountInvalid = "journal.account_invalid";
    public const string PeriodNotFound = "period.not_found";
    public const string PeriodNotOpen = "period.not_open";
    public const string NotEditable = "journal.not_editable";
    public const string NotSubmittable = "journal.not_submittable";
    public const string NotCancellable = "journal.not_cancellable";
    public const string ReasonRequired = "journal.reason_required";
    public const string NoBaseCurrency = "organization_no_base_currency";
    public const string ControlAccountUsed = "journal.control_account_used";
    public const decimal MaxAmount = 999_999_999_999_999.9999m;

    public static ValidationException Invalid(string code, string field, string message) =>
        new([new ValidationFailure(field, message) { ErrorCode = code }]);
}

public sealed class JournalLineRequestValidator : AbstractValidator<JournalLineRequest>
{
    public JournalLineRequestValidator()
    {
        RuleFor(l => l.LedgerAccountId).Must(id => id != Guid.Empty).WithErrorCode(JournalErrors.AccountRequired).WithMessage("Choose the account of every line.");
        RuleFor(l => l).Must(l => l.Debit >= 0 && l.Credit >= 0 && (l.Debit == 0) != (l.Credit == 0)).WithName("amount")
            .WithErrorCode(JournalErrors.LineOneSide).WithMessage("Each line has either a debit or a credit amount greater than zero, not both.");
        RuleFor(l => l).Must(l => HasPrecision(l.Debit) && HasPrecision(l.Credit)).WithName("amount")
            .WithErrorCode(JournalErrors.AmountPrecision).WithMessage("Amounts have at most 4 decimals and stay below 1,000,000,000,000,000.");
        RuleFor(l => l.Description).MaximumLength(JournalLine.DescriptionMaxLength);
        RuleFor(l => l.DocumentRef).MaximumLength(DocumentRefMaxLength);
        RuleFor(l => l).Must(l => l.DueDate is null || l.DocumentDate is null || l.DueDate >= l.DocumentDate).WithName("dueDate")
            .WithErrorCode("journal.due_date_invalid").WithMessage("The due date cannot be before the document date.");
        RuleFor(l => l).Must(l => l.PartyId is not null || (l.DocumentRef is null && l.DueDate is null)).WithName("partyId")
            .WithErrorCode("journal.document_without_party").WithMessage("Document reference and due date belong to customer / supplier lines; choose the party.");
    }

    public const int DocumentRefMaxLength = 50;

    private static bool HasPrecision(decimal value) => Math.Round(value, 4) == value && value <= JournalErrors.MaxAmount;
}

public sealed class JournalInputValidator : AbstractValidator<JournalInput>
{
    public JournalInputValidator()
    {
        RuleFor(i => i.JournalDate).Must(d => d != default).WithMessage("Enter the journal date.");
        RuleFor(i => i.Narration).NotEmpty().MaximumLength(Journal.NarrationMaxLength);
        RuleFor(i => i.Lines).NotNull();
        RuleForEach(i => i.Lines).SetValidator(new JournalLineRequestValidator());
    }
}

/// <summary>Shared checks and mappings of the journal use cases.</summary>
public static class JournalRules
{
    /// <summary>The company's base currency (journals are in the base currency in 2A, D10).</summary>
    public static string BaseCurrency(AccountingOrganization company) =>
        company.BaseCurrencyCode ?? throw JournalErrors.Invalid(JournalErrors.NoBaseCurrency, "organizationId", "The company has no base currency; set it in Organisations first.");

    /// <summary>Every branch must be inside the caller's data scope (the save check covers the header; lines are checked here).</summary>
    public static void EnsureUnitsInScope(IDataScope scope, Guid organizationId, IEnumerable<Guid> unitIds)
    {
        if (scope.IsIgnored)
        {
            return;
        }

        var current = scope.Current;
        var denied = unitIds.FirstOrDefault(u => !current.Granted || current.OrganizationId != organizationId || !current.UnitIds.Contains(u));
        if (denied != Guid.Empty)
        {
            throw new DataScopeDeniedException(nameof(JournalLine), organizationId, denied);
        }
    }

    public static void EnsureLineCount(int count, int maxLines)
    {
        if (count > maxLines)
        {
            throw JournalErrors.Invalid(JournalErrors.TooManyLines, "lines", $"A journal has at most {maxLines} lines.");
        }
    }

    public static async Task<Journal> RequireAsync(IJournalRepository repository, Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(organizationId, id, cancellationToken) ?? throw new NotFoundException("Journal", id);

    public static void ExpectVersion(IJournalRepository repository, Journal journal, uint rowVersion)
    {
        if (journal.RowVersion != rowVersion)
        {
            throw new ConflictException("concurrency_conflict", "The journal was changed by someone else. Reload it and try again.");
        }

        repository.ExpectVersion(journal, rowVersion);
    }

    public static AuditEntry Audit(string action, Journal journal, string summary, IReadOnlyDictionary<string, object?>? previous = null, IReadOnlyDictionary<string, object?>? current = null) => new()
    {
        Category = AuditCategories.Transaction,
        Action = action,
        Summary = summary,
        EntityType = "Journal",
        EntityId = journal.Id.ToString(),
        PreviousValues = previous,
        NewValues = current,
    };

    public static Dictionary<string, object?> Snapshot(Journal journal) => new()
    {
        ["status"] = journal.Status,
        ["journalDate"] = journal.JournalDate.ToString("yyyy-MM-dd"),
        ["organizationUnitId"] = journal.OrganizationUnitId,
        ["narration"] = journal.Narration,
        ["lineCount"] = journal.Lines.Count,
        ["totalDebit"] = journal.TotalDebit,
        ["totalCredit"] = journal.TotalCredit,
        ["lines"] = journal.Lines.Select(l => $"{l.LineNo}:{l.LedgerAccountId}:{l.Debit}:{l.Credit}:{l.OrganizationUnitId}:{l.PartyId}:{l.DocumentRef}:{l.DueDate:yyyy-MM-dd}").ToList(),
    };
}
