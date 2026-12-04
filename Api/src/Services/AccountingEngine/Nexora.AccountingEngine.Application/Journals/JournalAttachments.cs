using Nexora.AccountingEngine.Domain.Journals;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.Contracts.IntegrationEvents.Documents;

namespace Nexora.AccountingEngine.Application.Journals;

/// <summary>Owner type of journal and voucher attachments (vouchers are journals).</summary>
public static class AttachmentOwners
{
    public const string Journal = "accounts.journal";
}

/// <summary>Actions the Document service asks about (DocumentManagement.md §1.2).</summary>
public static class AttachmentActions
{
    public const string View = "View";
    public const string Attach = "Attach";
    public const string Remove = "Remove";
}

/// <summary>The journal facts an attachment decision needs, read in the caller's data scope.</summary>
public sealed record JournalAccessFacts(Guid OrganizationId, Guid UnitId, string JournalType, string Status);

/// <summary>Facts of a journal of the caller's company; <see cref="JournalAccessLookup.Facts"/> null when it does not exist or is outside the caller's scope.</summary>
public sealed record GetJournalAccessFacts(Guid JournalId);

/// <summary>Answer of <see cref="GetJournalAccessFacts"/> (a message answer is never null).</summary>
public sealed record JournalAccessLookup(JournalAccessFacts? Facts);

public static class GetJournalAccessFactsHandler
{
    public static async Task<JournalAccessLookup> Handle(GetJournalAccessFacts query, IJournalRepository repository, ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var organizationId = currentUser.OrganizationId ?? throw new ForbiddenAccessException("The access token has no active organisation.");
        var journal = await repository.GetAsync(organizationId, query.JournalId, cancellationToken);
        return new JournalAccessLookup(journal is null ? null : new JournalAccessFacts(journal.OrganizationId, journal.OrganizationUnitId, journal.JournalType, journal.Status));
    }
}

/// <summary>
/// Phase 3 C9 (M7, M8; DocumentManagement.md §1.2): view with the view permission of the journal's kind; attach before
/// posting with its edit permission, after posting with <c>accounts.journal.attach</c>, never on a cancelled journal;
/// remove only while Draft with the edit permission. Vouchers use the voucher keys, the opening journal the opening keys.
/// </summary>
public static class AttachmentAccessPolicy
{
    public const string AttachKey = "accounts.journal.attach";

    private static readonly HashSet<string> BeforePosting = [JournalStatuses.Draft, JournalStatuses.Submitted, JournalStatuses.UnderApproval, JournalStatuses.Approved, JournalStatuses.Rejected];

    private static readonly HashSet<string> AfterPosting = [JournalStatuses.Posted, JournalStatuses.Reversed];

    /// <summary>View and edit keys of the journal's kind.</summary>
    public static (string View, string Edit) KeysFor(string journalType) => journalType switch
    {
        JournalTypes.Receipt or JournalTypes.Payment or JournalTypes.Contra => ("accounts.voucher.view", "accounts.voucher.edit"),
        JournalTypes.Opening => ("accounts.opening.view", "accounts.opening.edit"),
        _ => ("accounts.journal.view", "accounts.journal.edit"),
    };

    /// <summary>The permission the action needs for the journal now (null: not allowed in this status whatever the permission).</summary>
    public static string? RequiredKey(JournalAccessFacts facts, string action)
    {
        var (view, edit) = KeysFor(facts.JournalType);
        return action switch
        {
            AttachmentActions.View => view,
            AttachmentActions.Attach when BeforePosting.Contains(facts.Status) => edit,
            AttachmentActions.Attach when AfterPosting.Contains(facts.Status) => AttachKey,
            AttachmentActions.Remove when facts.Status == JournalStatuses.Draft => edit,
            _ => null,
        };
    }

    public static string StatusMessage(JournalAccessFacts facts, string action) => action == AttachmentActions.Remove
        ? $"Attachments can only be removed while the journal is a draft (it is {facts.Status})."
        : $"Attachments cannot be added to a {facts.Status.ToLowerInvariant()} journal.";
}

/// <summary>Attachment counts of journals (M10).</summary>
public interface IAttachmentCountStore
{
    Task<IReadOnlyDictionary<Guid, int>> GetAsync(IReadOnlyCollection<Guid> journalIds, CancellationToken cancellationToken);

    Task<JournalAttachmentCount?> FindAsync(Guid journalId, CancellationToken cancellationToken);

    void Add(JournalAttachmentCount count);
}

/// <summary>Counts from the Document service's events; idempotent per event; other owner types ignored.</summary>
public sealed class AttachmentCountUpdater(IAttachmentCountStore store, IProcessedEventStore processed, IUnitOfWork unitOfWork, TimeProvider time)
{
    public async Task ApplyAsync(Guid eventId, string consumer, string ownerType, Guid ownerId, int delta, CancellationToken cancellationToken)
    {
        if (ownerType != AttachmentOwners.Journal || await processed.HasBeenProcessedAsync(eventId, consumer, cancellationToken))
        {
            return;
        }

        var row = await store.FindAsync(ownerId, cancellationToken);
        if (row is null)
        {
            row = new JournalAttachmentCount(ownerId);
            store.Add(row);
        }

        row.Add(delta, time.GetUtcNow());
        processed.MarkProcessed(eventId, consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}

public sealed class DocumentAttachedHandler(AttachmentCountUpdater updater)
{
    public Task Handle(DocumentAttachedV1 attached, CancellationToken cancellationToken) =>
        updater.ApplyAsync(attached.EventId, "engine.document-attached", attached.OwnerType, attached.OwnerId, 1, cancellationToken);
}

public sealed class DocumentRemovedHandler(AttachmentCountUpdater updater)
{
    public Task Handle(DocumentRemovedV1 removed, CancellationToken cancellationToken) =>
        updater.ApplyAsync(removed.EventId, "engine.document-removed", removed.OwnerType, removed.OwnerId, -1, cancellationToken);
}
