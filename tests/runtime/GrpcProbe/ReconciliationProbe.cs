using System.Globalization;
using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Contracts.Protos.Inventory.V1;
using Nexora.Contracts.Protos.Operations.V1;
using Nexora.Contracts.Protos.Purchasing.V1;

/// <summary>
/// Phase 4 C11b read RPCs of the operational reconciliation (RC-00 b, OperationalAccountingEvents.md §4.3):
/// dotnet run -- recon &lt;token-file&gt; &lt;organization-id&gt; &lt;from&gt; &lt;to&gt;
/// Development addresses (Sales 7242, Purchasing 7232, Inventory 7222, Engine 7162, Accounting Configuration 7152). Prints,
/// each line as label=OK:... or label=&lt;status&gt;:
///   events-Sales|Purchasing|Inventory=OK:&lt;events&gt;|&lt;documents without event&gt;|&lt;statuses joined by ','&gt;
///   legs-Sales|Purchasing|Inventory=OK:&lt;legs&gt;
///   legdocs-Sales|Purchasing|Inventory=OK:&lt;type&gt;:&lt;number&gt;:&lt;stock status&gt; joined by ';' (G3-C14b: the legs check K reads)
///   stock=OK:&lt;total&gt;|&lt;Σ by location type&gt;|&lt;Σ by category&gt;|&lt;pieces&gt;|&lt;lots&gt;
///   jobwork=OK:&lt;owed total&gt;|&lt;Σ owed rows&gt;|&lt;karigars&gt;
///   engine=OK:&lt;events&gt;|&lt;duplicates&gt;
///   balances=OK:&lt;rows&gt;   openitems=OK:&lt;rows&gt;   targets=OK:&lt;slots&gt;|&lt;accounts&gt;
/// </summary>
internal static class ReconciliationProbe
{
    private static readonly (string Module, string Address)[] Sources =
        [("Sales", "http://localhost:7242"), ("Purchasing", "http://localhost:7232"), ("Inventory", "http://localhost:7222")];

    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        var org = a[1];
        var auth = new Metadata { { "Authorization", $"Bearer {token}" } };
        foreach (var (module, address) in Sources)
        {
            using var channel = GrpcChannel.ForAddress(address);
            var client = new AccountingSourceLedger.AccountingSourceLedgerClient(channel);
            await Print($"events-{module}", async () =>
            {
                var r = await client.ListEventsAsync(new ListSourceEventsRequest { OrganizationId = org, From = a[2], To = a[3], Limit = 5000 }, auth);
                return $"{r.Events.Count}|{r.DocumentsWithoutEvent.Count}|{string.Join(",", r.Events.Select(e => e.Status).Distinct().Order(StringComparer.Ordinal))}";
            });
            await Print($"legs-{module}", async () =>
                (await client.ListStockLegsAsync(new ListStockLegsRequest { OrganizationId = org, OlderThan = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) }, auth)).Legs.Count.ToString(CultureInfo.InvariantCulture));
            await Print($"legdocs-{module}", async () => string.Join(";",
                (await client.ListStockLegsAsync(new ListStockLegsRequest { OrganizationId = org, OlderThan = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) }, auth)).Legs
                    .Select(l => $"{l.DocumentType}:{l.DocumentNumber}:{l.StockStatus}")));
        }

        using (var inventory = GrpcChannel.ForAddress("http://localhost:7222"))
        {
            await Print("stock", async () =>
            {
                var r = await new StockValuation.StockValuationClient(inventory).GetTotalsAsync(new GetStockTotalsRequest { OrganizationId = org }, auth);
                return $"{Amount(r.Total):0.00}|{r.ByLocationType.Sum(x => Amount(x.Value)):0.00}|{r.ByCategory.Sum(x => Amount(x.Value)):0.00}|{r.Pieces}|{r.Lots}";
            });
        }

        using (var purchasing = GrpcChannel.ForAddress("http://localhost:7232"))
        {
            await Print("jobwork", async () =>
            {
                var r = await new JobWorkLedger.JobWorkLedgerClient(purchasing).GetBalancesAsync(new GetJobWorkBalancesRequest { OrganizationId = org }, auth);
                return $"{Amount(r.OwedValueTotal):0.00}|{r.Owed.Sum(x => Amount(x.OwedValue)):0.00}|{r.Karigars.Count}";
            });
        }

        using var engine = GrpcChannel.ForAddress("http://localhost:7162");
        var ledger = new LedgerFeed.LedgerFeedClient(engine);
        await Print("engine", async () =>
        {
            var request = new GetSourceEventsRequest { OrganizationId = org, From = a[2], To = a[3], Limit = 5000 };
            request.SourceModules.AddRange(["Sales", "Purchasing", "Inventory"]);
            var r = await ledger.GetSourceEventsAsync(request, auth);
            return $"{r.Events.Count}|{r.Duplicates.Count}";
        });
        await Print("openitems", async () => (await ledger.VerifyOpenItemsAsync(new VerifyOpenItemsRequest { OrganizationId = org }, auth)).Accounts.Count.ToString(CultureInfo.InvariantCulture));

        using var config = GrpcChannel.ForAddress("http://localhost:7152");
        var targets = new ListTargetsRequest { OrganizationId = org };
        targets.Slots.Add(new MappingSlot { EventCode = "STOCK_ISSUED_FOR_SALE", Component = "InventoryIssued", Side = "Cr" });
        targets.Slots.Add(new MappingSlot { EventCode = "JOBWORK_METAL_RECEIVED", Component = "MetalOwed", Side = "Cr" });
        SlotTargets[] slots = [];
        await Print("targets", async () =>
        {
            var r = await new MappingResolver.MappingResolverClient(config).ListTargetsAsync(targets, auth);
            slots = [.. r.Slots];
            return $"{r.Slots.Count}|{r.Slots.Sum(s => s.Accounts.Count)}";
        });
        await Print("balances", async () =>
        {
            var request = new GetAccountBalancesRequest { OrganizationId = org };
            request.LedgerAccountIds.AddRange(slots.SelectMany(s => s.Accounts).Select(x => x.LedgerAccountId).Distinct());
            return (await ledger.GetAccountBalancesAsync(request, auth)).Balances.Count.ToString(CultureInfo.InvariantCulture);
        });
    }

    private static decimal Amount(string value) => string.IsNullOrEmpty(value) ? 0m : decimal.Parse(value, NumberStyles.Number, CultureInfo.InvariantCulture);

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
