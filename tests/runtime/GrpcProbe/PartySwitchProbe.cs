using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Engine <c>PartyMigration.Switch</c> with a deliberately wrong row hash (PM-13, Phase 4 C1): the Engine must
/// answer Mismatch and keep the party master.
/// dotnet run -- party-switch &lt;token-file&gt; &lt;organization-id&gt; &lt;party-id&gt; [address]
/// Prints export=OK:&lt;mode|count&gt;, switch=OK:&lt;result|changed ids|missing ids|extra ids&gt;, user-token=&lt;status&gt; is not
/// probed here (service tokens only).
/// </summary>
internal static class PartySwitchProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], partyId = a[2];
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7162");
        var client = new PartyMigration.PartyMigrationClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        await Print("export", async () =>
        {
            var page = await client.ExportAsync(new ExportPartiesRequest { OrganizationId = organizationId, Limit = 1000 }, auth);
            return $"{page.Mode}|{page.Parties.Count}";
        });
        await Print("switch", async () =>
        {
            var request = new SwitchPartyMasterRequest { OrganizationId = organizationId, Checksum = new string('0', 64) };
            request.Rows.Add(new PartyRowHash { PartyId = partyId, Hash = new string('0', 64) });
            var reply = await client.SwitchAsync(request, auth);
            return $"{reply.Result}|{string.Join(",", reply.ChangedIds)}|{string.Join(",", reply.MissingIds)}|{string.Join(",", reply.ExtraIds)}";
        });
        await Print("anonymous", async () => (await client.SwitchAsync(new SwitchPartyMasterRequest { OrganizationId = organizationId })).Result);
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
