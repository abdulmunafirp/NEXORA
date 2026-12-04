using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nexora.BuildingBlocks.Application.Abstractions;
using Nexora.Reporting.Application;
using Nexora.Reporting.Application.Reports;

namespace Nexora.Reporting.Infrastructure.Reports;

/// <summary>
/// The company's ageing settings (P3-Q8) through the cached settings provider: basis <c>reports.ageing.basis</c> and buckets
/// <c>reports.ageing.buckets</c>. A missing value means the default; a value that cannot be used (not readable, buckets not
/// ascending) also gives the default and is reported as <see cref="AgeingSettings.Fallback"/> – never a failed report.
/// </summary>
/// <remarks>Public on purpose: Wolverine's generated handler code cannot reference internal types.</remarks>
public sealed class AgeingSettingsProvider(IHttpContextAccessor httpContextAccessor) : IAgeingSettings
{
    public async Task<AgeingSettings> GetAsync(Guid companyId, CancellationToken cancellationToken)
    {
        AgeingBuckets.TryParse(ReportingSettingCatalog.DefaultAgeingBuckets, out var defaultBuckets);
        if (httpContextAccessor.HttpContext?.RequestServices.GetService<ISettingsProvider>() is not { } provider)
        {
            return new AgeingSettings(AgeingBases.DueDate, defaultBuckets, false);
        }

        IReadOnlyDictionary<string, EffectiveSettingValue> values;
        try
        {
            values = await provider.GetAsync(companyId, [ReportingSettingCatalog.AgeingBasisKey, ReportingSettingCatalog.AgeingBucketsKey], cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // Neither the cache nor the Configuration service can answer: the report is served with the defaults (flagged).
            return new AgeingSettings(AgeingBases.DueDate, defaultBuckets, true);
        }

        var fallback = false;
        var basis = AgeingBases.DueDate;
        if (values.TryGetValue(ReportingSettingCatalog.AgeingBasisKey, out var basisValue))
        {
            if (Read(basisValue.ValueJson) is { } b && AgeingBases.IsValid(b))
            {
                basis = b;
            }
            else
            {
                fallback = true;
            }
        }

        var buckets = defaultBuckets;
        if (values.TryGetValue(ReportingSettingCatalog.AgeingBucketsKey, out var bucketValue))
        {
            if (AgeingBuckets.TryParse(Read(bucketValue.ValueJson), out var parsed))
            {
                buckets = parsed;
            }
            else
            {
                fallback = true;
            }
        }

        return new AgeingSettings(basis, buckets, fallback);
    }

    private static string? Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
