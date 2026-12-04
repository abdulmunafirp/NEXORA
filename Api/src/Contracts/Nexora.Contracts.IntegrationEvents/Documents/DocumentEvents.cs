namespace Nexora.Contracts.IntegrationEvents.Documents;

/// <summary>
/// Published by the Document service when a file was attached to an owner (Phase 3 C9, DocumentManagement.md §1.3).
/// The Engine counts the attachments of a journal from it. <c>OrganizationId</c> is the owner's company.
/// </summary>
/// <param name="DocumentId">The document.</param>
/// <param name="OwnerType">Owner type, e.g. <c>accounts.journal</c>.</param>
/// <param name="OwnerId">The owner (journal id).</param>
/// <param name="FileName">Sanitised file name (display only).</param>
public sealed record DocumentAttachedV1(Guid DocumentId, string OwnerType, Guid OwnerId, string FileName) : IntegrationEvent;

/// <summary>Published by the Document service when an attachment was removed (owner still Draft).</summary>
/// <param name="DocumentId">The document.</param>
/// <param name="OwnerType">Owner type.</param>
/// <param name="OwnerId">The owner.</param>
public sealed record DocumentRemovedV1(Guid DocumentId, string OwnerType, Guid OwnerId) : IntegrationEvent;