namespace Observatory.Api.Modules.Query;

public sealed class TelemetryOptions
{
    public const string SectionName = "Telemetry";

    public string Driver { get; set; } = "Demo";
    public string Endpoint { get; set; } = "http://localhost:14300";
    public string AdminEndpoint { get; set; } = "http://localhost:14300";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? AdminUsername { get; set; }
    public string? AdminPassword { get; set; }
    public bool RequireDedicatedQueryAccount { get; set; }
    public string ConnectionString { get; set; } =
        "Host=localhost;Port=14303;Database=postgres;Username=observatory_ro;Password=observatory_ro_dev";
    public int MaxPooledDatabases { get; set; } = 8;
    public int CommandTimeoutSeconds { get; set; } = 3;
    public int MaxConcurrentQueries { get; set; } = 32;
    public int MaxConcurrentQueriesPerTenant { get; set; } = 4;
    public int DefaultQueriesPerSecondPerTenant { get; set; } = 20;
    public int TableCatalogCacheSeconds { get; set; } = 30;
    public int UsageProbeIntervalMinutes { get; set; } = 60;
    public int UsageProbeTimeoutSeconds { get; set; } = 30;
    public int UsageProbeMetricTableLimit { get; set; } = 1000;

    public string? ResolveQueryUsername()
    {
        if (!string.IsNullOrWhiteSpace(Username))
        {
            return Username;
        }

        try
        {
            return new Npgsql.NpgsqlConnectionStringBuilder(ConnectionString).Username;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public void ValidateAccountSeparation()
    {
        if (!RequireDedicatedQueryAccount ||
            string.Equals(Driver, "Demo", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var queryUsername = ResolveQueryUsername();
        if (string.IsNullOrWhiteSpace(AdminUsername) ||
            string.IsNullOrWhiteSpace(queryUsername))
        {
            throw new InvalidOperationException(
                "Telemetry requires both an administrative account and a dedicated read-only query account.");
        }

        if (string.Equals(
                AdminUsername,
                queryUsername,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Telemetry administrative and query accounts must be different.");
        }
    }
}

