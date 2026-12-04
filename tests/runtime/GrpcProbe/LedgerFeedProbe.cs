using System.Globalization;
using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Engine <c>LedgerFeed</c> (RP tests, Phase 3 C1):
/// dotnet run -- feed &lt;token-file&gt; &lt;organization-id&gt; &lt;page-size&gt; [address]
/// Prints, each line as label=OK:... or label=&lt;status&gt;:
///   entries=OK:&lt;rows&gt;|&lt;pages&gt;|&lt;ordered&gt;|&lt;sum Dr&gt;|&lt;sum Cr&gt;|&lt;distinct type:reversal-of-type joined by ','&gt;
///   openitems=OK:&lt;rows&gt;|&lt;max version&gt;|&lt;sum open&gt;
///   parties=OK:&lt;count&gt;|&lt;codes joined by ','&gt;
///   balances=OK:&lt;rows&gt;|&lt;sum Dr&gt;|&lt;sum Cr&gt;
///   anonymous=&lt;status&gt; (GetEntries without a token)
/// </summary>
internal static class LedgerFeedProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        var organizationId = a[1];
        var pageSize = int.Parse(a[2], CultureInfo.InvariantCulture);
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : "http://localhost:7162");
        var client = new LedgerFeed.LedgerFeedClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };

        await Print("entries", async () =>
        {
            var ids = new List<Guid>();
            decimal dr = 0, cr = 0;
            var types = new SortedSet<string>(StringComparer.Ordinal);
            var after = string.Empty;
            var pages = 0;
            while (true)
            {
                var page = await client.GetEntriesAsync(new GetFeedPageRequest { OrganizationId = organizationId, AfterId = after, Limit = pageSize }, auth);
                pages++;
                foreach (var e in page.Entries)
                {
                    ids.Add(Guid.Parse(e.GlEntryId));
                    dr += Amount(e.BaseDebit);
                    cr += Amount(e.BaseCredit);
                    types.Add($"{e.JournalType}:{e.ReversalOfJournalType}");
                }

                if (!page.HasMore)
                {
                    break;
                }

                after = page.LastId;
            }

            // The server orders by PostgreSQL uuid order (byte order); compare in the same order.
            var ordered = ids.Select(i => i.ToString()).SequenceEqual(ids.Select(i => i.ToString()).OrderBy(s => s, StringComparer.Ordinal));
            var unique = ids.Distinct().Count() == ids.Count;
            return $"{ids.Count}|{pages}|{ordered && unique}|{dr:0.##}|{cr:0.##}|{string.Join(",", types)}";
        });

        await Print("openitems", async () =>
        {
            var r = await client.GetOpenItemsAsync(new GetFeedPageRequest { OrganizationId = organizationId, Limit = 5000 }, auth);
            return $"{r.Items.Count}|{(r.Items.Count == 0 ? 0 : r.Items.Max(i => i.Version))}|{r.Items.Sum(i => Amount(i.OpenAmount)):0.##}";
        });

        await Print("parties", async () =>
        {
            var r = await client.GetPartiesAsync(new GetPartiesRequest { OrganizationId = organizationId }, auth);
            return $"{r.Parties.Count}|{string.Join(",", r.Parties.Select(p => p.Code))}";
        });

        await Print("balances", async () =>
        {
            var r = await client.GetBalancesAsync(new GetBalancesRequest { OrganizationId = organizationId }, auth);
            return $"{r.Balances.Count}|{r.Balances.Sum(b => Amount(b.DebitTotal)):0.##}|{r.Balances.Sum(b => Amount(b.CreditTotal)):0.##}";
        });

        await Print("anonymous", async () => (await client.GetEntriesAsync(new GetFeedPageRequest { OrganizationId = organizationId, Limit = 1 })).Entries.Count.ToString(CultureInfo.InvariantCulture));
    }

    private static decimal Amount(string value) => decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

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
