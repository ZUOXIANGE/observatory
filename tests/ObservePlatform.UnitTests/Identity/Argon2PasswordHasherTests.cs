using ObservePlatform.Api.Modules.Identity;

namespace ObservePlatform.UnitTests.Identity;

public sealed class Argon2PasswordHasherTests
{
    private readonly Argon2PasswordHasher _hasher = new();

    [Fact]
    public void Hash_does_not_store_the_plaintext_password()
    {
        const string password = "CorrectHorseBatteryStaple!";

        var hash = _hasher.Hash(password);

        Assert.NotEqual(password, hash);
        Assert.DoesNotContain(password, hash, StringComparison.Ordinal);
        Assert.StartsWith("$argon2id$", hash, StringComparison.Ordinal);
    }

    [Fact]
    public void Verify_accepts_only_the_original_password()
    {
        const string password = "CorrectHorseBatteryStaple!";
        var hash = _hasher.Hash(password);

        Assert.True(_hasher.Verify(hash, password));
        Assert.False(_hasher.Verify(hash, "wrong"));
    }
}

