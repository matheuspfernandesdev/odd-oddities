namespace OddOddities.Domain.Interfaces;

/// <summary>
/// Port that supplies the Meta (Instagram) access token currently in effect (RF-03, ADR-006).
/// The token renewed by <see cref="ITokenRenewalPort"/> is persisted in the database, so the
/// publishing adapter must resolve it through this port instead of reading configuration directly.
/// </summary>
public interface IMetaAccessTokenProvider
{
    /// <summary>
    /// Returns the token to use for Meta API calls: the renewed token stored in the database
    /// while it derives from the configured token, otherwise the configured token.
    /// </summary>
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);
}
