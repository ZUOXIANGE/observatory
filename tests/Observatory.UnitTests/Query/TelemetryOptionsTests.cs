using Observatory.Api.Modules.Query;

namespace Observatory.UnitTests.Query;

public sealed class TelemetryOptionsTests
{
    [Fact]
    public void Rejects_reusing_the_administrative_account_for_queries()
    {
        var options = new TelemetryOptions
        {
            Driver = "GreptimeHttp",
            RequireDedicatedQueryAccount = true,
            Username = "observatory_admin",
            AdminUsername = "observatory_admin",
        };

        Assert.Throws<InvalidOperationException>(options.ValidateAccountSeparation);
    }

    [Fact]
    public void Accepts_a_distinct_read_only_query_account()
    {
        var options = new TelemetryOptions
        {
            Driver = "GreptimeHttp",
            RequireDedicatedQueryAccount = true,
            Username = "observatory_ro",
            AdminUsername = "observatory_admin",
        };

        options.ValidateAccountSeparation();
    }
}
