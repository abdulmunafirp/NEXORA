using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nexora.AccountingEngine.Domain.Journals;
using Nexora.AccountingEngine.Domain.Organizations;
using Nexora.AccountingEngine.Domain.Parties;

namespace Nexora.AccountingEngine.Infrastructure.Persistence;

/// <summary>
/// Journals (Phase2A_Database_Design.md §4.3). Partial unique indexes, the pending-by-period index and the triggers are
/// created in the migration (raw SQL).
/// </summary>
internal sealed class JournalConfiguration : IEntityTypeConfiguration<Journal>
{
    public void Configure(EntityTypeBuilder<Journal> builder)
    {
        builder.ToTable("journals", t =>
        {
            t.HasCheckConstraint("ck_journals_status", "status IN ('Draft','Submitted','UnderApproval','Approved','Rejected','Cancelled','Posted','Reversed')");
            t.HasCheckConstraint("ck_journals_type", "journal_type IN ('General','Reversal','Receipt','Payment','Contra','Opening','Closing','Auto')");
            t.HasCheckConstraint("ck_journals_number_when_posted", "(number IS NOT NULL) = (status IN ('Posted','Reversed'))");
            t.HasCheckConstraint("ck_journals_rate", "exchange_rate > 0");
            t.HasCheckConstraint("ck_journals_totals", "total_debit >= 0 AND total_credit >= 0 AND base_total_debit >= 0 AND base_total_credit >= 0");
            t.HasCheckConstraint("ck_journals_balanced_when_posted", "status NOT IN ('Posted','Reversed') OR (total_debit = total_credit AND base_total_debit = base_total_credit AND base_total_debit > 0)");
            t.HasCheckConstraint("ck_journals_reversal_link", "(journal_type = 'Reversal') = (reversal_of_journal_id IS NOT NULL)");
            t.HasCheckConstraint("ck_journals_reversed_link", "(status = 'Reversed') = (reversed_by_journal_id IS NOT NULL)");
            t.HasCheckConstraint("ck_journals_voucher_bank", "journal_type NOT IN ('Receipt','Payment','Contra') OR bank_account_id IS NOT NULL");
            t.HasCheckConstraint("ck_journals_contra_counter", "(journal_type = 'Contra') = (counter_bank_account_id IS NOT NULL)");
            t.HasCheckConstraint("ck_journals_contra_accounts", "counter_bank_account_id IS NULL OR counter_bank_account_id <> bank_account_id");
        });
        builder.Property(j => j.VoucherMode).HasMaxLength(10);
        builder.Property(j => j.Payee).HasMaxLength(200);
        builder.Property(j => j.InstrumentNo).HasMaxLength(50);
        builder.HasOne<Domain.Banking.BankAccount>().WithMany().HasForeignKey(j => j.BankAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Domain.Banking.BankAccount>().WithMany().HasForeignKey(j => j.CounterBankAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Party>().WithMany().HasForeignKey(j => j.PartyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(j => new { j.OrganizationId, j.JournalType, j.JournalDate });
        builder.HasKey(j => j.Id);
        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.HasOne<AccountingOrganization>().WithMany().HasForeignKey(j => j.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(j => j.JournalType).HasMaxLength(30).IsRequired();
        builder.Property(j => j.Status).HasMaxLength(30).IsRequired();
        builder.Property(j => j.DraftNumber).HasMaxLength(30).IsRequired();
        builder.Property(j => j.Number).HasMaxLength(50);
        builder.Property(j => j.Narration).HasMaxLength(Journal.NarrationMaxLength).IsRequired();
        builder.Property(j => j.CurrencyCode).HasColumnType("char(3)").IsRequired();
        builder.Property(j => j.ExchangeRate).HasPrecision(19, 8);
        foreach (var amount in new[] { nameof(Journal.TotalDebit), nameof(Journal.TotalCredit), nameof(Journal.BaseTotalDebit), nameof(Journal.BaseTotalCredit) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(j => j.SourceModule).HasMaxLength(50).IsRequired();
        builder.Property(j => j.SourceDocumentType).HasMaxLength(50);
        builder.Property(j => j.SourceDocumentId).HasMaxLength(100);
        builder.Property(j => j.SubmittedBy).HasMaxLength(100);
        builder.Property(j => j.PostedBy).HasMaxLength(100);
        builder.Property(j => j.CancelReason).HasMaxLength(Journal.ReasonMaxLength);
        builder.Property(j => j.RejectionComment).HasMaxLength(JournalStatusChange.CommentMaxLength);
        builder.Property(j => j.ApprovedByUserIds).HasColumnType("uuid[]");
        builder.HasOne<Journal>().WithMany().HasForeignKey(j => j.CopiedFromJournalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(j => j.ReversalOfJournalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Journal>().WithMany().HasForeignKey(j => j.ReversedByJournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(j => j.RowVersion).IsRowVersion();
        // Lines are owned by the draft: replacing them deletes the old rows (EF side); the database FK stays RESTRICT.
        builder.HasMany(j => j.Lines).WithOne().HasForeignKey(l => l.JournalId).OnDelete(DeleteBehavior.ClientCascade);
        builder.Navigation(j => j.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(j => new { j.OrganizationId, j.JournalDate });
        builder.HasIndex(j => new { j.OrganizationId, j.Status });
        builder.HasIndex(j => j.SourceEventId, "ux_journals_source_event_id").IsUnique().HasFilter("source_event_id IS NOT NULL").HasDatabaseName("ux_journals_source_event_id");
        builder.HasIndex(j => j.OrganizationId, "ux_journals_opening_per_company").IsUnique()
            .HasFilter("journal_type = 'Opening' AND status NOT IN ('Cancelled','Rejected','Reversed')").HasDatabaseName("ux_journals_opening_per_company");
        builder.HasIndex(j => j.SubmissionId);
        builder.HasIndex(j => j.OrganizationUnitId);
        builder.HasIndex(j => j.CreatedBy);
        builder.Property(j => j.CreatedAt).IsRequired();
        builder.Property(j => j.CreatedBy).HasMaxLength(100);
        builder.Property(j => j.ModifiedBy).HasMaxLength(100);
    }
}

internal sealed class JournalLineConfiguration : IEntityTypeConfiguration<JournalLine>
{
    public void Configure(EntityTypeBuilder<JournalLine> builder)
    {
        builder.ToTable("journal_lines", t =>
        {
            t.HasCheckConstraint("ck_journal_lines_line_no", "line_no >= 1");
            t.HasCheckConstraint("ck_journal_lines_one_side", "debit >= 0 AND credit >= 0 AND ((debit = 0) <> (credit = 0))");
            t.HasCheckConstraint("ck_journal_lines_base_one_side", "base_debit >= 0 AND base_credit >= 0 AND ((base_debit = 0) <> (base_credit = 0))");
            t.HasCheckConstraint("ck_journal_lines_due_date", "due_date IS NULL OR document_date IS NULL OR due_date >= document_date");
        });
        builder.HasOne<Party>().WithMany().HasForeignKey(l => l.PartyId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(l => l.DocumentRef).HasMaxLength(50);
        builder.HasIndex(l => l.PartyId).HasFilter("party_id IS NOT NULL");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Id).ValueGeneratedNever();
        foreach (var amount in new[] { nameof(JournalLine.Debit), nameof(JournalLine.Credit), nameof(JournalLine.BaseDebit), nameof(JournalLine.BaseCredit) })
        {
            builder.Property(amount).HasPrecision(19, 4);
        }

        builder.Property(l => l.Description).HasMaxLength(JournalLine.DescriptionMaxLength);
        builder.HasIndex(l => new { l.JournalId, l.LineNo }).IsUnique();
        builder.HasIndex(l => l.LedgerAccountId);
    }
}

/// <summary>Append-only status history (trigger in the migration).</summary>
internal sealed class JournalStatusChangeConfiguration : IEntityTypeConfiguration<JournalStatusChange>
{
    public void Configure(EntityTypeBuilder<JournalStatusChange> builder)
    {
        builder.ToTable("journal_status_history");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever();
        builder.HasOne<Journal>().WithMany().HasForeignKey(h => h.JournalId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(h => h.FromStatus).HasMaxLength(30);
        builder.Property(h => h.ToStatus).HasMaxLength(30).IsRequired();
        builder.Property(h => h.Comment).HasMaxLength(JournalStatusChange.CommentMaxLength);
        builder.Property(h => h.ChangedBy).HasMaxLength(100).IsRequired();
        builder.HasIndex(h => new { h.JournalId, h.ChangedAt });
    }
}

/// <summary>Phase 3 C9 (M10): attachment counts, separate from the journal row.</summary>
internal sealed class JournalAttachmentCountConfiguration : IEntityTypeConfiguration<JournalAttachmentCount>
{
    public void Configure(EntityTypeBuilder<JournalAttachmentCount> builder)
    {
        builder.ToTable("journal_attachment_counts");
        builder.HasKey(c => c.JournalId);
        builder.Property(c => c.JournalId).ValueGeneratedNever();
    }
}
