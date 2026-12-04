using FluentValidation;
using Microsoft.Extensions.Options;
using Nexora.AccountingEngine.Application.Banking;
using Nexora.AccountingEngine.Application.Journals;
using Nexora.AccountingEngine.Application.Organizations;
using Nexora.AccountingEngine.Application.Parties;
using Nexora.AccountingEngine.Domain.Banking;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Auditing;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Application.Paging;

namespace Nexora.AccountingEngine.Application.Vouchers;

/// <summary>Voucher limits (section <c>Vouchers</c>).</summary>
public sealed class VoucherOptions
{
    public const string SectionName = "Vouchers";

    public int MaxLines { get; set; } = 200;
}

/// <summary>Error codes of vouchers (VoucherManagement.md §1.1–§1.2).</summary>
public static class VoucherErrors
{
    public const string TypeInvalid = "voucher.type_invalid";
    public const string LineSideInvalid = "voucher.line_side_invalid";
    public const string BankLineNotAllowed = "voucher.bank_line_not_allowed";
    public const string SameBankAccount = "voucher.same_bank_account";
    public const string AmountRequired = "voucher.amount_required";
    public const string LinesNotAllowed = "voucher.lines_not_allowed";
    public const string GeneratedLineMismatch = "voucher.generated_line_mismatch";
    public const string NotVoucher = "voucher.not_found";
    public const int PayeeMaxLength = 200;
    public const int InstrumentMaxLength = 50;
}

/// <summary>
/// A voucher in a create or edit request (VoucherManagement.md §1.1). <c>Amount</c> is used by contra vouchers only (the
/// amount moved between the two accounts); receipts and payments take their amount from the lines.
/// </summary>
public sealed record VoucherInput(
    string VoucherType,
    DateOnly JournalDate,
    Guid? OrganizationUnitId,
    Guid BankAccountId,
    Guid? CounterBankAccountId,
    Guid? PartyId,
    string? Payee,
    string? InstrumentNo,
    DateOnly? InstrumentDate,
    string Narration,
    decimal? Amount,
    IReadOnlyList<JournalLineRequest>? Lines,
    IReadOnlyList<VoucherAllocationInput>? Allocations = null);

public sealed class VoucherInputValidator : AbstractValidator<VoucherInput>
{
    public VoucherInputValidator()
    {
        RuleFor(v => v.VoucherType).Must(t => Journal.VoucherTypes.Contains(t)).WithErrorCode(VoucherErrors.TypeInvalid)
            .WithMessage($"Voucher type must be one of {string.Join(", ", Journal.VoucherTypes)}.");
        RuleFor(v => v.JournalDate).Must(d => d != default).WithMessage("Enter the voucher date.");
        RuleFor(v => v.Narration).NotEmpty().MaximumLength(Journal.NarrationMaxLength);
        RuleFor(v => v.BankAccountId).NotEmpty().WithErrorCode(BankAccountErrors.Unknown).WithMessage("Choose the bank or cash account.");
        RuleFor(v => v.Payee).MaximumLength(VoucherErrors.PayeeMaxLength);
        RuleFor(v => v.InstrumentNo).MaximumLength(VoucherErrors.InstrumentMaxLength);
        RuleForEach(v => v.Lines).SetValidator(new JournalLineRequestValidator());
        RuleFor(v => v.Lines).Must(l => l is null || l.All(x => x.Debit == 0)).When(v => v.VoucherType == JournalTypes.Receipt)
            .WithErrorCode(VoucherErrors.LineSideInvalid).WithMessage("Receipt lines are credits; the bank / cash debit is added automatically.");
        RuleFor(v => v.Lines).Must(l => l is null || l.All(x => x.Credit == 0)).When(v => v.VoucherType == JournalTypes.Payment)
            .WithErrorCode(VoucherErrors.LineSideInvalid).WithMessage("Payment lines are debits; the bank / cash credit is added automatically.");
        RuleFor(v => v.Lines).Must(l => l is null || l.Count == 0).When(v => v.VoucherType == JournalTypes.Contra)
            .WithErrorCode(VoucherErrors.LinesNotAllowed).WithMessage("A contra voucher has no lines; choose the two accounts and the amount.");
        RuleFor(v => v.Amount).Must(a => a is > 0 && Math.Round(a.Value, 4) == a.Value && a <= JournalErrors.MaxAmount).When(v => v.VoucherType == JournalTypes.Contra)
            .WithErrorCode(VoucherErrors.AmountRequired).WithMessage("Enter the amount (greater than zero, at most 4 decimals).");
        RuleFor(v => v.CounterBankAccountId).NotEmpty().When(v => v.VoucherType == JournalTypes.Contra)
            .WithErrorCode(VoucherErrors.SameBankAccount).WithMessage("Choose the account the money goes to.");
        RuleFor(v => v).Must(v => v.CounterBankAccountId != v.BankAccountId).When(v => v.VoucherType == JournalTypes.Contra).WithName("counterBankAccountId")
            .WithErrorCode(VoucherErrors.SameBankAccount).WithMessage("The two accounts of a contra voucher must differ.");
    }
}

