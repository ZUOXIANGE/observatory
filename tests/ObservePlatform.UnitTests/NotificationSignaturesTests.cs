using System.Text;
using ObservePlatform.Api.Modules.Alerting;

namespace ObservePlatform.UnitTests;

public sealed class NotificationSignaturesTests
{
    [Fact]
    public void DingTalk_signature_matches_platform_hmac_contract()
    {
        var signature = NotificationSignatures.DingTalk("1700000000", "secret");

        Assert.Equal("vli3/GfD4kJTUyxxBD82mmmq4rnrfhhcCjvn2rP9x7o=", signature);
    }

    [Fact]
    public void Feishu_signature_matches_platform_hmac_contract()
    {
        var signature = NotificationSignatures.Feishu("1700000000", "secret");

        Assert.Equal("fiWS2+gh28DOydAv7hzONH/mDn9+b1Y4Y5ivXWXy8vA=", signature);
    }

    [Fact]
    public void Webhook_signature_covers_timestamp_and_body()
    {
        var signature = NotificationSignatures.Webhook(
            "1700000000",
            "secret",
            Encoding.UTF8.GetBytes("""{"a":1}"""));

        Assert.Equal(
            "sha256=49f24e537407743fa4a0242bb63b94b9a47ee99cbbe071ccd8a22550ae411686",
            signature);
    }
}
