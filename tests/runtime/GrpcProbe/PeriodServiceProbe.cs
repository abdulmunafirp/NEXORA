using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Configuration <c>PeriodService</c> (AC tests, Phase 2A C3):
/// dotnet run -- periods &lt;token-file&gt; &lt;organization-id&gt; &lt;other-organization-id&gt; &lt;date&gt; &lt;uncovered-date&gt; &lt;from&gt; &lt;to&gt; [address]
/// Prints for-date=OK:&lt;found|year code|number|name|start|end|status&gt;, uncovered=OK:&lt;found&gt;, by-id=OK:&lt;name|status&gt;,
/// unknown-id=&lt;status&gt;, list=OK:&lt;names joined by ','&gt;, other-org=&lt;status&gt;, anonymous=&lt;status&gt;.
/// </summary>
internal static class PeriodServiceProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], otherOrganizationId = a[2], date = a[3], uncovered = a[4], from = a[5], to = a[6];
        using var channel = GrpcChannel.ForAddress(a.Length > 7 ? a[7] : "http://localhost:7152");
        var client = new PeriodService.PeriodServiceClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        var found = new PeriodReply();
        await Print("for-date", async () =>
        {
            found = await client.GetPeriodForDateAsync(new GetPeriodForDateRequest { OrganizationId = organizationId, Date = date }, auth);
            return $"{found.Found}|{found.YearCode}|{found.Number}|{found.Name}|{found.StartDate}|{found.EndDate}|{found.Status}";
        });
        await Print("uncovered", async () => (await client.GetPeriodForDateAsync(new GetPeriodForDateRequest { OrganizationId = organizationId, Date = uncovered }, auth)).Found.ToString());
        await Print("by-id", async () =>
        {
            var p = await client.GetPeriodAsync(new GetPeriodRequest { OrganizationId = organizationId, PeriodId = found.PeriodId }, auth);
            return $"{p.Name}|{p.Status}";
        });
        await Print("unknown-id", async () => (await client.GetPeriodAsync(new GetPeriodRequest { OrganizationId = organizationId, PeriodId = Guid.NewGuid().ToString() }, auth)).Name);
        await Print("list", async () =>
        {
            var reply = await client.ListPeriodsAsync(new ListPeriodsRequest { OrganizationId = organizationId, From = from, To = to }, auth);
            return string.Join(",", reply.Periods.Select(p => p.Name));
        });
        await Print("other-org", async () => (await client.GetPeriodForDateAsync(new GetPeriodForDateRequest { OrganizationId = otherOrganizationId, Date = date }, auth)).Found.ToString());
        await Print("anonymous", async () => (await client.GetPeriodForDateAsync(new GetPeriodForDateRequest { OrganizationId = organizationId, Date = date })).Found.ToString());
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