/// <summary>Builds the header and lines (with the generated bank line) of a voucher draft; checks bank accounts and parties.</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class VoucherBuilder(IBankAccountRepository bankAccounts, IPartyRepository parties, IOptions<VoucherOptions> options)
{
    public async Task<(VoucherHeader Header, JournalDraft Draft)> BuildAsync(Guid organizationId, Guid unitId, VoucherInput input, CancellationToken cancellationToken)
    {
        var userLines = input.Lines ?? [];
        JournalRules.EnsureLineCount(userLines.Count, options.Value.MaxLines);
        var ids = new[] { input.BankAccountId, input.CounterBankAccountId ?? Guid.Empty }.Where(i => i != Guid.Empty).ToList();
        var accounts = await bankAccounts.GetManyAsync(organizationId, ids, cancellationToken);
        var bank = Require(accounts, input.BankAccountId, "bankAccountId");
        var counter = input.CounterBankAccountId is { } c ? Require(accounts, c, "counterBankAccountId") : null;
        await ControlAccountRules.EnsurePartiesExistAsync(organizationId, userLines.Select(l => l.PartyId).Append(input.PartyId), parties, cancellationToken);
        var header = new VoucherHeader(input.VoucherType, bank.Kind, bank.Id, counter?.Id, input.PartyId, input.Payee, input.InstrumentNo, input.InstrumentDate);
        var lines = userLines.Select(l => l.ToInput()).Concat(Generated(input, unitId, bank, counter)).ToList();
        return (header, new JournalDraft(input.JournalDate, unitId, input.Narration, lines));
    }

    /// <summary>Receipt: one debit to the bank account; Payment: one credit; Contra: credit the source, debit the destination.</summary>
    private static IEnumerable<JournalLineInput> Generated(VoucherInput input, Guid unitId, BankAccount bank, BankAccount? counter)
    {
        var userLines = input.Lines ?? [];
        switch (input.VoucherType)
        {
            case JournalTypes.Receipt when userLines.Sum(l => l.Credit) > 0:
                yield return new JournalLineInput(bank.LedgerAccountId, unitId, userLines.Sum(l => l.Credit), 0, $"Received into {bank.Name}", IsGenerated: true);
                break;
            case JournalTypes.Payment when userLines.Sum(l => l.Debit) > 0:
                yield return new JournalLineInput(bank.LedgerAccountId, unitId, 0, userLines.Sum(l => l.Debit), $"Paid from {bank.Name}", IsGenerated: true);
                break;
            case JournalTypes.Contra when counter is not null && input.Amount is > 0:
                yield return new JournalLineInput(bank.LedgerAccountId, unitId, 0, input.Amount.Value, $"Transfer to {counter.Name}", IsGenerated: true);
                yield return new JournalLineInput(counter.LedgerAccountId, unitId, input.Amount.Value, 0, $"Transfer from {bank.Name}", IsGenerated: true);
                break;
        }
    }

    private static BankAccount Require(IReadOnlyDictionary<Guid, BankAccount> accounts, Guid id, string field) =>
        accounts.GetValueOrDefault(id) is { } account
            ? account.Active ? account : throw PartyErrors.Invalid(BankAccountErrors.Inactive, field, $"Bank / cash account {account.Name} is inactive.")
            : throw PartyErrors.Invalid(BankAccountErrors.Unknown, field, "The bank / cash account does not exist in this company.");
}

