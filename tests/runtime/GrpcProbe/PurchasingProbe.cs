using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;

/// <summary>
/// Purchasing <c>DocumentOwner</c> and the Inventory lookups Purchasing uses (Phase 4 C5, PB-05 / PB-10).
/// <list type="bullet">
/// <item><c>dotnet run -- purchasing &lt;token-file&gt; &lt;bill-id&gt; &lt;action&gt; [address]</c> prints
/// owner=OK:&lt;allowed&gt;|&lt;reason&gt;|&lt;status&gt; for owner type <c>purchasing.bill</c>.</item>
/// <item><c>dotnet run -- purchasing-lookups &lt;token-file&gt; &lt;organization-id&gt; &lt;unit-id&gt; [address]</c> prints
/// purities=OK:&lt;count&gt; and locations=OK:&lt;count&gt; from <c>CategoryLookup.GetPurities / GetLocations</c>.</item>
/// </list>
/// A refusal prints &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;. Default addresses: Purchasing gRPC http://localhost:7232, Inventory gRPC http://localhost:7222.
/// </summary>
internal static class PurchasingProbe
{
    public static async Task Owner(string[] a)
    {
        var auth = Auth(a[0]);
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7232");
        var client = new DocumentOwner.DocumentOwnerClient(channel);
        await Print("owner", async () =>
        {
            var r = await client.CheckAccessAsync(new CheckAccessRequest { OwnerType = "purchasing.bill", OwnerId = a[1], Action = a[2] }, auth);
            return $"{r.Allowed}|{r.Reason}|{r.Status}";
        });
    }

    public static async Task Lookups(string[] a)
    {
        var auth = Auth(a[0]);
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7222");
        var client = new CategoryLookup.CategoryLookupClient(channel);
        await Print("purities", async () => (await client.GetPuritiesAsync(new GetPuritiesRequest { OrganizationId = a[1] }, auth)).Purities.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Print("locations", async () => (await client.GetLocationsAsync(new GetLocationsRequest { OrganizationId = a[1], UnitId = a[2] }, auth)).Locations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static Metadata Auth(string tokenFile) => new() { { "Authorization", $"Bearer {File.ReadAllText(tokenFile).Trim()}" } };

    private static async Task Print(string label, Func<Task<string>> call)
    {
        try
        {
            Console.WriteLine($"{label}=OK:{await call()}");
        }
        catch (RpcException ex)
        {
            Console.WriteLine($"{label}={ex.StatusCode}:{ex.Status.Detail}");
        }
    }
}
