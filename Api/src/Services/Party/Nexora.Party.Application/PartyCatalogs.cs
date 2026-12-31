using Nexora.Contracts.IntegrationEvents.Authorization;
using Nexora.Contracts.IntegrationEvents.Configuration;
using Nexora.Party.Domain.Parties;

namespace Nexora.Party.Application;

/// <summary>Permission keys of the Party service (PartyMaster.md §1.11).</summary>
public static class PartyPermissions
{
    public const string CustomerView = "parties.customer.view";
    public const string CustomerCreate = "parties.customer.create";
    public const string CustomerEdit = "parties.customer.edit";
    public const string CustomerDeactivate = "parties.customer.deactivate";
    public const string CustomerExport = "parties.customer.export";
    public const string SupplierView = "parties.supplier.view";
    public const string SupplierCreate = "parties.supplier.create";
    public const string SupplierEdit = "parties.supplier.edit";
    public const string SupplierDeactivate = "parties.supplier.deactivate";
    public const string SupplierExport = "parties.supplier.export";
    public const string TaxIdReveal = "parties.taxid.reveal";
    public const string KycView = "parties.kyc.view";
    public const string KycEdit = "parties.kyc.edit";
    public const string MigrationRun = "parties.migration.run";
    public const string Lookup = "parties.party.lookup";

    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(CustomerView, "View customers."),
        new(CustomerCreate, "Create customers (and walk-in customers)."),
        new(CustomerEdit, "Edit customers."),
        new(CustomerDeactivate, "Deactivate and reactivate customers."),
        new(CustomerExport, "Export the customer list (tax ids masked)."),
        new(SupplierView, "View suppliers and karigars."),
        new(SupplierCreate, "Create suppliers and karigars."),
        new(SupplierEdit, "Edit suppliers and karigars."),
        new(SupplierDeactivate, "Deactivate and reactivate suppliers and karigars."),
        new(SupplierExport, "Export the supplier list (tax ids masked)."),
        new(TaxIdReveal, "Show the full GSTIN, PAN and other tax id of a party (audited)."),
        new(KycView, "View KYC records of parties (numbers masked)."),
        new(KycEdit, "Add, replace and verify KYC records; reveal a KYC number (audited)."),
        new(MigrationRun, "Run and view the migration of Phase 2B parties from the Accounting Engine."),
        new(Lookup, "Look up parties from other services (held by service identities; refused for user tokens)."),
        new("platform.dead-letter.view", "View failed messages (dead letters) of the service."),
        new("platform.dead-letter.replay", "Replay a failed message (dead letter) of the service."),
    ];

    /// <summary>The permission of an action for one side (<c>Customer</c> / <c>Supplier</c>).</summary>
    public static string For(string side, string action) => $"parties.{(side == PartyTypes.Supplier ? "supplier" : "customer")}.{action}";

    /// <summary>The sides a party type needs (both for <c>Both</c>).</summary>
    public static IReadOnlyList<string> Sides(string partyType) => partyType switch
    {
        PartyTypes.Both => [PartyTypes.Customer, PartyTypes.Supplier],
        PartyTypes.Supplier => [PartyTypes.Supplier],
        _ => [PartyTypes.Customer],
    };
}

/// <summary>Business settings of the Party service (PartyMaster.md §1.11).</summary>
public static class PartySettingCatalog
{
    public const string ServiceName = "nexora-party";
    public const string CodeModeKey = "parties.code.mode";
    public const string CustomerFormatKey = "numbering.party.customer.format";
    public const string SupplierFormatKey = "numbering.party.supplier.format";
    public const string GstinRequiredKey = "parties.gstin.required-for-registered";
    public const string KycIndependentKey = "parties.kyc.independent-verification";

    public static IReadOnlyList<SettingDeclaration> Definitions { get; } =
    [
        new(CodeModeKey, "Enum", "\"Auto\"", """{"values":["Auto","Manual"]}""", true, true,
            "Party codes: Auto generates a code when none is typed (a typed code is still accepted); Manual requires a typed code."),
        new(CustomerFormatKey, "NumberingFormat", "\"C-{SEQ:5}\"", null, true, true,
            "Format of generated customer codes (also used for parties that are both). Tokens: {YYYY} {MM} and exactly one {SEQ:n}; the result must be a valid code (letters, digits, '.', '-', '_')."),
        new(SupplierFormatKey, "NumberingFormat", "\"S-{SEQ:5}\"", null, true, true,
            "Format of generated supplier and karigar codes. Tokens: {YYYY} {MM} and exactly one {SEQ:n}."),
        new(GstinRequiredKey, "Boolean", "true", null, true, true,
            "Registered and composition parties must have a GSTIN."),
        new(KycIndependentKey, "Boolean", "false", null, true, true,
            "A KYC record must be verified by a different user than the one who recorded it."),
    ];
}