/// <summary>Voucher checks at submit and posting (VoucherManagement.md §1.2), in addition to the journal checks.</summary>
public static class VoucherChecks
{
    public static async Task EnsureAsync(Journal journal, IReadOnlyDictionary<Guid, AccountFacts> facts, IBankAccountRepository bankAccounts, CancellationToken cancellationToken)
    {
        if (!journal.IsVoucher)
        {
            return;
        }

        var ids = new[] { journal.BankAccountId!.Value, journal.CounterBankAccountId ?? Guid.Empty }.Where(i => i != Guid.Empty).ToList();
        var accounts = await bankAccounts.GetManyAsync(journal.OrganizationId, ids, cancellationToken);
        if (ids.Any(id => accounts.GetValueOrDefault(id) is not { Active: true }))
        {
            throw new ConflictException(BankAccountErrors.Inactive, "A bank / cash account of this voucher is inactive or no longer exists.");
        }

        var user = journal.Lines.Where(l => !l.IsGenerated).ToList();
        if (user.FirstOrDefault(l => ControlKinds.IsMoneyKind(facts[l.LedgerAccountId].ControlKind)) is { } bankLine)
        {
            throw PartyErrors.Invalid(VoucherErrors.BankLineNotAllowed, "lines", $"Line {bankLine.LineNo}: bank and cash accounts are moved with a contra voucher, not as voucher lines.");
        }

        var generated = journal.Lines.Where(l => l.IsGenerated).ToList();
        var expected = journal.JournalType switch
        {
            JournalTypes.Receipt => generated.Count == 1 && generated[0].LedgerAccountId == accounts[journal.BankAccountId.Value].LedgerAccountId && generated[0].Debit == user.Sum(l => l.Credit) && user.All(l => l.Debit == 0),
            JournalTypes.Payment => generated.Count == 1 && generated[0].LedgerAccountId == accounts[journal.BankAccountId.Value].LedgerAccountId && generated[0].Credit == user.Sum(l => l.Debit) && user.All(l => l.Credit == 0),
            _ => generated.Count == 2 && user.Count == 0,
        };
        if (!expected)
        {
            throw PartyErrors.Invalid(VoucherErrors.GeneratedLineMismatch, "lines", "The bank / cash line does not match the voucher lines; open the voucher and save it again.");
        }
    }
}

public sealed record CreateVoucher(VoucherInput Voucher);

public sealed record UpdateVoucher(Guid Id, VoucherInput Voucher, uint RowVersion);

public sealed class CreateVoucherValidator : AbstractValidator<CreateVoucher>
{
    public CreateVoucherValidator() => RuleFor(c => c.Voucher).NotNull().SetValidator(new VoucherInputValidator());
}

public sealed class UpdateVoucherValidator : AbstractValidator<UpdateVoucher>
{
    public UpdateVoucherValidator() => RuleFor(c => c.Voucher).NotNull().SetValidator(new VoucherInputValidator());
}

