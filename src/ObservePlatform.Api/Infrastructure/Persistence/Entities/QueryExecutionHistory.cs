namespace ObservePlatform.Api.Infrastructure.Persistence.Entities;

public sealed class QueryExecutionHistory
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public required string SqlText { get; set; }
    public int RowLimit { get; set; }
    public int RowCount { get; set; }
    public bool Truncated { get; set; }
    public double DurationMs { get; set; }
    public required string Outcome { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset ExecutedAt { get; set; }
}
