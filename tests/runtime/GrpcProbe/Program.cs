// NEXORA runtime test helper: calls internal gRPC contracts and prints one result line per case.
// Sample (P5):          dotnet run -- <token-file> <existing-item-id> [address]
// Organisation (OR-09): dotnet run -- organization <token-file> <company-id> <assigned-user-id> <non-financial-unit-id> [address]
using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Sample.V1;
using Nexora.Contracts.Protos.UserAdmin.V1;

if (args.Length > 0 && args[0] == "organization")
{
    await ProbeOrganizations(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "permissions")
{
    await ProbePermissions(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "approvers")
{
    await ProbeApproverCheck(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "datascope")
{
    await ProbeDataScope(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "settings")
{
    await SettingsProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "accounts")
{
    await AccountLookupProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "resolve")
{
    await MappingResolverProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "feed")
{
    await LedgerFeedProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "directory")
{
    await UserDirectoryProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "parties")
{
    await PartyLookupProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "party-switch")
{
    await PartySwitchProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "tax")
{
    await TaxServiceProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "rates")
{
    await InventoryProbe.Rates(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "rate-lock")
{
    await InventoryProbe.RateLock(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "stock")
{
    await InventoryProbe.Stock(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "stock-return")
{
    await InventoryProbe.StockReturn(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "categories")
{
    await InventoryProbe.Categories(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "purchasing")
{
    await PurchasingProbe.Owner(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "purchasing-lookups")
{
    await PurchasingProbe.Lookups(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "payables")
{
    await PayablesProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "recon")
{
    await ReconciliationProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "opfeed")
{
    await ReportingFeedProbe.Run(args[1..]);
    return;
}

if (args.Length > 0 && args[0] == "periods")
{
    await PeriodServiceProbe.Run(args[1..]);
    return;
}

// Data scope (DS-06): dotnet run -- datascope <token-file> <own-user-id> <organization-id> <other-user-id> <unassigned-org-id> [address]
// Prints <label>=OK:<granted>:<allUnits>:<unit ids joined by ','>:<ownOnly>:<assignedOnly>:<systemAdministrator> or <label>=<status code>.
static async Task ProbeDataScope(string[] a)
{
    var token = File.ReadAllText(a[0]).Trim();
    string userId = a[1], organizationId = a[2], otherUserId = a[3], unassignedOrgId = a[4];
    using var channel = GrpcChannel.ForAddress(a.Length > 5 ? a[5] : "http://localhost:7122");
    var client = new PermissionService.PermissionServiceClient(channel);
    var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
    async Task Run(string label, string user, string organization, Metadata? headers)
    {
        try
        {
            var r = await client.GetDataScopeAsync(new GetDataScopeRequest { UserId = user, OrganizationId = organization }, headers);
            Console.WriteLine($"{label}=OK:{r.Granted}:{r.AllUnits}:{string.Join(",", r.UnitIds)}:{r.OwnOnly}:{r.AssignedOnly}:{r.SystemAdministrator}");
        }
        catch (RpcException ex)
        {
            Console.WriteLine($"{label}={ex.StatusCode}");
        }
    }

    await Run("own", userId, organizationId, auth);
    await Run("unassigned-org", userId, unassignedOrgId, auth);
    await Run("other-user", otherUserId, organizationId, auth);
    await Run("anonymous", userId, organizationId, null);
}

// ApproverCheck (RS-15, C3 follow-up): dotnet run -- approvers <token-file> <organization-id> <user-id> [address]
// Prints list-roles=OK:<count> / user-roles=OK:<count> / anonymous=OK:<count>, or <label>=<status code>.
static async Task ProbeApproverCheck(string[] a)
{
    var token = File.ReadAllText(a[0]).Trim();
    string organizationId = a[1], userId = a[2];
    using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7122");
    var client = new Nexora.Contracts.Protos.Workflow.V1.ApproverCheck.ApproverCheckClient(channel);
    var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
    async Task Run(string label, Func<Task<int>> call)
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

    await Run("list-roles", async () => (await client.ListRolesAsync(new Nexora.Contracts.Protos.Workflow.V1.ListRolesRequest { OrganizationId = organizationId }, auth)).Roles.Count);
    await Run("user-roles", async () => (await client.GetUserRolesAsync(new Nexora.Contracts.Protos.Workflow.V1.GetUserRolesRequest { UserId = userId, OrganizationId = organizationId }, auth)).RoleIds.Count);
    await Run("anonymous", async () => (await client.ListRolesAsync(new Nexora.Contracts.Protos.Workflow.V1.ListRolesRequest { OrganizationId = organizationId })).Roles.Count);
}

// Permissions (AZ-09): dotnet run -- permissions <token-file> <own-user-id> <organization-id> <other-user-id> [address]
static async Task ProbePermissions(string[] a)
{
    var token = File.ReadAllText(a[0]).Trim();
    string userId = a[1], organizationId = a[2], otherUserId = a[3];
    using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : "http://localhost:7122");
    var client = new PermissionService.PermissionServiceClient(channel);
    var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
    async Task Run(string label, string user, Metadata? headers)
    {
        try
        {
            var reply = await client.GetEffectivePermissionsAsync(new GetEffectivePermissionsRequest { UserId = user, OrganizationId = organizationId }, headers);
            Console.WriteLine($"{label}=OK:{reply.PermissionKeys.Count}:{string.Join(",", reply.PermissionKeys.Take(3))}");
        }
        catch (RpcException ex)
        {
            Console.WriteLine($"{label}={ex.StatusCode}");
        }
    }

    await Run("own", userId, auth);
    await Run("other-user", otherUserId, auth);
    await Run("anonymous", userId, null);
    await Run("invalid", "not-a-guid", auth);
}

var token = File.ReadAllText(args[0]).Trim();
var address = args.Length > 2 ? args[2] : "http://localhost:7102";
using var channel = GrpcChannel.ForAddress(address);
var client = new SampleItems.SampleItemsClient(channel);
var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

await Probe("existing", args[1], auth);
await Probe("unknown", Guid.NewGuid().ToString(), auth);
await Probe("invalid", "not-a-guid", auth);
await Probe("anonymous", args[1], null);

async Task Probe(string label, string id, Metadata? headers)
{
    try
    {
        var reply = await client.GetSampleItemAsync(new GetSampleItemRequest { Id = id }, headers);
        Console.WriteLine($"{label}=OK:{reply.Id}");
    }
    catch (RpcException ex)
    {
        Console.WriteLine($"{label}={ex.StatusCode}");
    }
}

static async Task ProbeOrganizations(string[] a)
{
    var token = File.ReadAllText(a[0]).Trim();
    string companyId = a[1], userId = a[2], nonFinancialId = a[3];
    using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : "http://localhost:7122");
    var client = new OrganizationService.OrganizationServiceClient(channel);
    var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

    await Run("get", async () =>
    {
        var r = await client.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = companyId }, auth);
        return $"{r.Code}:{r.TypeCode}:{r.IsFinancialEntity}:{r.BaseCurrencyCode}:{r.Depth}";
    });
    await Run("get-unknown", async () => (await client.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = Guid.NewGuid().ToString() }, auth)).Code);
    await Run("get-invalid", async () => (await client.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = "x" }, auth)).Code);
    await Run("get-anonymous", async () => (await client.GetOrganizationAsync(new GetOrganizationRequest { OrganizationId = companyId })).Code);
    await Run("descendants", async () =>
    {
        var r = await client.GetDescendantsAsync(new GetDescendantsRequest { OrganizationId = companyId, IncludeInactive = true }, auth);
        return string.Join(",", r.Units.Select(u => u.Code));
    });
    await Run("descendants-active", async () =>
    {
        var r = await client.GetDescendantsAsync(new GetDescendantsRequest { OrganizationId = companyId, IncludeInactive = false }, auth);
        return string.Join(",", r.Units.Select(u => u.Code));
    });
    await Run("assigned", async () => (await client.IsUserAssignedAsync(new IsUserAssignedRequest { UserId = userId, OrganizationId = companyId }, auth)).Assigned.ToString());
    await Run("assigned-non-financial", async () => (await client.IsUserAssignedAsync(new IsUserAssignedRequest { UserId = userId, OrganizationId = nonFinancialId }, auth)).Assigned.ToString());
    await Run("assigned-unknown-user", async () => (await client.IsUserAssignedAsync(new IsUserAssignedRequest { UserId = Guid.NewGuid().ToString(), OrganizationId = companyId }, auth)).Assigned.ToString());

    static async Task Run(string label, Func<Task<string>> call)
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
