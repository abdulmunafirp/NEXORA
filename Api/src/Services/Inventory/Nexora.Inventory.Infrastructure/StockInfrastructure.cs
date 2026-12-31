using System.Globalization;
using System.Text.Json;
using Grpc.Core;
using Grpc.Net.ClientFactory;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.BuildingBlocks.Application.Exceptions;
using Nexora.BuildingBlocks.Security.Authorization;
using Nexora.Contracts.Protos.Accounts.V1;
using Nexora.Inventory.Application;
using Nexora.Inventory.Application.Stock;

namespace Nexora.Inventory.Infrastructure;

/// <summary>Stock settings of the service (section <c>Inventory:Stock</c>).</summary>
public sealed class StockOptions
{
    public const string SectionName = "Inventory:Stock";

    /// <summary>Seconds between runs of the reservation expiry job (StockManagement.md §1.7: every minute).</summary>
    public int ReservationExpiryIntervalSeconds { get; set; } = 60;

    /// <summary>Reservations released per run at most.</summary>
    public int ReservationExpiryBatchSize { get; set; } = 200;
}

/// <summary>
/// The financial year of a date (<c>PeriodService.GetPeriodForDate</c>, service token with <c>accounts.year.view</c>, W6). No year
/// → null (the caller answers 422 <c>period.not_found</c>); no answer → 503.
/// </summary>
public sealed class GrpcFinancialYears(GrpcClientFactory clients, IServiceTokenProvider tokens, IOptions<InventoryOptions> options)
    : ServiceGrpcCaller(clients, tokens, options), IFinancialYears
{
    public async Task<FinancialYearFacts?> ForDateAsync(Guid organizationId, DateOnly date, CancellationToken cancellationToken)
    {
        PeriodReply reply;
        try
        {
            reply = await CallAsync<PeriodService.PeriodServiceClient, PeriodReply>("The financial year (Accounting Configuration)",
                (c, h, d) => c.GetPeriodForDateAsync(
                    new GetPeriodForDateRequest { OrganizationId = organizationId.ToString(), Date = InventoryFormat.Date(date) }, h, d, cancellationToken).ResponseAsync,
                cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument)
        {
            return null;
        }

        return reply.Found && Guid.TryParse(reply.YearId, out var yearId)
            ? new FinancialYearFacts(yearId, reply.YearCode, Date(reply.YearStartDate), Date(reply.YearEndDate))
            : null;
    }

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}

/// <summary>
/// <see cref="IStockSettings"/> over <see cref="ISettingsProvider"/> (organisation → global → default). In a request the request's
/// services are used (the caller's token); in message consumers and jobs a scope of its own, where the settings client uses the
/// service token (P2B-Q17). Invalid values fall back to the catalogue defaults.
/// </summary>
public sealed class ServiceStockSettings(IHttpContextAccessor httpContextAccessor, IServiceScopeFactory scopes) : IStockSettings
{
    private static readonly string[] Keys =
    [
        .. InventorySettingCatalog.DocumentFormats.Values.Select(f => f.Key), InventorySettingCatalog.TagFormatKey, InventorySettingCatalog.LotFormatKey,
        InventorySettingCatalog.ReservationMinutesKey, InventorySettingCatalog.MeltToleranceKey,
    ];

    public async Task<StockSettings> GetAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            if (httpContextAccessor.HttpContext?.RequestServices is { } services)
            {
                values = await services.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            }
            else
            {
                await using var scope = scopes.CreateAsyncScope();
                values = await scope.ServiceProvider.GetRequiredService<ISettingsProvider>().GetAsync(organizationId, Keys, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or RpcException)
        {
            throw new DependencyUnavailableException("The stock settings could not be read (Configuration service unavailable). Nothing was saved; please try again shortly.", ex);
        }

        var formats = InventorySettingCatalog.DocumentFormats.ToDictionary(f => f.Key, f => Text(values, f.Value.Key) is { Length: > 0 } format ? format : f.Value.Default, StringComparer.Ordinal);
        var minutes = Number(values, InventorySettingCatalog.ReservationMinutesKey) is decimal m && m is >= 1 and <= 1440 && m == decimal.Truncate(m)
            ? (int)m
            : InventorySettingCatalog.DefaultReservationMinutes;
        var tolerance = Number(values, InventorySettingCatalog.MeltToleranceKey) is decimal t && t is >= 0 and <= 1 ? t : InventorySettingCatalog.DefaultMeltTolerance;
        return new StockSettings(
            formats,
            Text(values, InventorySettingCatalog.TagFormatKey) is { Length: > 0 } tag ? tag : InventorySettingCatalog.DefaultTagFormat,
            Text(values, InventorySettingCatalog.LotFormatKey) is { Length: > 0 } lot ? lot : InventorySettingCatalog.DefaultLotFormat,
            minutes,
            tolerance);
    }

    private static string? Text(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key)
    {
        if (!values.TryGetValue(key, out var value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<string>(value.ValueJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static decimal? Number(IReadOnlyDictionary<string, EffectiveSettingValue> values, string key) =>
        values.TryGetValue(key, out var value) && decimal.TryParse(value.ValueJson.Trim().Trim('"'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;
}

/// <summary>Non-throwing permission check of the request's user (no audit record: nothing is refused); false without a request.</summary>
public sealed class RequestPermissionProbe(IHttpContextAccessor httpContextAccessor) : IPermissionProbe
{
    public async Task<bool> HasAsync(string permission, CancellationToken cancellationToken)
    {
        var context = httpContextAccessor.HttpContext;
        if (context is null)
        {
            return false;
        }

        var evaluator = context.RequestServices.GetRequiredService<IPermissionEvaluator>();
        return await evaluator.EvaluateAsync(context.User, permission, cancellationToken) == PermissionDecision.Granted;
    }
}

/// <summary>Releases expired reservations at the configured interval (each run in its own scope; failures are logged, the next run retries).</summary>
public sealed partial class StockReservationExpiryJob(IServiceScopeFactory scopes, IOptions<StockOptions> options, ILogger<StockReservationExpiryJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.ReservationExpiryIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var released = await scope.ServiceProvider.GetRequiredService<StockReservationExpiry>().RunAsync(options.Value.ReservationExpiryBatchSize, stoppingToken);
                if (released > 0)
                {
                    LogReleased(logger, released);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Released {Count} expired stock reservation(s).")]
    private static partial void LogReleased(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stock reservation expiry run failed; the next run retries.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
