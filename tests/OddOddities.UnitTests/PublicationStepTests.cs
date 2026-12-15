using System.Net.Http;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OddOddities.Application.Pipeline;
using OddOddities.Application.Steps;
using OddOddities.Domain.Entities;
using OddOddities.Domain.Enums;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;

namespace OddOddities.UnitTests;

public class PublicationStepTests
{
    private const string ContainerId = "container-1";
    private const string MediaId = "media-9";
    private const string Permalink = "https://www.instagram.com/p/abc/";
    private const string VideoObjectKey = "video.mp4";

    private readonly IPresignedUrlPort _presignedUrl = Substitute.For<IPresignedUrlPort>();
    private readonly IInstagramPublishingPort _instagram = Substitute.For<IInstagramPublishingPort>();
    private readonly IPostRepository _postRepository = Substitute.For<IPostRepository>();
    private readonly IPublicationRepository _publicationRepository = Substitute.For<IPublicationRepository>();
    private readonly IMediaCommentPort _mediaComment = Substitute.For<IMediaCommentPort>();
    private readonly AppConfiguration _appConfig = new();

    private readonly Post _post = new() { Id = 42, Caption = "A caption", Status = PostStatus.ImageProcessed };
    private Publication? _created;

    private PublicationStep CreateStep()
    {
        _presignedUrl.GeneratePresignedUrlAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => $"https://storage.example.com/{callInfo.ArgAt<string>(0)}");

        _postRepository.GetByIdAsync(_post.Id, Arg.Any<CancellationToken>()).Returns(_post);

        _publicationRepository.GetByPostIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns((Publication?)null);

