using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.UserAdmin.V1;

// Phase 3 C7 (NT-02): dotnet run -- directory <token-file> <organization-id> <role-id> <permission-key> [address]
// Prints roles=OK:<ids joined by ','>, permission=OK:<ids>, contacts=OK:<count>:<isLast>, or <label>=<status code>.
internal static class UserDirectoryProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], roleId = a[2], permission = a[3];
        using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : "http://localhost:7122");
        var client = new UserDirectory.UserDirectoryClient(channel);
        var headers = new Metadata { { "Authorization", $"Bearer {token}" } };
        await Print("roles", async () => string.Join(',', (await client.ListRoleHoldersAsync(new ListRoleHoldersRequest { OrganizationId = organizationId, RoleId = roleId }, headers)).UserIds));
        await Print("permission", async () => string.Join(',', (await client.ListUsersWithPermissionAsync(new ListUsersWithPermissionRequest { OrganizationId = organizationId, PermissionKey = permission }, headers)).UserIds));
        await Print("contacts", async () =>
        {
            var reply = await client.ListContactsAsync(new ListContactsRequest { Limit = 500 }, headers);
            return $"{reply.Contacts.Count}:{reply.IsLast}";
        });
    }

    private static async Task Print(string label, Func<Task<string>> call)
    {
        try
        {
            Console.WriteLine($"{label}=OK:{await call()}");
        }
        catch (RpcException ex)
        {
            Console.WriteLine($"{label}={ex.StatusCode}");
        }
    }
}