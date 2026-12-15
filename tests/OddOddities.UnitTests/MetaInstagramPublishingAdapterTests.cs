using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

public class MetaInstagramPublishingAdapterTests
{
    private readonly StubHandler _handler = new();
    private readonly IMetaAccessTokenProvider _tokenProvider = Substitute.For<IMetaAccessTokenProvider>();

    public MetaInstagramPublishingAdapterTests()
    {
        _tokenProvider.GetAccessTokenAsync(Arg.Any<CancellationToken>()).Returns("provider-token");
    }

    private MetaInstagramPublishingAdapter CreateAdapter()
        => new(
            new HttpClient(_handler),
            Options.Create(new AppConfiguration
            {
                Meta = new MetaConfiguration
                {
                    InstagramUserId = "ig-user",
                    AccessToken = "configured-token"
                }
            }),
            _tokenProvider,
            NullLogger<MetaInstagramPublishingAdapter>.Instance);

    [Fact]
    public async Task ApiCalls_UseTheTokenFromTheProviderInsteadOfTheConfiguredOne()
    {
        _handler.Body = """{"id":"123","status_code":"FINISHED","permalink":"https://www.instagram.com/p/x/"}""";
        var adapter = CreateAdapter();

        await adapter.CreateMediaContainerAsync("https://img.example.com/a.jpg", "caption");
        await adapter.PublishMediaAsync("123");
        await adapter.GetContainerStatusAsync("123");
        await adapter.GetMediaStatusAsync("456");

        _handler.Requests.Should().HaveCount(4);
        _handler.Requests.Should().OnlyContain(u => u.Query.Contains("access_token=provider-token"));
        _handler.Requests.Should().NotContain(u => u.Query.Contains("configured-token"));
    }

    [Fact]
    public async Task ReelsAndCommentCalls_UseTheTokenFromTheProviderInsteadOfTheConfiguredOne()
    {
        // ADR-012: every call must use the provider's (renewed) token. Reels and comments used
        // the configured token directly before the MVP 2 merge, so they would break once it expires.
        _handler.Body = """{"id":"123","data":[]}""";
        var adapter = CreateAdapter();

        await adapter.CreateReelsContainerAsync("https://vid.example.com/a.mp4", "caption");
        await adapter.GetCommentsAsync("media-1");
        await adapter.ReplyToCommentAsync("comment-1", "Thanks for the suggestion!");

        _handler.Requests.Should().HaveCount(3);
        _handler.Requests.Should().OnlyContain(u => u.Query.Contains("access_token=provider-token"));
        _handler.Requests.Should().NotContain(u => u.Query.Contains("configured-token"));
    }

    [Fact]
    public async Task RefreshAccessToken_UsesTheGivenTokenAndReturnsTheRenewedOne()
    {
        _handler.Body = """{"access_token":"renewed-token","token_type":"bearer","expires_in":5183944}""";
        var adapter = CreateAdapter();

        var before = DateTime.UtcNow;
        var (newToken, expiresAt) = await adapter.RefreshAccessTokenAsync("token-being-refreshed");

        newToken.Should().Be("renewed-token");
        expiresAt.Should().BeCloseTo(before.AddSeconds(5183944), TimeSpan.FromSeconds(30));
        _handler.Requests.Should().ContainSingle()
            .Which.Query.Should().Contain("access_token=token-being-refreshed");
    }

    [Fact]
    public async Task ApiCalls_MetaRejectsTheToken_ThrowsWithTheErrorBodyForDiagnosis()
    {
        // TokenRenewalService recognises an expired token by the "code":190 fragment of this message.
        _handler.Status = HttpStatusCode.BadRequest;
        _handler.Body = """{"error":{"message":"Error validating access token: Session has expired","type":"OAuthException","code":190}}""";
        var adapter = CreateAdapter();

        var act = () => adapter.CreateMediaContainerAsync("https://img.example.com/a.jpg", "caption");

        var exception = (await act.Should().ThrowAsync<HttpRequestException>()).Which;
        exception.Message.Should().Contain("\"code\":190");
        exception.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        public string Body { get; set; } = "{}";

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);

            return Task.FromResult(new HttpResponseMessage(Status)
            {
                Content = new StringContent(Body)
            });
        }
    }
}
