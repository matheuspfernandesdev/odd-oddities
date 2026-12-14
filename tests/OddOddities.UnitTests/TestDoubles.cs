using System.Security.Cryptography;
using System.Text;
using OddOddities.Domain.Entities;
using OddOddities.Domain.Interfaces;

namespace OddOddities.UnitTests;

/// <summary>
/// In-memory ISystemSettingRepository for tests of the Meta token services.
/// </summary>
internal sealed class FakeSystemSettingRepository : ISystemSettingRepository
{
    private readonly Dictionary<string, SystemSetting> _items = new();

    /// <summary>When set, every upsert fails, simulating a database error.</summary>
    public bool ThrowOnUpsert { get; set; }

    /// <summary>When set, every read fails, simulating a database error.</summary>
    public bool ThrowOnRead { get; set; }

    public IReadOnlyCollection<SystemSetting> All => _items.Values;

    public SystemSetting? Get(string key) => _items.GetValueOrDefault(key);

    public void Seed(string key, string value, bool isEncrypted = false)
        => _items[key] = new SystemSetting { Key = key, Value = value, IsEncrypted = isEncrypted };

    public Task<SystemSetting?> GetByIdAsync(string key, CancellationToken cancellationToken = default)
    {
        if (ThrowOnRead)
        {
            throw new InvalidOperationException("database unavailable");
        }

        return Task.FromResult(_items.GetValueOrDefault(key));
    }

    public Task<IReadOnlyList<SystemSetting>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SystemSetting>>(_items.Values.ToList());

    public Task UpsertAsync(SystemSetting setting, CancellationToken cancellationToken = default)
    {
        if (ThrowOnUpsert)
        {
            throw new InvalidOperationException("database unavailable");
        }

        _items[setting.Key] = setting;
        return Task.CompletedTask;
    }
}

/// <summary>
/// Reversible fake: "enc:" + plaintext. Anything else fails to decrypt, like a wrong key would.
/// </summary>
internal sealed class FakeTokenEncryption : ITokenEncryptionPort
{
    private const string Prefix = "enc:";

    public string Encrypt(string plainText) => Prefix + plainText;

    public string Decrypt(string cipherText)
        => cipherText.StartsWith(Prefix, StringComparison.Ordinal)
            ? cipherText[Prefix.Length..]
            : throw new CryptographicException("cannot decrypt");
}

internal static class TokenTestHelper
{
    /// <summary>
    /// Pins the stored fingerprint contract (hex SHA-256 of the configured token) independently
    /// of the production helper.
    /// </summary>
    public static string Fingerprint(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
