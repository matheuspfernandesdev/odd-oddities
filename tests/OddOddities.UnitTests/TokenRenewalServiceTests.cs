using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OddOddities.Application.Abstractions;
using OddOddities.Domain.Constants;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

public class TokenRenewalServiceTests
{
    private const string Configured = "configured-token";

    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeSystemSettingRepository _settings = new();
    private readonly FakeTokenEncryption _encryption = new();
    private readonly IInstagramPublishingPort _instagram = Substitute.For<IInstagramPublishingPort>();
    private readonly IClock _clock = Substitute.For<IClock>();

    public TokenRenewalServiceTests()
    {
        _clock.UtcNow.Returns(Now);
    }

    private TokenRenewalService CreateService(string configuredToken = Configured)
        => new(
            _settings,
            _encryption,
            _instagram,
            _clock,
            Options.Create(new AppConfiguration { Meta = new MetaConfiguration { AccessToken = configuredToken } }),
            NullLogger<TokenRenewalService>.Instance);

    private void SeedStoredToken(string token, string derivedFrom, DateTime? expiresAt)
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "enc:" + token, isEncrypted: true);
        _settings.Seed(TokenConstants.MetaTokenSourceHashKey, TokenTestHelper.Fingerprint(derivedFrom));

        if (expiresAt is { } expiry)
        {
            _settings.Seed(TokenConstants.MetaTokenExpiresAtKey, expiry.ToString("O", CultureInfo.InvariantCulture));
        }
    }

    private void RefreshReturns(string currentToken, string newToken, DateTime expiresAt)
        => _instagram.RefreshAccessTokenAsync(currentToken, Arg.Any<CancellationToken>())
            .Returns((newToken, expiresAt));

    private DateTime StoredExpiry()
        => DateTime.Parse(
            _settings.Get(TokenConstants.MetaTokenExpiresAtKey)!.Value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);

    [Fact]
    public async Task Renew_OnlyConfiguredToken_RefreshesAndStoresEncryptedTokenExpiryAndSourceFingerprint()
    {
        RefreshReturns(Configured, "renewed-token", Now.AddDays(60));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeTrue();

        var token = _settings.Get(TokenConstants.MetaTokenKey)!;
        token.Value.Should().Be("enc:renewed-token");
        token.IsEncrypted.Should().BeTrue();

        StoredExpiry().Should().Be(Now.AddDays(60));
        _settings.Get(TokenConstants.MetaTokenSourceHashKey)!.Value
            .Should().Be(TokenTestHelper.Fingerprint(Configured));
    }

    [Fact]
    public async Task Renew_RefreshRejectedBecauseTokenIsTooNew_ReturnsFalseAndStoresNothing()
    {
        _instagram.RefreshAccessTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException(
                "Meta refresh_access_token failed with 400 (Bad Request): token must be at least 24 hours old"));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeFalse();
        _settings.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Renew_TokenExpired_ReturnsFalseWithoutThrowing()
    {
        _instagram.RefreshAccessTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException(
                "Meta refresh_access_token failed with 400 (Bad Request): " +
                "{\"error\":{\"message\":\"Error validating access token: Session has expired\",\"type\":\"OAuthException\",\"code\":190}}"));

        var act = () => CreateService().RenewTokenIfNeededAsync();

        (await act.Should().NotThrowAsync()).Subject.Should().BeFalse();
        _settings.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Renew_NoTokenAnywhere_DoesNotCallMeta()
    {
        var renewed = await CreateService(configuredToken: string.Empty).RenewTokenIfNeededAsync();

        renewed.Should().BeFalse();
        await _instagram.DidNotReceive().RefreshAccessTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Renew_StoredTokenFarFromExpiry_DoesNotRefresh()
    {
        SeedStoredToken("stored-token", derivedFrom: Configured, expiresAt: Now.AddDays(30));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeFalse();
        await _instagram.DidNotReceive().RefreshAccessTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Renew_StoredTokenWithinThreshold_RefreshesTheStoredToken()
    {
        SeedStoredToken("stored-token", derivedFrom: Configured, expiresAt: Now.AddDays(10));
        RefreshReturns("stored-token", "renewed-token", Now.AddDays(60));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeTrue();
        await _instagram.Received(1).RefreshAccessTokenAsync("stored-token", Arg.Any<CancellationToken>());
        _settings.Get(TokenConstants.MetaTokenKey)!.Value.Should().Be("enc:renewed-token");
        StoredExpiry().Should().Be(Now.AddDays(60));
    }

    [Fact]
    public async Task Renew_ConfiguredTokenWasReplaced_RefreshesTheNewConfiguredTokenAndRebasesStoredOne()
    {
        // Stored token is valid for 40 more days but derives from the previous configured token.
        SeedStoredToken("stale-token", derivedFrom: "previous-configured-token", expiresAt: Now.AddDays(40));
        RefreshReturns(Configured, "renewed-token", Now.AddDays(60));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeTrue();
        await _instagram.Received(1).RefreshAccessTokenAsync(Configured, Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().RefreshAccessTokenAsync("stale-token", Arg.Any<CancellationToken>());
        _settings.Get(TokenConstants.MetaTokenKey)!.Value.Should().Be("enc:renewed-token");
        _settings.Get(TokenConstants.MetaTokenSourceHashKey)!.Value
            .Should().Be(TokenTestHelper.Fingerprint(Configured));
    }

    [Fact]
    public async Task Renew_StoredTokenCannotBeDecrypted_RefreshesTheConfiguredToken()
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "not-decryptable", isEncrypted: true);
        _settings.Seed(TokenConstants.MetaTokenSourceHashKey, TokenTestHelper.Fingerprint(Configured));
        _settings.Seed(TokenConstants.MetaTokenExpiresAtKey, Now.AddDays(40).ToString("O", CultureInfo.InvariantCulture));
        RefreshReturns(Configured, "renewed-token", Now.AddDays(60));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeTrue();
        _settings.Get(TokenConstants.MetaTokenKey)!.Value.Should().Be("enc:renewed-token");
    }

    [Fact]
    public async Task Renew_StoredTokenWithoutExpiry_RefreshesToLearnIt()
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "enc:stored-token", isEncrypted: true);
        _settings.Seed(TokenConstants.MetaTokenSourceHashKey, TokenTestHelper.Fingerprint(Configured));
        RefreshReturns("stored-token", "renewed-token", Now.AddDays(60));

        var renewed = await CreateService().RenewTokenIfNeededAsync();

        renewed.Should().BeTrue();
        StoredExpiry().Should().Be(Now.AddDays(60));
    }

    [Fact]
    public async Task Renew_PersistFails_ReturnsFalseWithoutThrowing()
    {
        RefreshReturns(Configured, "renewed-token", Now.AddDays(60));
        _settings.ThrowOnUpsert = true;

        var act = () => CreateService().RenewTokenIfNeededAsync();

        (await act.Should().NotThrowAsync()).Subject.Should().BeFalse();
    }

    [Fact]
    public async Task Renew_CancellationRequested_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        _instagram.RefreshAccessTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var act = () => CreateService().RenewTokenIfNeededAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
