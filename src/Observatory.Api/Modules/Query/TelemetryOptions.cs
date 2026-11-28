namespace Observatory.Api.Modules.Query;

public sealed class TelemetryOptions
{
    public const string SectionName = "Telemetry";

    public string Driver { get; set; } = "Demo";
    public string Endpoint { get; set; } = "http://localhost:14000";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string ConnectionString { get; set; } =
        "Host=localhost;Port=4003;Database=postgres;Username=observatory_ro;Password=observatory_ro_dev";
    public int MaxPooledDatabases { get; set; } = 8;
    public int CommandTimeoutSeconds { get; set; } = 3;
}

