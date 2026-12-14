using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OddOddities.Domain.Constants;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;

namespace OddOddities.Infrastructure.Adapters;

/// <summary>
/// Resolves the Meta access token in effect (RF-03, ADR-006): the renewed token stored
/// (encrypted) in SystemSettings while it derives from the configured token, otherwise the
/// configured token (META_ACCESS_TOKEN). Any problem reading the stored token falls back to the
/// configured one, so token storage can never make publishing worse than it was before.
/// </summary>
public sealed class MetaAccessTokenProvider : IMetaAccessTokenProvider
{
    private readonly ISystemSettingRepository _repository;
    private readonly ITokenEncryptionPort _encryption;
    private readonly MetaConfiguration _config;
    private readonly ILogger<MetaAccessTokenProvider> _logger;

    public MetaAccessTokenProvider(
        ISystemSettingRepository repository,
        ITokenEncryptionPort encryption,
        IOptions<AppConfiguration> options,
        ILogger<MetaAccessTokenProvider> logger)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _encryption = encryption ?? throw new ArgumentNullException(nameof(encryption));
        _config = options?.Value?.Meta ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        var configuredToken = _config.AccessToken;

        try
        {
            var stored = await _repository.GetByIdAsync(TokenConstants.MetaTokenKey, cancellationToken);
            if (stored is null)
            {
                return configuredToken;
            }

            var sourceHash = await _repository.GetByIdAsync(TokenConstants.MetaTokenSourceHashKey, cancellationToken);
            if (!StoredMetaToken.IsUsable(stored, sourceHash, configuredToken))
            {
                _logger.LogDebug(
                    "Stored Meta token does not derive from the configured token; using the configured token");

                return configuredToken;
            }

            return _encryption.Decrypt(stored.Value);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                ex,
                "Could not read the stored Meta token; falling back to the configured token");

            return configuredToken;
        }
    }
}
