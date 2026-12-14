using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OddOddities.Domain.Constants;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

public class MetaAccessTokenProviderTests
{
    private const string Configured = "configured-token";

    private readonly FakeSystemSettingRepository _settings = new();
    private readonly FakeTokenEncryption _encryption = new();

    private MetaAccessTokenProvider CreateProvider(string configuredToken = Configured)
        => new(
            _settings,
            _encryption,
            Options.Create(new AppConfiguration { Meta = new MetaConfiguration { AccessToken = configuredToken } }),
            NullLogger<MetaAccessTokenProvider>.Instance);

    private void SeedStoredToken(string token, string derivedFrom)
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "enc:" + token, isEncrypted: true);
        _settings.Seed(TokenConstants.MetaTokenSourceHashKey, TokenTestHelper.Fingerprint(derivedFrom));
    }

    [Fact]
    public async Task GetAccessToken_NothingStored_ReturnsConfiguredToken()
    {
        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be(Configured);
    }

    [Fact]
    public async Task GetAccessToken_StoredTokenDerivesFromConfigured_ReturnsStoredToken()
    {
        SeedStoredToken("renewed-token", derivedFrom: Configured);

        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be("renewed-token");
    }

    [Fact]
    public async Task GetAccessToken_ConfiguredTokenWasReplaced_IgnoresStoredToken()
    {
        // The operator generated a new token after the old one expired and redeployed.
        SeedStoredToken("stale-renewed-token", derivedFrom: "previous-configured-token");

        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be(Configured);
    }

    [Fact]
    public async Task GetAccessToken_StoredTokenWithoutSourceFingerprint_ReturnsConfiguredToken()
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "enc:renewed-token", isEncrypted: true);

        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be(Configured);
    }

    [Fact]
    public async Task GetAccessToken_StoredTokenCannotBeDecrypted_FallsBackToConfiguredToken()
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "not-decryptable", isEncrypted: true);
        _settings.Seed(TokenConstants.MetaTokenSourceHashKey, TokenTestHelper.Fingerprint(Configured));

        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be(Configured);
    }

    [Fact]
    public async Task GetAccessToken_DatabaseUnavailable_FallsBackToConfiguredToken()
    {
        _settings.ThrowOnRead = true;

        var token = await CreateProvider().GetAccessTokenAsync();

        token.Should().Be(Configured);
    }

    [Fact]
    public async Task GetAccessToken_NoConfiguredToken_UsesStoredToken()
    {
        _settings.Seed(TokenConstants.MetaTokenKey, "enc:renewed-token", isEncrypted: true);

        var token = await CreateProvider(configuredToken: string.Empty).GetAccessTokenAsync();

        token.Should().Be("renewed-token");
    }

    [Fact]
    public async Task GetAccessToken_CancellationRequested_Propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var repository = Substitute.For<ISystemSettingRepository>();
        repository.GetByIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var provider = new MetaAccessTokenProvider(
            repository,
            _encryption,
            Options.Create(new AppConfiguration { Meta = new MetaConfiguration { AccessToken = Configured } }),
            NullLogger<MetaAccessTokenProvider>.Instance);

        var act = () => provider.GetAccessTokenAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
