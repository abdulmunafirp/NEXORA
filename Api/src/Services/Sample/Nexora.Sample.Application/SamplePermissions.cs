using Nexora.Contracts.IntegrationEvents.Authorization;

namespace Nexora.Sample.Application;

/// <summary>
/// Permission keys declared by the Sample service (<c>{module}.{resource}.{action}</c>), registered with User
/// Administration at startup (RolePermissionManagement.md §1.1).
/// </summary>
public static class SamplePermissions
{
    public const string ViewItems = "sample.item.view";
    public const string CreateItems = "sample.item.create";
    public const string HarnessPublish = "sample.harness.publish";

    public static IReadOnlyList<string> All { get; } = [ViewItems, CreateItems];

    /// <summary>The service's permission catalogue.</summary>
    public static IReadOnlyList<PermissionDeclaration> Catalog { get; } =
    [
        new(ViewItems, "View sample items."),
        new(CreateItems, "Create sample items."),
        new(HarnessPublish, "Publish accounting test events (Development harness only)."),
    ];
}
