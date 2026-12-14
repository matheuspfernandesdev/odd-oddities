using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OddOddities.Application.Abstractions;
using OddOddities.Domain.Constants;
using OddOddities.Domain.Entities;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;

namespace OddOddities.Infrastructure.Adapters;

/// <summary>
/// Automatic Meta token renewal (RF-03, BR-010, ADR-006). Runs at the start of each pipeline
/// execution and refreshes the token via the Meta Graph API when less than
/// <see cref="TokenConstants.RenewalThresholdDays"/> days remain, or when the expiry is unknown.
/// The renewed token is encrypted with AES-256-GCM and persisted in SystemSettings, where
/// <see cref="MetaAccessTokenProvider"/> picks it up.
/// </summary>
/// <remarks>
/// The configured token (META_ACCESS_TOKEN) is the starting point. Its expiry is unknown until
/// a refresh succeeds and returns <c>expires_in</c>, so the refresh is attempted on every run
/// until then. Meta only refreshes tokens that are at least 24 hours old and not yet expired;
/// a rejected refresh is logged and retried on the next run, never thrown.
/// </remarks>
public sealed class TokenRenewalService : ITokenRenewalPort
{
    private readonly ISystemSettingRepository _repository;
    private readonly ITokenEncryptionPort _encryptionService;
    private readonly IInstagramPublishingPort _instagramPort;
    private readonly IClock _clock;
    private readonly MetaConfiguration _config;
    private readonly ILogger<TokenRenewalService> _logger;

    public TokenRenewalService(
        ISystemSettingRepository repository,
        ITokenEncryptionPort encryptionService,
        IInstagramPublishingPort instagramPort,
        IClock clock,
        IOptions<AppConfiguration> options,
        ILogger<TokenRenewalService> logger)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _instagramPort = instagramPort ?? throw new ArgumentNullException(nameof(instagramPort));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _config = options?.Value?.Meta ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<bool> RenewTokenIfNeededAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Checking Meta token expiry status");

        var configuredToken = _config.AccessToken;

        var (currentToken, expiresAt) = await ResolveCurrentTokenAsync(configuredToken, cancellationToken);

        if (string.IsNullOrWhiteSpace(currentToken))
        {
            _logger.LogWarning(
                "No Meta access token available (neither stored nor configured); nothing to renew");
            return false;
        }

        if (expiresAt is { } knownExpiry)
        {
            var daysUntilExpiry = (knownExpiry - _clock.UtcNow).TotalDays;

            if (daysUntilExpiry > TokenConstants.RenewalThresholdDays)
            {
                _logger.LogInformation(
                    "Meta token still valid for {DaysUntilExpiry:F1} days (threshold: {Threshold} days)",
                    daysUntilExpiry,
                    TokenConstants.RenewalThresholdDays);
                return false;
            }

            _logger.LogInformation(
                "Meta token expires in {DaysUntilExpiry:F1} days, initiating renewal",
                daysUntilExpiry);
        }
        else
        {
            _logger.LogInformation(
                "Meta token expiry is unknown (token comes from configuration), attempting a refresh to learn it");
        }

        (string NewToken, DateTime ExpiresAt) refreshed;

        try
        {
            refreshed = await _instagramPort.RefreshAccessTokenAsync(currentToken, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogRefreshFailure(ex);
            return false;
        }

        if (string.IsNullOrEmpty(refreshed.NewToken))
        {
            _logger.LogError("Failed to refresh Meta token: empty token returned");
            return false;
        }

        try
        {
            await PersistAsync(refreshed.NewToken, refreshed.ExpiresAt, configuredToken, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(
                ex,
                "Meta token was refreshed but could not be stored (check TOKEN_ENCRYPTION_KEY and the database); " +
                "the previous token stays in use");
            return false;
        }

        _logger.LogInformation(
            "Meta token renewed successfully, expires at {ExpiresAt:O}",
            refreshed.ExpiresAt);

        return true;
    }

    /// <summary>
    /// Picks the token to refresh: the stored one while it derives from the configured token
    /// (with its known expiry), otherwise the configured one (expiry unknown).
    /// </summary>
    private async Task<(string Token, DateTime? ExpiresAt)> ResolveCurrentTokenAsync(
        string configuredToken,
        CancellationToken cancellationToken)
    {
        var stored = await _repository.GetByIdAsync(TokenConstants.MetaTokenKey, cancellationToken);
        var sourceHash = await _repository.GetByIdAsync(TokenConstants.MetaTokenSourceHashKey, cancellationToken);

        if (!StoredMetaToken.IsUsable(stored, sourceHash, configuredToken))
        {
            return (configuredToken, null);
        }

        try
        {
            var token = _encryptionService.Decrypt(stored!.Value);
            var expiresAtSetting = await _repository.GetByIdAsync(TokenConstants.MetaTokenExpiresAtKey, cancellationToken);

            return (token, ParseExpiry(expiresAtSetting));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(
                ex,
                "Stored Meta token could not be decrypted (check TOKEN_ENCRYPTION_KEY); using the configured token");

            return (configuredToken, null);
        }
    }

    private DateTime? ParseExpiry(SystemSetting? setting)
    {
        if (setting is null)
        {
            return null;
        }

        if (DateTime.TryParse(
                setting.Value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }

        _logger.LogError(
            "Invalid token expiry date format in SystemSettings: {Value}",
            setting.Value);

        return null;
    }

    /// <summary>
    /// Writes the token first and the source fingerprint last, so a partial failure never makes
    /// the provider trust a stored token that was not fully recorded.
    /// </summary>
    private async Task PersistAsync(
        string newToken,
        DateTime expiresAt,
        string configuredToken,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;

        await _repository.UpsertAsync(
            new SystemSetting
            {
                Key = TokenConstants.MetaTokenKey,
                Value = _encryptionService.Encrypt(newToken),
                IsEncrypted = true,
                Description = "Meta Graph API access token (AES-256-GCM encrypted)",
                UpdatedAt = now
            },
            cancellationToken);

        await _repository.UpsertAsync(
            new SystemSetting
            {
                Key = TokenConstants.MetaTokenExpiresAtKey,
                Value = expiresAt.ToString("O", CultureInfo.InvariantCulture),
                IsEncrypted = false,
                Description = "Meta token expiry date (ISO 8601 UTC)",
                UpdatedAt = now
            },
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(configuredToken))
        {
            await _repository.UpsertAsync(
                new SystemSetting
                {
                    Key = TokenConstants.MetaTokenSourceHashKey,
                    Value = StoredMetaToken.Fingerprint(configuredToken),
                    IsEncrypted = false,
                    Description = "SHA-256 of the configured Meta token the stored token derives from",
                    UpdatedAt = now
                },
                cancellationToken);
        }
    }

    private void LogRefreshFailure(Exception exception)
    {
        // Meta answers an expired or invalid token with OAuthException code 190.
        if (exception.Message.Contains("\"code\":190", StringComparison.Ordinal))
        {
            _logger.LogError(
                exception,
                "Meta token is expired or invalid and cannot be refreshed. Generate a new token and update " +
                "META_ACCESS_TOKEN (docs/instagram-api.md, section 16)");
            return;
        }

        _logger.LogWarning(
            exception,
            "Meta token refresh failed (tokens must be at least 24 hours old to refresh); will retry on the next run");
    }
}
