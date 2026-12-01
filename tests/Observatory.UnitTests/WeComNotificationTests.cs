using Observatory.Api.Modules.Alerting;

namespace Observatory.UnitTests;

public sealed class WeComNotificationTests
{
    [Fact]
    public void BuildPayload_uses_wecom_markdown_contract()
    {
        var payload = WeComNotification.BuildPayload(
            "critical",
            "CPU 使用率过高",
            "CPU 使用率 95% 超过阈值 90%");

        Assert.Equal("markdown", payload["msgtype"]);
        var markdown = Assert.IsType<Dictionary<string, object?>>(payload["markdown"]);
        Assert.Equal(
            "**[CRITICAL] CPU 使用率过高**\nCPU 使用率 95% 超过阈值 90%",
            markdown["content"]);
    }

    [Fact]
    public void IsSuccessfulResponse_accepts_errcode_zero()
    {
        Assert.True(WeComNotification.IsSuccessfulResponse("""{"errcode":0,"errmsg":"ok"}"""));
    }

    [Fact]
    public void IsSuccessfulResponse_rejects_business_error()
    {
        Assert.False(
            WeComNotification.IsSuccessfulResponse(
                """{"errcode":93000,"errmsg":"invalid webhook url"}"""));
    }

    [Fact]
    public void IsSuccessfulResponse_rejects_non_json_body()
    {
        Assert.False(WeComNotification.IsSuccessfulResponse("<html>error</html>"));
    }
}
