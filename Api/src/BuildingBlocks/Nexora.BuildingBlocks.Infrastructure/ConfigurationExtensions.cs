using Microsoft.Extensions.Configuration;

namespace Nexora.BuildingBlocks.Infrastructure;

/// <summary>Helpers for reading required configuration with clear startup errors.</summary>
public static class ConfigurationExtensions
{
    /// <summary>
    /// Returns the named connection string or throws at startup when it is missing.
    /// Connection strings are supplied by environment variables or secrets, never committed to source.
    /// </summary>
    public static string GetRequiredConnectionString(this IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                $"Connection string '{name}' is not configured. Set 'ConnectionStrings__{name}' as an environment variable or user secret.");
        }

        return value;
    }
}
