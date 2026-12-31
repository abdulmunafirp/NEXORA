using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Inventory.V1;

/// <summary>
/// Inventory <c>RateService</c> and <c>CategoryLookup</c> (BR-07, BR-08, IM-07, Phase 4 C3).
/// <list type="bullet">
/// <item><c>dotnet run -- rates &lt;token-file&gt; &lt;organization-id&gt; &lt;purity-id&gt; &lt;at|-&gt; [address]</c> prints
/// rate=OK:&lt;rate id&gt;|&lt;rate per gram&gt;|&lt;source&gt;|&lt;rate date&gt;, rates=OK:&lt;rate date&gt;|&lt;purity code:rate or missing,...&gt;
/// and anonymous=&lt;status&gt;.</item>
/// <item><c>dotnet run -- rate-lock &lt;token-file&gt; &lt;organization-id&gt; &lt;purity-id&gt; &lt;at&gt; &lt;owner-type&gt; &lt;owner-id&gt; [lock-id|-] [address]</c>
/// prints lock=OK:&lt;lock id&gt;|&lt;rate id&gt;|&lt;rate per gram&gt; and, with a lock id, get-lock=OK:&lt;lock id&gt;|&lt;rate id&gt;|&lt;rate per gram&gt;.</item>
/// <item><c>dotnet run -- categories &lt;token-file&gt; &lt;organization-id&gt; &lt;ids joined by ',' or -&gt; [address]</c> prints
/// categories=OK:&lt;code:kind:purity code:hsn,...&gt; ordered by code.</item>
/// </list>
/// A refusal prints &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;. Default address: Inventory gRPC http://localhost:7222.
/// </summary>
internal static class InventoryProbe
{
    private const string DefaultAddress = "http://localhost:7222";