public static class CreateVoucherHandler
{
    public static async Task<VoucherDto> Handle(CreateVoucher command, JournalWorkspace ws, VoucherBuilder builder, VoucherAllocations allocations, VoucherReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var input = command.Voucher;
        var unitId = input.OrganizationUnitId ?? company.Id;
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, (input.Lines ?? []).Select(l => l.OrganizationUnitId ?? unitId).Append(unitId));
        var (header, draft) = await builder.BuildAsync(company.Id, unitId, input, cancellationToken);
        var journal = Journal.CreateVoucher(company.Id, await ws.Repository.NextDraftNumberAsync(cancellationToken), JournalRules.BaseCurrency(company), header, draft);
        ws.Repository.Add(journal);
        ws.Repository.Add(journal.Created(ws.Actor, ws.Now));
        await allocations.SaveAsync(journal, input.Allocations ?? [], cancellationToken);
        await ws.Audit.RecordAsync(JournalRules.Audit("accounts.voucher.created", journal, $"{journal.JournalType} voucher {journal.DraftNumber} created.", null, VoucherReader.Snapshot(journal)), cancellationToken);
        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);
        return await reader.ReadAsync(journal, cancellationToken);
    }
}

public static class UpdateVoucherHandler
{
    public static async Task<VoucherDto> Handle(UpdateVoucher command, JournalWorkspace ws, VoucherBuilder builder, VoucherAllocations allocations, VoucherReader reader, CancellationToken cancellationToken)
    {
        var company = await ws.Guard.RequireActiveCompanyAsync(cancellationToken);
        var journal = await VoucherReader.RequireAsync(ws.Repository, company.Id, command.Id, cancellationToken);
        if (!journal.IsDraft)
        {
            throw new ConflictException(JournalErrors.NotEditable, $"Only drafts can be edited; this voucher is {journal.Status}.");
        }

        JournalRules.ExpectVersion(ws.Repository, journal, command.RowVersion);
        var input = command.Voucher;
        var unitId = input.OrganizationUnitId ?? company.Id;
        JournalRules.EnsureUnitsInScope(ws.DataScope, company.Id, (input.Lines ?? []).Select(l => l.OrganizationUnitId ?? unitId).Append(unitId));
        var (header, draft) = await builder.BuildAsync(company.Id, unitId, input, cancellationToken);
        var before = VoucherReader.Snapshot(journal);
        journal.ReplaceVoucher(header, draft);
        await allocations.SaveAsync(journal, input.Allocations ?? [], cancellationToken);
        var (previous, current) = AuditChanges.Diff(before, VoucherReader.Snapshot(journal));
        if (current is { Count: > 0 })
        {
            await ws.Audit.RecordAsync(JournalRules.Audit("accounts.voucher.updated", journal, $"{journal.JournalType} voucher {journal.DraftNumber} updated.", previous, current), cancellationToken);
        }

        await ws.UnitOfWork.SaveChangesAsync(cancellationToken);

        return await reader.ReadAsync(journal, cancellationToken);
    }
}

/// <summary>Filters of the voucher list (type required: the screen has one tab per type).</summary>
public sealed record VoucherCriteria(
    string? VoucherType = null,
    string? Search = null,
    string? Status = null,
    DateOnly? DateFrom = null,
    DateOnly? DateTo = null,
    Guid? BankAccountId = null,
    Guid? PartyId = null,
    Guid? OrganizationUnitId = null,
    string? SortBy = null,
    string? SortDirection = null)
{
    public JournalCriteria ToJournalCriteria() => new(Search, Status, null, DateFrom, DateTo, OrganizationUnitId, VoucherType, SortBy, SortDirection, BankAccountId, PartyId);
}

public sealed record SearchVouchers(VoucherCriteria Criteria, int PageNumber, int PageSize);

public sealed record ExportVouchers(VoucherCriteria Criteria);

public sealed record GetVoucher(Guid Id);

/// <summary>Checks that the id is a voucher of the company (voucher action endpoints reuse the journal use cases).</summary>
public sealed record EnsureVoucher(Guid Id);

public sealed record GetVoucherPrintData(Guid Id);

public sealed class VoucherCriteriaValidator : AbstractValidator<VoucherCriteria>
{
    public VoucherCriteriaValidator()
    {
        RuleFor(c => c.VoucherType).Must(t => t is not null && Journal.VoucherTypes.Contains(t)).WithErrorCode(VoucherErrors.TypeInvalid)
            .WithMessage($"Choose the voucher type: {string.Join(", ", Journal.VoucherTypes)}.");
        RuleFor(c => c.ToJournalCriteria()).SetValidator(new JournalCriteriaValidator());
    }
}

