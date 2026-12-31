using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// The Accounting Engine's payables lookups for Purchasing (Phase 4 C6a, SP-09).
/// <c>dotnet run -- payables &lt;token-file&gt; &lt;organization-id&gt; &lt;party-id&gt; [address]</c> prints
/// open-items=OK:&lt;party found&gt;:&lt;count&gt;:&lt;open credit&gt; (<c>OpenItems.ListForParty</c>, side Cr) and
/// bank-accounts=OK:&lt;count&gt; (<c>BankAccountLookup.List</c>). A refusal prints &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;.
/// Default address: Engine gRPC http://localhost:7162.
/// </summary>
internal static class PayablesProbe
{
    public static async Task Run(string[] a)
    {
        var auth = new Metadata { { "Authorization", $"Bearer {File.ReadAllText(a[0]).Trim()}" } };
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7162");
        var items = new OpenItems.OpenItemsClient(channel);
        var banks = new BankAccountLookup.BankAccountLookupClient(channel);
        await Print("open-items", async () =>
        {
            var r = await items.ListForPartyAsync(new ListForPartyRequest { OrganizationId = a[1], PartyId = a[2], Side = "Cr" }, auth);
            return $"{r.PartyFound}:{r.Items.Count}:{r.OpenCredit}";
        });
        await Print("bank-accounts", async () =>
            (await banks.ListAsync(new ListBankAccountsRequest { OrganizationId = a[1] }, auth)).Accounts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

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
