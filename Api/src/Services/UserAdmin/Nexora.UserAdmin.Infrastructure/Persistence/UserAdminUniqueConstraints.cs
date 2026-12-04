using Nexora.BuildingBlocks.Infrastructure.Persistence;

namespace Nexora.UserAdmin.Infrastructure.Persistence;

/// <summary>
/// Error codes for the unique indexes of the User Administration database (see <see cref="UniqueViolations"/>): the
/// same codes the handlers' own duplicate checks use, so a duplicate created by a concurrent request answers 409 with
/// the usual code instead of a 500. Index names come from the migrations (EF names <c>ix_*</c>, raw SQL <c>ux_*</c>).
/// </summary>
internal static class UserAdminUniqueConstraints
{
    public static void Register()
    {
        UniqueViolations.Register("ix_users_username", "user.username_duplicate", "A user with this username already exists.");
        UniqueViolations.Register("ux_users_email_lower", "user.email_duplicate", "A user with this email address already exists.");
        UniqueViolations.Register("ux_roles_code_ci", "role.code_duplicate", "A role with this code already exists (codes are compared ignoring case).");
        UniqueViolations.Register("ux_roles_name_lower", "role.name_duplicate", "A role with this name already exists.");
        UniqueViolations.Register("ux_organization_units_code_ci", "organization.code_duplicate", "An organisation unit with this code already exists (codes are compared ignoring case).");
        UniqueViolations.Register("ux_organization_unit_types_code_ci", "organization.type_code_duplicate", "A unit type with this code already exists (codes are compared ignoring case).");
        UniqueViolations.Register("ux_menu_items_code_ci", "menu.code_duplicate", "A menu item with this code already exists (codes are compared ignoring case).");
        UniqueViolations.Register("ix_organization_unit_addresses_organization_unit_id_address_ty", "address.type_duplicate", "Each address type may be used only once per unit.");
    }
}