public sealed class SearchVouchersValidator : AbstractValidator<SearchVouchers>
{
    public SearchVouchersValidator()
    {
        RuleFor(q => q.Criteria).NotNull().SetValidator(new VoucherCriteriaValidator());
        RuleFor(q => q.PageNumber).ValidPageNumber();
        RuleFor(q => q.PageSize).ValidPageSize();
    }
}

public sealed class ExportVouchersValidator : AbstractValidator<ExportVouchers>
{
    public ExportVouchersValidator() => RuleFor(q => q.Criteria).NotNull().SetValidator(new VoucherCriteriaValidator());
}

public sealed record VoucherListItemDto(
    Guid Id,
    string VoucherType,
    string DraftNumber,
    string? Number,
    string Status,
    DateOnly JournalDate,
    Guid OrganizationUnitId,
    string? UnitCode,
    Guid BankAccountId,
    string? BankAccountName,
    Guid? CounterBankAccountId,
    string? CounterBankAccountName,
    Guid? PartyId,
    string? PartyName,
    string? Payee,
    string? InstrumentNo,
    string Narration,
    decimal Amount,
    string CurrencyCode,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    uint RowVersion,
    int AttachmentCount = 0);

public sealed record VoucherDto(
    JournalDto Journal,
    string VoucherType,
    string? VoucherMode,
    Guid BankAccountId,
    string? BankAccountName,
    Guid? CounterBankAccountId,
    string? CounterBankAccountName,
    Guid? PartyId,
    string? PartyCode,
    string? PartyName,
    string? Payee,
    string? InstrumentNo,
    DateOnly? InstrumentDate,
    decimal Amount,
    IReadOnlyList<VoucherProposalDto> Allocations);

public sealed record VoucherPrintLineDto(int LineNo, string? AccountCode, string? AccountName, string? PartyName, string? DocumentRef, string? Description, decimal Debit, decimal Credit, bool IsGenerated);

public sealed record VoucherPrintDto(
    string CompanyCode,
    string CompanyName,
    string VoucherType,
    string? Number,
    string DraftNumber,
    string Status,
    DateOnly JournalDate,
    string? BranchCode,
    string? BankAccountName,
    string? BankName,
    string? AccountNumberMasked,
    string? CounterBankAccountName,
    string? PartyName,
    string? Payee,
    string? InstrumentNo,
    DateOnly? InstrumentDate,
    string Narration,
    IReadOnlyList<VoucherPrintLineDto> Lines,
    decimal Amount,
    string CurrencyCode,
    string? PreparedBy,
    string? SubmittedBy,
    string? PostedBy,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? PostedAt);

