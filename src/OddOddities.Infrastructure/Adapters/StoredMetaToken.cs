using System.Security.Cryptography;
using System.Text;
using OddOddities.Domain.Entities;

namespace OddOddities.Infrastructure.Adapters;

/// <summary>
/// Rules shared by the token provider and the renewal service for deciding whether the renewed
/// token stored in SystemSettings may be used instead of the configured one.
/// </summary>
internal static class StoredMetaToken
{
    /// <summary>
    /// SHA-256 fingerprint (hex) of a token. Stored next to the renewed token so that a later
    /// change of the configured token can be detected without keeping the configured token itself.
    /// </summary>
    public static string Fingerprint(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// The stored token is trusted only while it derives from the configured token. When an
    /// operator replaces the configured token (new token after an expiry), the fingerprints
    /// differ and the configured token wins; without this a stale stored token would silently
    /// override the new one.
    /// </summary>
    public static bool IsUsable(SystemSetting? stored, SystemSetting? sourceHash, string? configuredToken)
    {
        if (stored is null || string.IsNullOrWhiteSpace(stored.Value))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(configuredToken))
        {
            return true;
        }

        return sourceHash is not null
            && string.Equals(sourceHash.Value, Fingerprint(configuredToken), StringComparison.Ordinal);
    }
}
