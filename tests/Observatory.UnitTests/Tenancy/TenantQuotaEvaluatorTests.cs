using Observatory.Api.Infrastructure.Persistence.Entities;
using Observatory.Api.Modules.Tenancy;

namespace Observatory.UnitTests.Tenancy;

public sealed class TenantQuotaEvaluatorTests
{
    [Fact]
    public void Marks_a_tenant_exceeded_when_series_budget_is_crossed()
    {
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant",
            Slug = "tenant",
            StorageDatabase = "t_tenant",
            MetricSeriesLimit = 100,
        };

        var result = TenantQuotaEvaluator.Evaluate(
            tenant,
            new TenantUsageSnapshot(
                IngestRowsPerSecond: 10,
                DailyIngestRows: 100,
                StorageBytes: 100,
                MetricSeries: 101,
                MetricSeriesComplete: true));

        Assert.Equal("exceeded", result.Status);
        Assert.Contains("指标 series", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Leaves_ingestion_enabled_when_enforcement_is_disabled()
    {
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant",
            Slug = "tenant",
            StorageDatabase = "t_tenant",
            QuotaEnforcementEnabled = false,
        };

        var result = TenantQuotaEvaluator.Evaluate(
            tenant,
            new TenantUsageSnapshot(
                IngestRowsPerSecond: double.MaxValue,
                DailyIngestRows: long.MaxValue,
                StorageBytes: long.MaxValue,
                MetricSeries: long.MaxValue,
                MetricSeriesComplete: false));

        Assert.Equal("disabled", result.Status);
    }
}