/// <summary>Voucher DTOs on top of the journal reader (bank accounts and parties by name).</summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class VoucherReader(JournalReader journals, IBankAccountRepository bankAccounts, IPartyRepository parties, IUserNameResolver users, IUnitDirectory units, IAllocationRepository allocations, IAttachmentCountStore attachments)
{
    public static async Task<Journal> RequireAsync(IJournalRepository repository, Guid organizationId, Guid id, CancellationToken cancellationToken) =>
        await repository.GetAsync(organizationId, id, cancellationToken) is { IsVoucher: true } journal ? journal : throw new NotFoundException("Voucher", id);

    /// <summary>The voucher amount: the balanced total (= the generated bank line).</summary>
    public static decimal AmountOf(Journal journal) => journal.TotalDebit;

    public async Task<VoucherDto> ReadAsync(Journal journal, CancellationToken cancellationToken)
    {
        var dto = await journals.ReadAsync(journal, cancellationToken);
        var banks = await bankAccounts.GetManyAsync(journal.OrganizationId, new[] { journal.BankAccountId!.Value, journal.CounterBankAccountId ?? Guid.Empty }, cancellationToken);
        var party = journal.PartyId is { } p ? (await parties.GetManyAsync(journal.OrganizationId, [p], cancellationToken)).GetValueOrDefault(p) : null;
        return new VoucherDto(dto, journal.JournalType, journal.VoucherMode, journal.BankAccountId.Value, banks.GetValueOrDefault(journal.BankAccountId.Value)?.Name,
            journal.CounterBankAccountId, journal.CounterBankAccountId is { } c ? banks.GetValueOrDefault(c)?.Name : null, journal.PartyId, party?.Code, party?.Name,
            journal.Payee, journal.InstrumentNo, journal.InstrumentDate, AmountOf(journal),
            (await allocations.ProposalsAsync(journal.Id, cancellationToken)).Select(p => new VoucherProposalDto(p.OpenItemId, p.Amount)).ToList());
    }

    public async Task<IReadOnlyList<VoucherListItemDto>> ListItemsAsync(Guid organizationId, IReadOnlyList<Journal> vouchers, CancellationToken cancellationToken)
    {
        if (vouchers.Count == 0)
        {
            return [];
        }

        var banks = await bankAccounts.GetManyAsync(organizationId, vouchers.SelectMany(v => new[] { v.BankAccountId ?? Guid.Empty, v.CounterBankAccountId ?? Guid.Empty }).Distinct().ToList(), cancellationToken);
        var partyNames = await parties.GetManyAsync(organizationId, vouchers.Where(v => v.PartyId is not null).Select(v => v.PartyId!.Value).Distinct().ToList(), cancellationToken);
        var people = await users.ResolveAsync(organizationId, vouchers.Select(v => v.CreatedBy), cancellationToken);
        var unitNames = await units.NamesAsync(vouchers.Select(v => v.OrganizationUnitId).Distinct().ToList(), cancellationToken);
        var counts = await attachments.GetAsync(vouchers.Select(v => v.Id).ToList(), cancellationToken);
        return vouchers.Select(v => new VoucherListItemDto(v.Id, v.JournalType, v.DraftNumber, v.Number, v.Status, v.JournalDate, v.OrganizationUnitId,
            unitNames.TryGetValue(v.OrganizationUnitId, out var u) ? u.Code : null, v.BankAccountId ?? Guid.Empty, banks.GetValueOrDefault(v.BankAccountId ?? Guid.Empty)?.Name,
            v.CounterBankAccountId, v.CounterBankAccountId is { } c ? banks.GetValueOrDefault(c)?.Name : null, v.PartyId,
            v.PartyId is { } p ? partyNames.GetValueOrDefault(p)?.Name : null, v.Payee, v.InstrumentNo, v.Narration, v.TotalDebit, v.CurrencyCode,
            people.NameOf(v.CreatedBy), v.CreatedAt, v.RowVersion, counts.GetValueOrDefault(v.Id))).ToList();
    }

    public async Task<VoucherPrintDto> PrintAsync(Journal journal, AccountingOrganization company, CancellationToken cancellationToken)
    {
        var voucher = await ReadAsync(journal, cancellationToken);
        var dto = voucher.Journal;
        var bank = (await bankAccounts.GetManyAsync(journal.OrganizationId, [journal.BankAccountId!.Value], cancellationToken)).GetValueOrDefault(journal.BankAccountId.Value);
        var lines = dto.Lines.Select(l => new VoucherPrintLineDto(l.LineNo, l.AccountCode, l.AccountName, l.PartyName, l.DocumentRef, l.Description, l.Debit, l.Credit, l.IsGenerated)).ToList();
        return new VoucherPrintDto(company.Code, company.Name, journal.JournalType, journal.Number, journal.DraftNumber, journal.Status, journal.JournalDate, dto.UnitCode,
            bank?.Name, bank?.BankName, SensitiveValues.Mask(bank?.AccountNumber), voucher.CounterBankAccountName, voucher.PartyName, journal.Payee, journal.InstrumentNo,
            journal.InstrumentDate, journal.Narration, lines, voucher.Amount, journal.CurrencyCode, dto.CreatedByName, dto.SubmittedByName, dto.PostedByName, journal.ApprovedAt, journal.PostedAt);
    }

    public static Dictionary<string, object?> Snapshot(Journal journal)
    {
        var snapshot = JournalRules.Snapshot(journal);
        snapshot["voucherType"] = journal.JournalType;
        snapshot["bankAccountId"] = journal.BankAccountId;
        snapshot["counterBankAccountId"] = journal.CounterBankAccountId;
        snapshot["partyId"] = journal.PartyId;
        snapshot["payee"] = journal.Payee;
        snapshot["instrumentNo"] = journal.InstrumentNo;
        snapshot["instrumentDate"] = journal.InstrumentDate?.ToString("yyyy-MM-dd");
        return snapshot;
    }
}

