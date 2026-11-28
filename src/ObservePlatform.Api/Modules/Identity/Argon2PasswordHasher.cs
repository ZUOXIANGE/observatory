using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ObservePlatform.Api.Modules.Identity;

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string hash, string password);
}

public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const int MemorySizeKb = 64 * 1024;
    private const int Iterations = 3;
    private const int Parallelism = 2;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, MemorySizeKb, Iterations, Parallelism, HashBytes);

        return string.Create(
            null,
            $"$argon2id$v=19$m={MemorySizeKb},t={Iterations},p={Parallelism}${ToBase64(salt)}${ToBase64(hash)}");
    }

    public bool Verify(string hash, string password)
    {
        if (string.IsNullOrWhiteSpace(hash) || password is null)
        {
            return false;
        }

        var parts = hash.Split('$', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[0] != "argon2id" || parts[1] != "v=19")
        {
            return false;
        }

        var parameters = parts[2].Split(',');
        if (!TryReadParameter(parameters, "m", out var memorySizeKb) ||
            !TryReadParameter(parameters, "t", out var iterations) ||
            !TryReadParameter(parameters, "p", out var parallelism))
        {
            return false;
        }

        try
        {
            var salt = FromBase64(parts[3]);
            var expected = FromBase64(parts[4]);
            var actual = Derive(password, salt, memorySizeKb, iterations, parallelism, expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(
        string password,
        byte[] salt,
        int memorySizeKb,
        int iterations,
        int parallelism,
        int length)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            using var argon2 = new Argon2id(passwordBytes)
            {
                Salt = salt,
                MemorySize = memorySizeKb,
                Iterations = iterations,
                DegreeOfParallelism = parallelism,
            };

            return argon2.GetBytes(length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static bool TryReadParameter(string[] parameters, string name, out int value)
    {
        var prefix = name + "=";
        var raw = parameters.FirstOrDefault(item => item.StartsWith(prefix, StringComparison.Ordinal));
        return int.TryParse(raw?[prefix.Length..], out value) && value > 0;
    }

    private static string ToBase64(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(normalized.Length + ((4 - normalized.Length % 4) % 4), '=');
        return Convert.FromBase64String(normalized);
    }
}

