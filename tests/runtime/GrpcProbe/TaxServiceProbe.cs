using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Configuration <c>TaxService</c> (TX-05, TX-10, TX-11, Phase 4 C2):
/// dotnet run -- tax &lt;token-file&gt; &lt;organization-id&gt; &lt;seller-unit-id&gt; &lt;yyyy-MM-dd&gt; &lt;lines&gt; &lt;counterparty-state|-&gt; &lt;counterparty-type|-&gt; [direction] [address]
/// Lines are <c>hsn:7113=178315.20;code:&lt;tax-code-id&gt;=100</c>. Prints
/// resolve=OK:&lt;interState&gt;|&lt;component rate amount;...&gt;|&lt;tax&gt;|&lt;total&gt;|&lt;state&gt;|&lt;composition&gt;|&lt;exportReview&gt;|&lt;gstin full/empty&gt;|&lt;rate versions&gt;,
/// registration=OK:&lt;state&gt;|&lt;type&gt;|&lt;gstin full/empty&gt;, codes=OK:&lt;codes&gt;|&lt;hsn codes&gt;, anonymous=&lt;status&gt;; a refusal prints
/// &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;. The GSTIN itself is never printed.
/// </summary>
internal static class TaxServiceProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        string organizationId = a[1], unitId = a[2], date = a[3];
        using var channel = GrpcChannel.ForAddress(a.Length > 8 ? a[8] : "http://localhost:7152");
        var client = new TaxService.TaxServiceClient(channel);
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
        var request = new ResolveTaxRequest
        {
            OrganizationId = organizationId, SellerUnitId = unitId, DocumentDate = date, Direction = a.Length > 7 ? a[7] : "Outward",
            CounterpartyStateCode = a[5] == "-" ? "" : a[5], CounterpartyRegistrationType = a[6] == "-" ? "" : a[6],
        };
        request.Lines.AddRange(ParseLines(a[4]));

        await Print("resolve", async () => Describe(await client.ResolveAsync(request, auth)));
        await Print("registration", async () =>
        {
            var r = await client.GetRegistrationAsync(new GetTaxRegistrationRequest { OrganizationId = organizationId, UnitId = unitId, Date = date }, auth);
            return $"{r.StateCode}|{r.RegistrationType}|{(string.IsNullOrEmpty(r.Gstin) ? "empty" : "full")}";
        });
        await Print("codes", async () =>
        {
            var r = await client.GetCodesAsync(new GetTaxCodesRequest { OrganizationId = organizationId }, auth);
            return $"{r.Codes.Count}|{r.HsnCodes.Count}";
        });
        await Print("anonymous", async () => Describe(await client.ResolveAsync(request)));
    }

    private static IEnumerable<ResolveTaxLine> ParseLines(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select((line, i) =>
        {
            var (item, amount) = (line[..line.IndexOf('=')], line[(line.IndexOf('=') + 1)..]);
            var result = new ResolveTaxLine { LineRef = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), TaxableAmount = amount };
            if (item.StartsWith("hsn:", StringComparison.Ordinal)) result.HsnCode = item[4..];
            else result.TaxCodeId = item[5..];
            return result;
        });

    private static string Describe(ResolveTaxReply r)
    {
        var components = string.Join(";", r.Groups.SelectMany(g => g.Components)
            .GroupBy(c => c.Component).Select(g => $"{g.Key} {N(g.First().RatePercent)} {N(g.Sum(c => D(c.Amount)))}"));
        var gstin = string.IsNullOrEmpty(r.Registration?.Gstin) ? "empty" : "full";
        return $"{r.InterState}|{components}|{N(D(r.TaxAmount))}|{N(D(r.TotalAmount))}|{r.Registration?.StateCode}|{r.CompositionSeller}|{r.ExportTreatmentReview}|{gstin}|{r.RateVersionIds.Count}";
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static string N(string value) => N(D(value));

    private static string N(decimal value) => value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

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