public static class SearchVouchersHandler
{
    public static async Task<PagedResult<VoucherListItemDto>> Handle(SearchVouchers query, FinancialEntityGuard guard, IJournalRepository repository, VoucherReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var page = await repository.SearchAsync(query.Criteria.ToJournalCriteria().ToSearch(company.Id, query.PageNumber, query.PageSize), cancellationToken);
        return new PagedResult<VoucherListItemDto>(await reader.ListItemsAsync(company.Id, page.Items, cancellationToken), page.PageNumber, page.PageSize, page.TotalCount);
    }
}

public static class ExportVouchersHandler
{
    public static async Task<ExportResult<VoucherListItemDto>> Handle(
        ExportVouchers query, FinancialEntityGuard guard, IJournalRepository repository, VoucherReader reader, IAuditPublisher audit, IUnitOfWork unitOfWork,
        IOptions<ExportOptions> options, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var maxRows = options.Value.MaxRows;
        var criteria = query.Criteria.ToJournalCriteria();
        var page = await repository.SearchAsync(criteria.ToSearch(company.Id, 1, maxRows), cancellationToken);
        var rows = new PagedResult<VoucherListItemDto>(await reader.ListItemsAsync(company.Id, page.Items, cancellationToken), 1, maxRows, page.TotalCount);
        var result = ExportResult<VoucherListItemDto>.FromPage(rows, maxRows);
        await audit.RecordAsync(ListExportAudit.Entry(AuditCategories.Transaction, "accounts.voucher.exported", "Voucher", result, criteria.ToMetadata()), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return result;
    }
}

public static class GetVoucherHandler
{
    public static async Task<VoucherDto> Handle(GetVoucher query, FinancialEntityGuard guard, IJournalRepository repository, VoucherReader reader, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        return await reader.ReadAsync(await VoucherReader.RequireAsync(repository, company.Id, query.Id, cancellationToken), cancellationToken);
    }
}

public static class EnsureVoucherHandler
{
    public static async Task Handle(EnsureVoucher query, FinancialEntityGuard guard, IJournalRepository repository, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        _ = await VoucherReader.RequireAsync(repository, company.Id, query.Id, cancellationToken);
    }
}

/// <summary>Print data (client-side PDF, P2B-Q14); audited <c>accounts.voucher.printed</c>.</summary>
public static class GetVoucherPrintDataHandler
{
    public static async Task<VoucherPrintDto> Handle(
        GetVoucherPrintData query, FinancialEntityGuard guard, IJournalRepository repository, VoucherReader reader, IAuditPublisher audit, IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        var company = await guard.RequireCompanyAsync(cancellationToken);
        var journal = await VoucherReader.RequireAsync(repository, company.Id, query.Id, cancellationToken);
        var data = await reader.PrintAsync(journal, company, cancellationToken);
        await audit.RecordAsync(JournalRules.Audit("accounts.voucher.printed", journal, $"{journal.JournalType} voucher {journal.Number ?? journal.DraftNumber} printed."), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return data;
    }
}