        _publicationRepository.CreateAsync(Arg.Any<Publication>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _created = ci.Arg<Publication>();
                return _created;
            });

        _instagram.CreateMediaContainerAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ContainerId);

        return new PublicationStep(
            _presignedUrl,
            _instagram,
            _postRepository,
            _publicationRepository,
            _mediaComment,
            Options.Create(_appConfig),
            NullLogger<PublicationStep>.Instance);
    }

    private static PipelineContext NewContext(long postId = 42)
    {
        var context = new PipelineContext
        {
            Text = new TextContext(postId, "content", "summary", "theme", "hash", "source", "caption"),
            Image = new ImageContext("image.png", 1080, 1080, 1000)
        };

        return context;
    }

    private static PipelineContext NewVideoContext(long postId = 42)
    {
        return new PipelineContext
        {
            IsVideoRun = true,
            Text = new TextContext(postId, "content", "summary", "theme", "hash", "source", "caption"),
            Video = new VideoContext(VideoObjectKey, 512_000, 5, 0.05m, "bytedance/seedance-2.0-mini")
        };
    }

    [Fact]
    public async Task Execute_ContainerFinishedAndPublished_MarksPostPublished()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        _post.Status.Should().Be(PostStatus.Published);
        _post.PublishedAt.Should().NotBeNull();

        _created.Should().NotBeNull();
        _created!.MetaMediaId.Should().Be(MediaId);
        _created.MetaMediaStatus.Should().Be("PUBLISHED");
        _created.MetaPermalink.Should().Be(Permalink);
    }

    [Fact]
    public async Task Execute_ContainerStillProcessing_KeepsPollingUntilFinished()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>())
            .Returns("PROCESSING", "FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        await _instagram.Received(2).GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_ContainerError_FailsWithoutPublishing()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("ERROR");

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("CONTAINER_FAILED");

        await _instagram.DidNotReceive().PublishMediaAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _post.Status.Should().Be(PostStatus.ImageProcessed);

        _created.Should().NotBeNull();
        _created!.MetaMediaId.Should().Be(ContainerId);
        _created.MetaMediaStatus.Should().Be("ERROR");
        _created.MetaMediaStatusCode.Should().Be("ERROR");
    }

    [Fact]
    public async Task Execute_PublishApiError_FailsAndRecordsContainerId()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Meta media_publish failed with 400 (Bad Request)"));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeFalse();
        result.FailureStep.Should().Be(FailureStep.InstagramApi);
        result.ErrorCode.Should().Be(nameof(HttpRequestException));
        result.FailureReason.Should().Contain("media_publish failed");

        _created.Should().NotBeNull();
        _created!.MetaMediaId.Should().Be(ContainerId);
        _created.MetaMediaStatus.Should().Be("ERROR");
        _post.Status.Should().Be(PostStatus.ImageProcessed);
    }

    [Fact]
    public async Task Execute_MediaReportedAsError_FailsWithPublicationFailed()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("ERROR", "ERROR", null));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be("PUBLICATION_FAILED");
        _created!.MetaMediaStatusCode.Should().Be("ERROR");
    }

    [Fact]
    public async Task Execute_ExistingPublication_IsUpdatedInsteadOfDuplicated()
    {
        var existing = new Publication
        {
            Id = 7,
            PostId = _post.Id,
            MetaMediaId = "old-media",
            MetaMediaStatus = "TIMEOUT",
            MetaMediaStatusCode = "TIMEOUT",
            AttemptCount = 1
        };

        var step = CreateStep();
        _publicationRepository.GetByPostIdAsync(_post.Id, Arg.Any<CancellationToken>()).Returns(existing);
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        await _publicationRepository.DidNotReceive().CreateAsync(Arg.Any<Publication>(), Arg.Any<CancellationToken>());
        await _publicationRepository.Received(1).UpdateAsync(existing, Arg.Any<CancellationToken>());

        existing.MetaMediaId.Should().Be(MediaId);
        existing.MetaMediaStatus.Should().Be("PUBLISHED");
        existing.AttemptCount.Should().Be(2);
    }

    [Fact]
    public async Task Execute_PermalinkUnavailable_StillSucceeds()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PENDING", "PENDING", null));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        _post.Status.Should().Be(PostStatus.Published);
        _created!.MetaPermalink.Should().BeNull();
    }

    [Fact]
    public async Task Execute_MediaStatusApiError_StillMarksPostPublished()
    {
        // Mirrors the production incident: media_publish succeeded but the follow-up
        // media status call failed (400 "Tried accessing nonexisting field"). The media
        // is live on Instagram, so the post must be marked Published, not Failed.
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException(
                "Meta media status failed with 400 (Bad Request): Tried accessing nonexisting field (status_code)"));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        result.FailureStep.Should().BeNull();
        _post.Status.Should().Be(PostStatus.Published);
        _post.PublishedAt.Should().NotBeNull();

        _created.Should().NotBeNull();
        _created!.MetaMediaId.Should().Be(MediaId);
        _created.MetaMediaStatus.Should().Be("PUBLISHED");
        _created.MetaMediaStatusCode.Should().Be("PUBLISHED");
        _created.MetaPermalink.Should().BeNull();
    }

    [Fact]
    public async Task Execute_HostShutdown_PropagatesCancellationAndLeavesPostUntouched()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>())
            .Returns("PROCESSING");

        using var shutdown = new CancellationTokenSource();
        shutdown.Cancel();

        var act = () => step.ExecuteAsync(NewContext(), shutdown.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await _postRepository.DidNotReceive().UpdateAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>());
        _post.Status.Should().Be(PostStatus.ImageProcessed);
    }

    [Fact]
    public async Task Execute_RepublishedPost_ClearsPreviousFailureDetails()
    {
        _post.Status = PostStatus.Failed;
        _post.FailureStep = FailureStep.InstagramApi;
        _post.FailureReason = "Publication failed: Meta media failed with 400 (Bad Request): token expired";
        _post.ErrorCode = nameof(HttpRequestException);
        _post.FailureDetails = _post.FailureReason;

        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        _post.Status.Should().Be(PostStatus.Published);
        _post.PublishedAt.Should().NotBeNull();
        _post.FailureStep.Should().BeNull();
        _post.FailureReason.Should().BeNull();
        _post.ErrorCode.Should().BeNull();
        _post.FailureDetails.Should().BeNull();
    }

    [Fact]
    public async Task Execute_VideoRun_CreatesReelsContainerFromVideoObjectKey()
    {
        var step = CreateStep();
        _instagram.CreateReelsContainerAsync(
                "https://storage.example.com/video.mp4",
                _post.Caption,
                Arg.Any<CancellationToken>())
            .Returns(ContainerId);
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewVideoContext());

        result.IsSuccess.Should().BeTrue();
        await _presignedUrl.Received(1).GeneratePresignedUrlAsync(VideoObjectKey, Arg.Any<CancellationToken>());
        await _instagram.Received(1).CreateReelsContainerAsync(
            "https://storage.example.com/video.mp4",
            _post.Caption,
            Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().CreateMediaContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());

        _post.Status.Should().Be(PostStatus.Published);
        _created.Should().NotBeNull();
        _created!.MetaMediaId.Should().Be(MediaId);
        _created.MetaMediaStatus.Should().Be("PUBLISHED");
    }

    [Fact]
    public async Task Execute_VideoRunWithoutVideoContext_FailsWithVideoGenerationStep()
    {
        var step = CreateStep();

        var context = NewVideoContext();
        context.Video = null;

        var result = await step.ExecuteAsync(context);

        result.IsSuccess.Should().BeFalse();
        result.FailureStep.Should().Be(FailureStep.VideoGeneration);
        result.ErrorCode.Should().Be("VIDEO_CONTEXT_MISSING");

        await _presignedUrl.DidNotReceive().GeneratePresignedUrlAsync(
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().CreateReelsContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().CreateMediaContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());

        _post.Status.Should().Be(PostStatus.ImageProcessed);
        _created.Should().BeNull();
    }

    [Fact]
    public async Task Execute_VideoRunWithEmptyObjectKey_FailsWithVideoGenerationStep()
    {
        var step = CreateStep();

        var context = NewVideoContext();
        context.Video = context.Video! with { ObjectKey = string.Empty };

        var result = await step.ExecuteAsync(context);

        result.IsSuccess.Should().BeFalse();
        result.FailureStep.Should().Be(FailureStep.VideoGeneration);
        result.ErrorCode.Should().Be("VIDEO_CONTEXT_MISSING");

        await _presignedUrl.DidNotReceive().GeneratePresignedUrlAsync(
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().CreateReelsContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());

        _created.Should().BeNull();
    }

    [Fact]
    public async Task Execute_ImageRun_DoesNotCreateReelsContainer()
    {
        var step = CreateStep();
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        await _presignedUrl.Received(1).GeneratePresignedUrlAsync("image.png", Arg.Any<CancellationToken>());
        await _instagram.Received(1).CreateMediaContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
        await _instagram.DidNotReceive().CreateReelsContainerAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    private static void WithSuggestion(PipelineContext context)
    {
        context.Suggestion = new SuggestionContext(
            Theme: "theme",
            Summary: "summary",
            AuthorUsername: "curious_fan",
            CommentId: "comment-77",
            SourceCommentText: "You should post about tardigrades!");
    }

    private void ArrangePublishedRun()
    {
        _instagram.GetContainerStatusAsync(ContainerId, Arg.Any<CancellationToken>()).Returns("FINISHED");
        _instagram.PublishMediaAsync(ContainerId, Arg.Any<CancellationToken>()).Returns(MediaId);
        _instagram.GetMediaStatusAsync(MediaId, Arg.Any<CancellationToken>())
            .Returns(("PUBLISHED", "PUBLISHED", Permalink));
    }

    [Fact]
    public async Task Execute_SuggestionRunWithCommentsEnabled_RepliesToAuthor()
    {
        _appConfig.Comments.Enabled = true;
        var step = CreateStep();
        ArrangePublishedRun();

        var context = NewContext();
        WithSuggestion(context);

        var result = await step.ExecuteAsync(context);

        result.IsSuccess.Should().BeTrue();
        await _mediaComment.Received(1).ReplyToCommentAsync(
            "comment-77",
            "Thanks for the suggestion!",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_SuggestionRunWithCommentsDisabled_DoesNotReply()
    {
        _appConfig.Comments.Enabled = false;
        var step = CreateStep();
        ArrangePublishedRun();

        var context = NewContext();
        WithSuggestion(context);

        var result = await step.ExecuteAsync(context);

        result.IsSuccess.Should().BeTrue();
        await _mediaComment.DidNotReceive().ReplyToCommentAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_NoSuggestionWithCommentsEnabled_DoesNotReply()
    {
        _appConfig.Comments.Enabled = true;
        var step = CreateStep();
        ArrangePublishedRun();

        var result = await step.ExecuteAsync(NewContext());

        result.IsSuccess.Should().BeTrue();
        await _mediaComment.DidNotReceive().ReplyToCommentAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_ReplyFails_StillSucceedsAndKeepsPostPublished()
    {
        _appConfig.Comments.Enabled = true;
        var step = CreateStep();
        ArrangePublishedRun();
        _mediaComment.ReplyToCommentAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException(
                "Meta reply failed with 403 (Forbidden): {\"error\":{\"code\":10}}"));

        var context = NewContext();
        WithSuggestion(context);

        var result = await step.ExecuteAsync(context);

        result.IsSuccess.Should().BeTrue();
        _post.Status.Should().Be(PostStatus.Published);
        _created!.MetaMediaStatus.Should().Be("PUBLISHED");
        await _mediaComment.Received(1).ReplyToCommentAsync(
            "comment-77",
            "Thanks for the suggestion!",
            Arg.Any<CancellationToken>());
    }
}
