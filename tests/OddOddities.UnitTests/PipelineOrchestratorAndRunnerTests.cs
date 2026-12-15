using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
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

public class PipelineOrchestratorAndRunnerTests
{
    private readonly ICategorySelectionPort _categorySelectionPort = Substitute.For<ICategorySelectionPort>();
    private readonly IPostRepository _postRepository = Substitute.For<IPostRepository>();
    private readonly ILogCorrelationPort _logCorrelation = Substitute.For<ILogCorrelationPort>();
    private readonly ITokenRenewalPort _tokenRenewal = Substitute.For<ITokenRenewalPort>();
    private readonly ISchedulerPort _scheduler = Substitute.For<ISchedulerPort>();

    public PipelineOrchestratorAndRunnerTests()
    {
        _categorySelectionPort.SelectBalancedCategoryAsync(Arg.Any<CancellationToken>())
            .Returns((new Category { Id = 1, Name = "Science" }, new Subcategory { Id = 1, Name = "Physics" }));

        _logCorrelation.PushCorrelation(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>())
            .Returns(Substitute.For<IDisposable>());
    }

    [Fact]
    public async Task Orchestrator_AllStepsSucceed_ReturnsSuccessResult()
    {
        var step1 = Substitute.For<IPipelineStep>();
        step1.StepName.Returns("Step1");
        step1.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(StepResult.Success());

        var step2 = Substitute.For<IPipelineStep>();
        step2.StepName.Returns("Step2");
        step2.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(StepResult.Success());

        var orchestrator = new PipelineOrchestrator(
            new[] { step1, step2 },
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        result.ExecutionId.Should().NotBeNullOrEmpty();
        result.FailureReason.Should().BeNull();
    }

    [Fact]
    public async Task Orchestrator_StepFails_ReturnsFailedResultAndStopsExecution()
    {
        var step1 = Substitute.For<IPipelineStep>();
        step1.StepName.Returns("Step1");
        step1.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(StepResult.Failure(FailureStep.TextGeneration, "Step1 failed", "ERR01"));

        var step2 = Substitute.For<IPipelineStep>();
        step2.StepName.Returns("Step2");

        var orchestrator = new PipelineOrchestrator(
            new[] { step1, step2 },
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeFalse();
        result.FailureReason.Should().Contain("Step1 failed");
        await step2.DidNotReceive().ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Orchestrator_StepThrowsException_ReturnsFailedResult()
    {
        var step1 = Substitute.For<IPipelineStep>();
        step1.StepName.Returns("Step1");
        step1.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns<Task<StepResult>>(_ => throw new InvalidOperationException("Unexpected step error"));

        var orchestrator = new PipelineOrchestrator(
            new[] { step1 },
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeFalse();
        result.FailureReason.Should().Contain("Unexpected step error");
    }

    [Fact]
    public async Task Runner_WhenOrchestratorSucceeds_ReturnsSuccessStatus()
    {
        var step = Substitute.For<IPipelineStep>();
        step.StepName.Returns("Step1");
        step.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(StepResult.Success());

        var orchestrator = new PipelineOrchestrator(
            new[] { step },
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(PipelineOrchestrator)).Returns(orchestrator);

        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(serviceProvider);

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        using var runner = new PipelineRunner(scopeFactory, NullLogger<PipelineRunner>.Instance);

        var result = await runner.RunAsync();

        result.Status.Should().Be(PipelineRunStatus.Success);
        result.ExecutionId.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Runner_WhenConcurrentExecutionAttempted_ReturnsAlreadyRunning()
    {
        var tcs = new TaskCompletionSource<StepResult>();

        var slowStep = Substitute.For<IPipelineStep>();
        slowStep.StepName.Returns("SlowStep");
        slowStep.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var orchestrator = new PipelineOrchestrator(
            new[] { slowStep },
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(PipelineOrchestrator)).Returns(orchestrator);

        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(serviceProvider);

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        using var runner = new PipelineRunner(scopeFactory, NullLogger<PipelineRunner>.Instance);

        // Start first run asynchronously
        var firstRunTask = runner.RunAsync();

        // Second run attempted immediately
        var secondRunResult = await runner.RunAsync();

        secondRunResult.Status.Should().Be(PipelineRunStatus.AlreadyRunning);

        // Complete the first run
        tcs.SetResult(StepResult.Success());
        var firstRunResult = await firstRunTask;

        firstRunResult.Status.Should().Be(PipelineRunStatus.Success);
    }

    private PipelineOrchestrator CreateOrchestrator(params IPipelineStep[] steps)
        => new(
            steps,
            _categorySelectionPort,
            _postRepository,
            _tokenRenewal,
            _scheduler,
            _logCorrelation,
            Options.Create(new AppConfiguration()),
            NullLogger<PipelineOrchestrator>.Instance);

    private static IPipelineStep SuccessfulStep(string name, Action<PipelineContext>? onExecute = null)
    {
        var step = Substitute.For<IPipelineStep>();
        step.StepName.Returns(name);
        step.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                onExecute?.Invoke(ci.Arg<PipelineContext>());
                return StepResult.Success();
            });
        return step;
    }

    private static Post PendingPost() => new()
    {
        Id = 23,
        CategoryId = 7,
        SubcategoryId = 35,
        TextContent = "text",
        Summary = "summary",
        Theme = "theme",
        ContentHash = "hash",
        SourceUrl = "https://source",
        Caption = "caption",
        ImageObjectKey = "0123456789abcdef0123456789abcdef",
        ImageWidth = 1080,
        ImageHeight = 1080,
        ImageBytes = 500,
        Status = PostStatus.Failed,
        FailureStep = FailureStep.InstagramApi,
        FailureReason = "Publication failed: token expired"
    };

    [Fact]
    public async Task Orchestrator_RenewsTokenBeforeRunningSteps()
    {
        var step = SuccessfulStep("Step1");
        var orchestrator = CreateOrchestrator(step);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();

        Received.InOrder(() =>
        {
            _tokenRenewal.RenewTokenIfNeededAsync(Arg.Any<CancellationToken>());
            step.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Orchestrator_TokenRenewalThrows_StillRunsSteps()
    {
        _tokenRenewal.RenewTokenIfNeededAsync(Arg.Any<CancellationToken>())
            .Returns<Task<bool>>(_ => throw new InvalidOperationException("renewal exploded"));

        var step = SuccessfulStep("Step1");
        var orchestrator = CreateOrchestrator(step);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        await step.Received(1).ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Orchestrator_NoPendingPost_SelectsCategoryForNewContent()
    {
        _postRepository.GetNextPendingPublicationAsync(Arg.Any<CancellationToken>())
            .Returns((Post?)null);

        PipelineContext? seen = null;
        var step = SuccessfulStep("Step1", c => seen = c);
        var orchestrator = CreateOrchestrator(step);

        await orchestrator.ExecuteAsync();

        await _categorySelectionPort.Received(1).SelectBalancedCategoryAsync(Arg.Any<CancellationToken>());
        seen.Should().NotBeNull();
        seen!.HasText.Should().BeFalse();
        seen.HasImage.Should().BeFalse();
        seen.Selection.CategoryName.Should().Be("Science");
    }

    [Fact]
    public async Task Orchestrator_PendingPostExists_RepublishesItWithoutSelectingNewContent()
    {
        _postRepository.GetNextPendingPublicationAsync(Arg.Any<CancellationToken>())
            .Returns(PendingPost());

        PipelineContext? seen = null;
        var step = SuccessfulStep("Step1", c => seen = c);
        var orchestrator = CreateOrchestrator(step);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeTrue();
        await _categorySelectionPort.DidNotReceive().SelectBalancedCategoryAsync(Arg.Any<CancellationToken>());

        seen.Should().NotBeNull();
        seen!.HasText.Should().BeTrue();
        seen.HasImage.Should().BeTrue();
        seen.Text.PostId.Should().Be(23);
        seen.Text.Caption.Should().Be("caption");
        seen.Image.ImageObjectKey.Should().Be("0123456789abcdef0123456789abcdef");
        seen.Selection.CategoryId.Should().Be(7);
        seen.Selection.SubcategoryId.Should().Be(35);
    }

    [Fact]
    public async Task Orchestrator_RepublicationFails_MarksPostFailedAgainWithNewReason()
    {
        var pending = PendingPost();
        _postRepository.GetNextPendingPublicationAsync(Arg.Any<CancellationToken>()).Returns(pending);
        _postRepository.GetByIdAsync(23, Arg.Any<CancellationToken>()).Returns(pending);

        var step = Substitute.For<IPipelineStep>();
        step.StepName.Returns("InstagramApi");
        step.ExecuteAsync(Arg.Any<PipelineContext>(), Arg.Any<CancellationToken>())
            .Returns(StepResult.Failure(
                FailureStep.InstagramApi,
                "Publication failed: still expired",
                "HttpRequestException"));

        var orchestrator = CreateOrchestrator(step);

        var result = await orchestrator.ExecuteAsync();

        result.IsSuccess.Should().BeFalse();
        await _postRepository.Received(1).UpdateAsync(
            Arg.Is<Post>(p => p.Id == 23
                && p.Status == PostStatus.Failed
                && p.FailureStep == FailureStep.InstagramApi
                && p.FailureReason == "Publication failed: still expired"),
            Arg.Any<CancellationToken>());
    }
}