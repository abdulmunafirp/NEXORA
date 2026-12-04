using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Configuration <c>AccountLookup</c> (AC tests, Phase 2A C2):
/// dotnet run -- accounts &lt;token-file&gt; &lt;organization-id&gt; &lt;other-organization-id&gt; &lt;comma-separated account ids&gt; [address]
/// Prints accounts=OK:&lt;id|found|code|active|postingAllowed|type|normal|control&gt;;... , chart=OK:&lt;groups&gt;:&lt;accounts&gt;,
/// other-org=&lt;status&gt;, anonymous=&lt;status&gt;.
/// </summary>
internal static class AccountLookupProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], otherOrganizationId = a[2];
        var ids = a[3].Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : "http://localhost:7152");
        var client = new AccountLookup.AccountLookupClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        await Print("accounts", async () =>
        {
            var request = new GetAccountsRequest { OrganizationId = organizationId };
            request.AccountIds.AddRange(ids);
            var reply = await client.GetAccountsAsync(request, auth);
            return string.Join(";", reply.Accounts.Select(f => $"{f.Id}|{f.Found}|{f.Code}|{f.Active}|{f.IsPostingAllowed}|{f.AccountTypeCode}|{f.NormalBalance}|{f.ControlKind}"));
        });
        await Print("chart", async () =>
        {
            var reply = await client.GetChartAsync(new GetChartRequest { OrganizationId = organizationId }, auth);
            return $"{reply.Groups.Count}:{reply.Accounts.Count}";
        });
        await Print("other-org", async () => (await client.GetChartAsync(new GetChartRequest { OrganizationId = otherOrganizationId }, auth)).Groups.Count.ToString());
        await Print("anonymous", async () => (await client.GetChartAsync(new GetChartRequest { OrganizationId = organizationId })).Groups.Count.ToString());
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
