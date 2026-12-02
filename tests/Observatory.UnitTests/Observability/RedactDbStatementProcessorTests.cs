using System.Diagnostics;
using Observatory.Api.Infrastructure.Observability;

namespace Observatory.UnitTests.Observability;

public sealed class RedactDbStatementProcessorTests
{
    [Fact]
    public void Removes_database_statement_when_recording_is_disabled()
    {
        using var activity = CreateActivity();

        new RedactDbStatementProcessor(new ObservabilityOptions())
            .OnEnd(activity);

        Assert.Null(activity.GetTagItem("db.statement"));
        Assert.Null(activity.GetTagItem("db.query.text"));
        Assert.Null(activity.GetTagItem("db.connection_string"));
        Assert.Null(activity.GetTagItem("db.npgsql.data_source"));
    }

    [Fact]
    public void Keeps_database_statement_when_recording_is_enabled()
    {
        using var activity = CreateActivity();

        new RedactDbStatementProcessor(new ObservabilityOptions
        {
            RecordDbStatement = true,
        }).OnEnd(activity);

        Assert.Equal("SELECT 1", activity.GetTagItem("db.statement"));
    }

    private static Activity CreateActivity()
    {
        var activity = new Activity("db.command");
        activity.SetTag("db.statement", "SELECT 1");
        activity.SetTag("db.query.text", "SELECT 1");
        activity.SetTag("db.connection_string", "Host=localhost");
        activity.SetTag("db.npgsql.data_source", "Host=localhost");
        activity.Start();
        return activity;
    }
}
