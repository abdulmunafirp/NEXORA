using Grpc.Core;
using Grpc.Net.Client;
using Nexora.Contracts.Protos.Accounts.V1;

/// <summary>
/// Accounting Configuration <c>MappingResolver</c> (EM tests, Phase 2B C7):
/// dotnet run -- resolve &lt;token-file&gt; &lt;organization-id&gt; &lt;event-code&gt; &lt;Code=amount,...&gt; [branch-id] [address]
/// Prints resolve=OK:&lt;problem&gt;|&lt;lines&gt;|&lt;sum Dr&gt;|&lt;sum Cr&gt;|&lt;unresolved&gt; or resolve=&lt;status&gt;, and anonymous=&lt;status&gt;.
/// </summary>
internal static class MappingResolverProbe
{
    public static async Task Run(string[] a)
    {
        var token = File.ReadAllText(a[0]).Trim();
        var request = new ResolveRequest { OrganizationId = a[1], EventCode = a[2], BranchId = a.Length > 4 && a[4] != "-" ? a[4] : string.Empty };
        foreach (var pair in a[3].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=');
            request.Components.Add(new EventAmount { Code = parts[0], Amount = parts[1] });
        }

        using var channel = GrpcChannel.ForAddress(a.Length > 5 ? a[5] : "http://localhost:7152");
        var client = new MappingResolver.MappingResolverClient(channel);
        await Print("resolve", async () =>
        {
            var r = await client.ResolveAsync(request, new Metadata { { "Authorization", $"Bearer {token}" } });
            var dr = r.Lines.Where(l => l.Side == "Dr").Sum(l => decimal.Parse(l.Amount, System.Globalization.CultureInfo.InvariantCulture));
            var cr = r.Lines.Where(l => l.Side == "Cr").Sum(l => decimal.Parse(l.Amount, System.Globalization.CultureInfo.InvariantCulture));
            return $"{r.Problem}|{r.Lines.Count}|{dr:0.##}|{cr:0.##}|{string.Join(";", r.Unresolved.Select(u => $"{u.Component} {u.Side}"))}";
        });
        await Print("anonymous", async () => (await client.ResolveAsync(request)).Problem);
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
