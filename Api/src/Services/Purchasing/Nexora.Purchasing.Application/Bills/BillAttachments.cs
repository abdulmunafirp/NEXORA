using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Domain;
using Nexora.Purchasing.Application.Organizations;
using Nexora.Purchasing.Domain.Bills;

namespace Nexora.Purchasing.Application.Bills;

/// <summary>The bill facts the Document service's access check needs, read in the caller's branch scope.</summary>
public sealed record GetBillAccessFacts(Guid Id);

public sealed record BillAccessFacts(Guid OrganizationId, Guid UnitId, string Status);

/// <summary>Wrapper so a bill outside the scope answers "no facts" rather than an exception.</summary>
public sealed record BillAccessLookup(BillAccessFacts? Facts);

public static class BillAttachmentActions
{
    public const string View = "View";
    public const string Attach = "Attach";
    public const string Remove = "Remove";

    public static bool IsKnown(string action) => action is View or Attach or Remove;
}

/// <summary>
/// SupplierBills.md §1.6: view needs <c>purchasing.bill.view</c>; attach needs <c>purchasing.bill.create</c> while Draft or
/// Submitted and <c>purchasing.bill.post</c> after posting; remove needs <c>purchasing.bill.create</c> while Draft only.
/// </summary>
public static class BillAttachmentPolicy
{
    /// <summary>The permission the action needs in this status, or null when the status does not allow it.</summary>
    public static string? RequiredKey(string status, string action) => action switch
    {
        BillAttachmentActions.View => PurchasingPermissions.BillView,
        BillAttachmentActions.Attach when status is BillStatuses.Draft or BillStatuses.Submitted => PurchasingPermissions.BillCreate,
        BillAttachmentActions.Attach when status == BillStatuses.Posted => PurchasingPermissions.BillPost,
        BillAttachmentActions.Remove when status == BillStatuses.Draft => PurchasingPermissions.BillCreate,
        _ => null,
    };

    public static string StatusMessage(string status, string action) => action == BillAttachmentActions.Remove
        ? $"Attachments can be removed only while the bill is a draft (it is {status})."
        : $"Attachments cannot be added to a {status} bill.";
}

public static class BillAccessHandler
{
    public static async Task<BillAccessLookup> Handle(GetBillAccessFacts query, CompanyGuard guard, IBillRepository bills, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Domain.Organizations.PurchasingOrganization company;
        try
        {
            company = await guard.RequireCompanyAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenAccessException or DomainException)
        {
            return new BillAccessLookup(null);
        }

        var bill = await bills.GetAsync(company.Id, query.Id, cancellationToken);
        return new BillAccessLookup(bill is null ? null : new BillAccessFacts(bill.OrganizationId, bill.OrganizationUnitId, bill.Status));
    }
}