    public static async Task Rates(string[] a)
    {
        var auth = Auth(a[0]);
        string organizationId = a[1], purityId = a[2], at = a[3] == "-" ? "" : a[3];
        using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : DefaultAddress);
        var client = new RateService.RateServiceClient(channel);
        await Print("rate", async () =>
        {
            var r = await client.GetRateAsync(new GetRateRequest { OrganizationId = organizationId, PurityId = purityId, At = at }, auth);
            return $"{r.RateId}|{N(r.RatePerGram)}|{r.Source}|{r.RateDate}";
        });
        await Print("rates", async () =>
        {
            var r = await client.GetRatesAsync(new GetRatesRequest { OrganizationId = organizationId, At = at }, auth);
            var rows = r.Rates.OrderBy(x => x.MetalCode, StringComparer.Ordinal).ThenBy(x => x.PurityCode, StringComparer.Ordinal)
                .Select(x => $"{x.MetalCode} {x.PurityCode}:{(x.Missing ? "missing" : N(x.RatePerGram))}");
            return $"{r.RateDate}|{string.Join(",", rows)}";
        });
        await Print("anonymous", async () => (await client.GetRateAsync(new GetRateRequest { OrganizationId = organizationId, PurityId = purityId })).RateId);
    }

    public static async Task RateLock(string[] a)
    {
        var auth = Auth(a[0]);
        string organizationId = a[1];
        using var channel = GrpcChannel.ForAddress(a.Length > 7 ? a[7] : DefaultAddress);
        var client = new RateService.RateServiceClient(channel);
        var request = new LockRateRequest { OrganizationId = organizationId, PurityId = a[2], At = a[3], OwnerType = a[4], OwnerId = a[5] };
        await Print("lock", async () => Describe(await client.LockRateAsync(request, auth)));
        if (a.Length > 6 && a[6] != "-")
        {
            await Print("get-lock", async () => Describe(await client.GetLockAsync(new GetLockRequest { OrganizationId = organizationId, LockId = a[6] }, auth)));
        }
    }

    public static async Task Categories(string[] a)
    {
        var auth = Auth(a[0]);
        using var channel = GrpcChannel.ForAddress(a.Length > 3 ? a[3] : DefaultAddress);
        var client = new CategoryLookup.CategoryLookupClient(channel);
        var request = new GetCategoriesRequest { OrganizationId = a[1] };
        if (a[2] != "-") request.CategoryIds.AddRange(a[2].Split(',', StringSplitOptions.RemoveEmptyEntries));
        await Print("categories", async () =>
        {
            var r = await client.GetCategoriesAsync(request, auth);
            return string.Join(",", r.Categories.OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => $"{c.Code}:{c.Kind}:{c.PurityCode}:{c.HsnCode}"));
        });
    }

    /// <summary>
    /// <c>dotnet run -- stock &lt;token-file&gt; &lt;organization-id&gt; &lt;tag nos joined by ','&gt; &lt;owner-type&gt; &lt;owner-id&gt; [address]</c>
    /// (ST-05, Phase 4 C4) prints pieces=OK:&lt;tag:status,...&gt;, lots=OK:&lt;count&gt;, reserve=OK:&lt;tag:status:owner type,...&gt; and
    /// release=OK:&lt;released&gt;; a refusal prints &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;.
    /// </summary>
    public static async Task Stock(string[] a)
    {
        var auth = Auth(a[0]);
        string organizationId = a[1], ownerType = a[3], ownerId = a[4];
        var tags = a[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var channel = GrpcChannel.ForAddress(a.Length > 5 ? a[5] : DefaultAddress);
        var client = new StockService.StockServiceClient(channel);
        static string Pieces(PiecesReply r) => string.Join(",", r.Pieces.OrderBy(p => p.TagNo, StringComparer.Ordinal).Select(p => $"{p.TagNo}:{p.Status}:{p.ReservedByType}"));
        await Print("pieces", async () =>
        {
            var request = new GetPiecesRequest { OrganizationId = organizationId };
            request.TagNos.AddRange(tags);
            return Pieces(await client.GetPiecesAsync(request, auth));
        });
        await Print("lots", async () => (await client.GetLotsAsync(new GetLotsRequest { OrganizationId = organizationId }, auth)).Lots.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Print("reserve", async () =>
        {
            var request = new ReserveRequest { OrganizationId = organizationId, OwnerType = ownerType, OwnerId = ownerId, Expires = false };
            request.TagNos.AddRange(tags);
            return Pieces(await client.ReserveAsync(request, auth));
        });
        await Print("release", async () =>
            (await client.ReleaseAsync(new ReleaseRequest { OrganizationId = organizationId, OwnerType = ownerType, OwnerId = ownerId }, auth)).Released.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// <c>dotnet run -- stock-return &lt;token-file&gt; &lt;organization-id&gt; &lt;tag nos joined by ','&gt; &lt;lot ids joined by ','&gt; [address]</c>
    /// (PR-09, Phase 4 C6b: the additive <c>StockService</c> fields) prints pieces=OK:&lt;tag:status:source lot id,...&gt; and
    /// lots=OK:&lt;lot id:open gross,...&gt; (only the lots asked for, open ones); a refusal prints &lt;label&gt;=&lt;status&gt;:&lt;detail&gt;.
    /// </summary>
    public static async Task StockReturn(string[] a)
    {
        var auth = Auth(a[0]);
        using var channel = GrpcChannel.ForAddress(a.Length > 4 ? a[4] : DefaultAddress);
        var client = new StockService.StockServiceClient(channel);
        await Print("pieces", async () =>
        {
            var request = new GetPiecesRequest { OrganizationId = a[1] };
            request.TagNos.AddRange(a[2].Split(',', StringSplitOptions.RemoveEmptyEntries));
            var r = await client.GetPiecesAsync(request, auth);
            return string.Join(",", r.Pieces.OrderBy(p => p.TagNo, StringComparer.Ordinal).Select(p => $"{p.TagNo}:{p.Status}:{p.SourceLotId}"));
        });
        await Print("lots", async () =>
        {
            var request = new GetLotsRequest { OrganizationId = a[1] };
            request.LotIds.AddRange(a[3].Split(',', StringSplitOptions.RemoveEmptyEntries));
            var r = await client.GetLotsAsync(request, auth);
            return string.Join(",", r.Lots.OrderBy(l => l.Id, StringComparer.Ordinal).Select(l => $"{l.Id}:{N(l.OpenGrossWeight)}"));
        });
    }

    private static Metadata Auth(string tokenFile) => new() { { "Authorization", $"Bearer {File.ReadAllText(tokenFile).Trim()}" } };

    private static string Describe(RateLock l) => $"{l.LockId}|{l.RateId}|{N(l.RatePerGram)}";

    private static string N(string value) =>
        string.IsNullOrEmpty(value) ? "" : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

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
