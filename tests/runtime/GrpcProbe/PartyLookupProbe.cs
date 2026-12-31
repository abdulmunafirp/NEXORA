using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Parties.V1;

/// <summary>
/// Party service <c>PartyLookup</c> (PM-11, Phase 4 C1):
/// dotnet run -- parties &lt;token-file&gt; &lt;organization-id&gt; &lt;party-id&gt; &lt;comma-separated party ids&gt; &lt;search text&gt; [address]
/// Prints get=OK:&lt;id|code|type|active|hasGstin|gstin|version&gt;, many=OK:&lt;ids in reply order&gt;, search=OK:&lt;ids&gt;,
/// search-inactive=OK:&lt;ids&gt;, anonymous=&lt;status&gt;. Tax ids are printed only as "full" / "empty", never the value.
/// </summary>
internal static class PartyLookupProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], partyId = a[2], search = a[4];
        var ids = a[3].Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var channel = GrpcChannel.ForAddress(a.Length > 5 ? a[5] : "http://localhost:7212");
        var client = new PartyLookup.PartyLookupClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        await Print("get", async () =>
        {
            var p = await client.GetAsync(new GetPartyRequest { OrganizationId = organizationId, PartyId = partyId }, auth);
            return $"{p.Id}|{p.Code}|{p.PartyType}|{p.Active}|{p.HasGstin}|{(string.IsNullOrEmpty(p.Gstin) ? "empty" : "full")}|{p.Version}";
        });
        await Print("many", async () =>
        {
            var request = new GetPartiesRequest { OrganizationId = organizationId };
            request.PartyIds.AddRange(ids);
            var reply = await client.GetManyAsync(request, auth);
            return string.Join(",", reply.Parties.Select(p => p.Id).Order(StringComparer.Ordinal));
        });
        await Print("search", async () =>
        {
            var reply = await client.SearchAsync(new SearchPartiesRequest { OrganizationId = organizationId, Query = search, Take = 50 }, auth);
            return string.Join(",", reply.Parties.Select(p => p.Id).Order(StringComparer.Ordinal));
        });
        await Print("search-inactive", async () =>
        {
            var reply = await client.SearchAsync(new SearchPartiesRequest { OrganizationId = organizationId, Query = search, Take = 50, IncludeInactive = true }, auth);
            return string.Join(",", reply.Parties.Select(p => p.Id).Order(StringComparer.Ordinal));
        });
        await Print("anonymous", async () => (await client.GetAsync(new GetPartyRequest { OrganizationId = organizationId, PartyId = partyId })).Id);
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
