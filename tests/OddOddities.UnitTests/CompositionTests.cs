using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OddOddities.Application.DependencyInjection;
using OddOddities.Application.Pipeline;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Data;
using OddOddities.Infrastructure.DependencyInjection;

namespace OddOddities.UnitTests;

/// <summary>
/// Guards the dependency graph of the pipeline and the Meta token services, so a missing
/// registration fails here and not at the first scheduled run in production.
/// </summary>
public class CompositionTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.Configure<AppConfiguration>(o =>
        {
            o.Meta.AccessToken = "configured-token";
            o.Meta.InstagramUserId = "ig-user";
            o.OpenRouter.ApiKey = "key";
        });
        services.Configure<MinioConfiguration>(o =>
        {
            o.Endpoint = "https://storage.example.com";
            o.PublicEndpoint = "https://storage.example.com";
            o.AccessKey = "access";
            o.SecretKey = "secret";
        });
        services.Configure<TokenEncryptionConfiguration>(o => o.Key = "0123456789abcdef0123456789abcdef");

        services.AddDbContext<OddOdditiesDbContext>(o => o.UseInMemoryDatabase($"composition-{Guid.NewGuid():N}"));
        services.AddApplicationServices();
        services.AddInfrastructureServices();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
    }

    [Fact]
    public void PipelineOrchestrator_ResolvesWithAllItsDependencies()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var orchestrator = scope.ServiceProvider.GetRequiredService<PipelineOrchestrator>();

        orchestrator.Should().NotBeNull();
    }

    [Fact]
    public async Task MetaTokenServices_ResolveAndUseTheConfiguredTokenWhenNothingIsStored()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ITokenRenewalPort>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IInstagramPublishingPort>().Should().NotBeNull();

        var tokenProvider = scope.ServiceProvider.GetRequiredService<IMetaAccessTokenProvider>();
        var token = await tokenProvider.GetAccessTokenAsync();

        token.Should().Be("configured-token");
    }

    [Fact]
    public void TokenEncryption_UsesTheConfiguredKey()
    {
        using var provider = BuildProvider();

        var encryption = provider.GetRequiredService<ITokenEncryptionPort>();

        encryption.Decrypt(encryption.Encrypt("token")).Should().Be("token");
    }
}
