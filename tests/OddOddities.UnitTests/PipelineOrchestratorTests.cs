using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OddOddities.Application.Pipeline;
using OddOddities.Application.Ports;
using OddOddities.Domain.Entities;
using OddOddities.Domain.Enums;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;

namespace OddOddities.UnitTests;

/// <summary>
/// Covers RF-13: skipped steps must not fail the pipeline, must be logged with
/// outcome "Skipped" (distinct from "Success") and must never mark the Post as Failed.
/// Covers RF-15: the execution modality is decided exactly once and its cost ceiling
/// is written to PipelineContext before any step runs.
/// </summary>
public class PipelineOrchestratorTests
{
    private readonly ICategorySelectionPort _categorySelection = Substitute.For<ICategorySelectionPort>();
    private readonly IPostRepository _postRepository = Substitute.For<IPostRepository>();
    private readonly ITokenRenewalPort _tokenRenewal = Substitute.For<ITokenRenewalPort>();
    private readonly ISchedulerPort _scheduler = Substitute.For<ISchedulerPort>();
    private readonly ILogCorrelationPort _logCorrelation = Substitute.For<ILogCorrelationPort>();

    private PipelineOrchestrator CreateOrchestrator(params IPipelineStep[] steps)
        => CreateOrchestrator(new AppConfiguration(), steps);

    private PipelineOrchestrator CreateOrchestrator(AppConfiguration config, params IPipelineStep[] steps)
    {
        _categorySelection.SelectBalancedCategoryAsync(Arg.Any<CancellationToken>())
            .Returns((
                new Category { Id = 1, Name = "Science" },
                new Subcategory { Id = 1, Name = "Space" }));

        return new PipelineOrchestrator(
            steps,
            _categorySelection,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(config),
            NullLogger<PipelineOrchestrator>.Instance);
    }

    [Fact]
    public async Task ExecuteAsync_WhenStepReturnsSkipped_LogsSkippedOutcomeAndContinuesToNextStep()
    {
        var skipped = new RecordingStep("VideoGeneration", _ => StepResult.Skipped());
        var after = new RecordingStep("Publication", _ => StepResult.Success());
        var sut = CreateOrchestrator(skipped, after);

        await sut.ExecuteAsync();

        skipped.Executions.Should().Be(1);
        after.Executions.Should().Be(1, "the orchestrator must continue to the next step after a skip");

        _logCorrelation.Received(1)
            .PushCorrelation(Arg.Any<string>(), "VideoGeneration", "Skipped", Arg.Any<long>());
        _logCorrelation.DidNotReceive()
            .PushCorrelation(Arg.Any<string>(), "VideoGeneration", "Success", Arg.Any<long>());
        _logCorrelation.DidNotReceive()
            .PushCorrelation(Arg.Any<string>(), "VideoGeneration", "Failed", Arg.Any<long>());
    }

