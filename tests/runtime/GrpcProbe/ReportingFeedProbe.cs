using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Operations.V1;

/// <summary>
/// Phase 4 C12a operational <c>ReportingFeed</c> (OR-01, OperationalReports.md §1.1):
/// dotnet run -- opfeed &lt;token-file&gt; &lt;organization-id&gt; &lt;address&gt; &lt;kind&gt; &lt;page-size&gt;
/// Prints, each line as label=OK:... or label=&lt;status&gt;:
///   records=OK:&lt;rows&gt;|&lt;pages&gt;|&lt;ordered and unique&gt;|&lt;every json parses with eventId and organizationId of the org&gt;
///   ids=OK:&lt;rows returned for the first two ids plus one unknown id&gt;
///   totals=OK:&lt;keys&gt;|&lt;Σ count&gt;|&lt;Σ values[0]&gt;|&lt;Σ values[1]&gt;|&lt;Σ values[2]&gt;
///   other-org=OK:&lt;rows for a random organisation&gt;
///   unknown-kind=&lt;status&gt;   anonymous=&lt;status&gt;
/// With the token of a user (not a service) every line reports the refusal status.
/// </summary>
internal static class ReportingFeedProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        var org = a[1];
        var kind = a[3];
        var pageSize = int.Parse(a[4], CultureInfo.InvariantCulture);
        using var channel = GrpcChannel.ForAddress(a[2]);
        var client = new ReportingFeed.ReportingFeedClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
        var ids = new List<string>();

        await Print("records", async () =>
        {
            var after = string.Empty;
            var pages = 0;
            var valid = true;
            while (true)
            {
                var page = await client.ListRecordsAsync(new ListFeedRecordsRequest { OrganizationId = org, Kind = kind, AfterId = after, Limit = pageSize }, auth);
                pages++;
                foreach (var r in page.Records)
                {
                    ids.Add(r.Id);
                    valid &= IsRecordOf(r.Json, org);
                }

                if (!page.HasMore || page.Records.Count == 0)
                {
                    break;
                }

                after = page.LastId;
            }

            var ordered = ids.Count == ids.Distinct().Count()
                && ids.Zip(ids.Skip(1)).All(p => string.CompareOrdinal(p.First.ToLowerInvariant(), p.Second.ToLowerInvariant()) < 0);
            return $"{ids.Count}|{pages}|{ordered}|{valid}";
        });

        await Print("ids", async () =>
        {
            var request = new ListFeedRecordsRequest { OrganizationId = org, Kind = kind, Limit = pageSize };
            request.Ids.AddRange(ids.Take(2));
            request.Ids.Add(Guid.NewGuid().ToString());
            return (await client.ListRecordsAsync(request, auth)).Records.Count.ToString(CultureInfo.InvariantCulture);
        });

        await Print("totals", async () =>
        {
            var r = await client.GetTotalsAsync(new GetFeedTotalsRequest { OrganizationId = org, Kind = kind }, auth);
            return string.Join('|',
                r.Totals.Count.ToString(CultureInfo.InvariantCulture),
                r.Totals.Sum(t => t.Count).ToString(CultureInfo.InvariantCulture),
                Sum(r, 0), Sum(r, 1), Sum(r, 2));
        });

        await Print("other-org", async () =>
            (await client.ListRecordsAsync(new ListFeedRecordsRequest { OrganizationId = Guid.NewGuid().ToString(), Kind = kind, Limit = pageSize }, auth))
                .Records.Count.ToString(CultureInfo.InvariantCulture));
        await Print("unknown-kind", async () =>
            (await client.ListRecordsAsync(new ListFeedRecordsRequest { OrganizationId = org, Kind = "NoSuchKind", Limit = pageSize }, auth))
                .Records.Count.ToString(CultureInfo.InvariantCulture));
        await Print("anonymous", async () =>
            (await client.ListRecordsAsync(new ListFeedRecordsRequest { OrganizationId = org, Kind = kind, Limit = pageSize }))
                .Records.Count.ToString(CultureInfo.InvariantCulture));
    }

    private static bool IsRecordOf(string json, string org)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        return root.TryGetProperty("eventId", out var id) && Guid.TryParse(id.GetString(), out _)
            && root.TryGetProperty("organizationId", out var o) && string.Equals(o.GetString(), org, StringComparison.OrdinalIgnoreCase);
    }

    private static string Sum(GetFeedTotalsReply reply, int index) =>
        reply.Totals.Sum(t => t.Values.Count > index ? decimal.Parse(t.Values[index], NumberStyles.Number, CultureInfo.InvariantCulture) : 0m)
            .ToString("0.00", CultureInfo.InvariantCulture);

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