    [Fact]
    public async Task ExecuteAsync_WhenStepIsSkipped_DoesNotMarkPostAsFailed()
    {
        var post = new Post { Id = 42, Status = PostStatus.Generated };
        _postRepository.GetByIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(post);

        // The skipped step simulates a real run: it fills the PostId so that a wrongly
        // triggered "mark as Failed" would actually reach the repository.
        var skipped = new RecordingStep("VideoGeneration", context =>
        {
            context.Text = new TextContext(42, "text", "summary", "theme", "hash", "url", "caption");
            return StepResult.Skipped();
        });
        var after = new RecordingStep("Publication", _ => StepResult.Success());
        var sut = CreateOrchestrator(skipped, after);

        await sut.ExecuteAsync();

        await _postRepository.DidNotReceive()
            .GetByIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
        await _postRepository.DidNotReceive()
            .UpdateAsync(Arg.Any<Post>(), Arg.Any<CancellationToken>());
        post.Status.Should().NotBe(PostStatus.Failed);
        post.FailureStep.Should().BeNull();
        after.Executions.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteAsync_WhenStepFails_StillMarksPostAsFailedAndStopsPipeline()
    {
        var post = new Post { Id = 42, Status = PostStatus.Generated };
        _postRepository.GetByIdAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(post);

        var failing = new RecordingStep("TextGeneration", context =>
        {
            context.Text = new TextContext(42, "text", "summary", "theme", "hash", "url", "caption");
            return StepResult.Failure(FailureStep.TextGeneration, "boom");
        });
        var after = new RecordingStep("Publication", _ => StepResult.Success());
        var sut = CreateOrchestrator(failing, after);

        await sut.ExecuteAsync();

        await _postRepository.Received(1)
            .UpdateAsync(Arg.Is<Post>(p => p.Status == PostStatus.Failed), Arg.Any<CancellationToken>());
        after.Executions.Should().Be(0, "a failed step must stop the pipeline");
    }

    [Fact]
    public async Task ExecuteAsync_OnVideoRun_DecidesModalityOnceAndAppliesVideoCostCeiling()
    {
        var config = new AppConfiguration();
        _scheduler.IsVideoRunToday().Returns(true);

        PipelineContext? captured = null;
        var step = new RecordingStep("TextGeneration", context =>
        {
            captured = context;
            return StepResult.Success();
        });
        var sut = CreateOrchestrator(config, step);

        await sut.ExecuteAsync();

        _scheduler.Received(1).IsVideoRunToday();
        captured.Should().NotBeNull();
        captured!.IsVideoRun.Should().BeTrue();
        captured.CostCeilingUsd.Should().Be(0.20m);
        captured.CostCeilingUsd.Should().Be(config.ModelSelection.MaxCostPerVideoRunUsd);
        captured.Video.Should().BeNull("the video sub-context is only filled by the video step (RF-17)");
        captured.Suggestion.Should().BeNull("the suggestion sub-context is only filled by the comment step (RF-20)");
    }

    [Fact]
    public async Task ExecuteAsync_OnImageRun_DecidesModalityOnceAndAppliesImageCostCeiling()
    {
        var config = new AppConfiguration();
        config.ModelSelection.MaxCostPerRunUsd = 0.06m;
        _scheduler.IsVideoRunToday().Returns(false);

        PipelineContext? captured = null;
        var step = new RecordingStep("ImageGeneration", context =>
        {
            captured = context;
            return StepResult.Success();
        });
        var sut = CreateOrchestrator(config, step);

        await sut.ExecuteAsync();

        _scheduler.Received(1).IsVideoRunToday();
        captured.Should().NotBeNull();
        captured!.IsVideoRun.Should().BeFalse();
        captured.CostCeilingUsd.Should().Be(0.06m);
        captured.CostCeilingUsd.Should().Be(config.ModelSelection.MaxCostPerRunUsd);
    }

    [Fact]
    public async Task ExecuteAsync_WhenPostIsPendingRepublication_RunsAsImageRunEvenOnAVideoDay()
    {
        // ADR-012: the republication queue is drained before anything new, and a pending post
        // is an image post. The video cadence must neither hijack it nor even be consulted.
        var config = new AppConfiguration();
        _scheduler.IsVideoRunToday().Returns(true);
        _postRepository.GetNextPendingPublicationAsync(Arg.Any<CancellationToken>())
            .Returns(new Post
            {
                Id = 23,
                CategoryId = 1,
                SubcategoryId = 1,
                ImageObjectKey = "0123456789abcdef0123456789abcdef",
                Status = PostStatus.Failed,
                FailureStep = FailureStep.InstagramApi
            });

        PipelineContext? captured = null;
        var step = new RecordingStep("Publication", context =>
        {
            captured = context;
            return StepResult.Success();
        });
        var sut = CreateOrchestrator(config, step);

        await sut.ExecuteAsync();

        captured.Should().NotBeNull();
        captured!.HasText.Should().BeTrue();
        captured.Text.PostId.Should().Be(23);
        captured.IsVideoRun.Should().BeFalse("a republication is always an image run");
        captured.CostCeilingUsd.Should().Be(config.ModelSelection.MaxCostPerRunUsd);
        _scheduler.DidNotReceive().IsVideoRunToday();
        await _categorySelection.DidNotReceive().SelectBalancedCategoryAsync(Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// Minimal pipeline step that records how many times it ran.
    /// </summary>
    private sealed class RecordingStep : IPipelineStep
    {
        private readonly Func<PipelineContext, StepResult> _handler;

        public RecordingStep(string stepName, Func<PipelineContext, StepResult> handler)
        {
            StepName = stepName;
            _handler = handler;
        }

        public string StepName { get; }

        public int Executions { get; private set; }

        public Task<StepResult> ExecuteAsync(PipelineContext context, CancellationToken cancellationToken = default)
        {
            Executions++;
            return Task.FromResult(_handler(context));
        }
    }
}
