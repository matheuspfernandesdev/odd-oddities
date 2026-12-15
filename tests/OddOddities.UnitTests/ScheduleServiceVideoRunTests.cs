using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using OddOddities.Application.UseCases;
using OddOddities.Domain.Constants;
using OddOddities.Domain.Interfaces;
using OddOddities.Domain.ValueObjects;

namespace OddOddities.UnitTests;

/// <summary>
/// Covers RF-15: ISchedulerPort.IsVideoRunToday() drives the "one video every N days"
/// cadence — never published a video => video run; inside the interval => image run;
/// interval elapsed => video run; failed lookup => image run (current behavior).
/// </summary>
public class ScheduleServiceVideoRunTests
{
    private readonly IPostRepository _postRepository = Substitute.For<IPostRepository>();

    private ScheduleService CreateService(Action<AppConfiguration>? configure = null)
    {
        var config = new AppConfiguration();
        configure?.Invoke(config);

        // ScheduleService is a singleton and resolves the scoped repository through
        // IServiceScopeFactory — mirror that wiring here.
        var provider = Substitute.For<IServiceProvider>();
        provider.GetService(typeof(IPostRepository)).Returns(_postRepository);

        var scope = Substitute.For<IServiceScope>();
        scope.ServiceProvider.Returns(provider);

        var scopeFactory = Substitute.For<IServiceScopeFactory>();
        scopeFactory.CreateScope().Returns(scope);

        return new ScheduleService(
            Options.Create(config),
            scopeFactory,
            NullLogger<ScheduleService>.Instance);
    }

    private void SetupLatestVideoPublishedAt(DateTime? publishedAt)
        => _postRepository.GetLatestVideoPublishedAtAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(publishedAt));

    private void SetupFailingVideoLookup()
        => _postRepository.GetLatestVideoPublishedAtAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<DateTime?>(new InvalidOperationException("database unavailable")));

    [Fact]
    public void IsVideoRunToday_WhenNoVideoWasEverPublished_ReturnsTrue()
    {
        SetupLatestVideoPublishedAt(null);
        var sut = CreateService();

        sut.IsVideoRunToday().Should().BeTrue();
    }

    [Fact]
    public void IsVideoRunToday_WhenLastVideoIsInsideTheInterval_ReturnsFalse()
    {
        SetupLatestVideoPublishedAt(DateTime.UtcNow.AddDays(-14));
        var sut = CreateService(config => config.Video.IntervalDays = 15);

        sut.IsVideoRunToday().Should().BeFalse();
    }

    [Fact]
    public void IsVideoRunToday_WhenIntervalIsCompleted_ReturnsTrue()
    {
        SetupLatestVideoPublishedAt(DateTime.UtcNow.AddDays(-15));
        var sut = CreateService(config => config.Video.IntervalDays = 15);

        sut.IsVideoRunToday().Should().BeTrue();
    }

    [Fact]
    public void IsVideoRunToday_WhenLookupFails_ReturnsFalse()
    {
        SetupFailingVideoLookup();
        var sut = CreateService();

        sut.IsVideoRunToday().Should().BeFalse();
    }

    [Fact]
    public void VideoConfiguration_DefaultsMatchThePlannedCadence()
    {
        var video = new AppConfiguration().Video;

        video.IntervalDays.Should().Be(15);
        video.DurationSeconds.Should().Be(10);
        video.Resolution.Should().Be("480p");
        video.AspectRatio.Should().Be("9:16");
        video.GenerateAudio.Should().BeTrue();
        video.EstimatedCostPerSecondUsd.Should().Be(0.036m);
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(5, 8)]
    [InlineData(8, 8)]
    [InlineData(10, 10)]
    [InlineData(12, 12)]
    [InlineData(13, 12)]
    [InlineData(60, 12)]
    public void VideoConfiguration_EffectiveDurationIsClampedTo8To12Seconds(int configured, int expected)
    {
        var video = new AppConfiguration().Video;
        video.DurationSeconds = configured;

        video.GetEffectiveDurationSeconds().Should().Be(expected);
    }

    [Fact]
    public void VideoConfiguration_DurationBoundsAre8To12Seconds_AndTheDefaultIsInsideThem()
    {
        PipelineConstants.MinVideoDurationSeconds.Should().Be(8);
        PipelineConstants.MaxVideoDurationSeconds.Should().Be(12);
        PipelineConstants.DefaultVideoDurationSeconds.Should().Be(10);
        PipelineConstants.DefaultVideoDurationSeconds.Should()
            .BeInRange(PipelineConstants.MinVideoDurationSeconds, PipelineConstants.MaxVideoDurationSeconds);
    }

    [Fact]
    public void ModelSelectionConfiguration_VideoBudgetDefaultsMatchThePlannedCeilings()
    {
        var modelSelection = new AppConfiguration().ModelSelection;

        modelSelection.MaxVideoModelAttempts.Should().Be(3);
        modelSelection.MaxVideoCostPerRequestUsd.Should().Be(0.40m);
        modelSelection.MaxCostPerVideoRunUsd.Should().Be(0.40m);
        modelSelection.MaxCostPerRunUsd.Should().Be(0.05m, "the image-run ceiling stays untouched by RF-15");
    }

    [Fact]
    public void DefaultVideo_EstimatedCostOfTheDefaultClip_FitsTheVideoRunCeiling()
    {
        // The default estimate (US$ 0.036/s) x the default clip (10 s) must fit the 0.40 ceiling,
        // leaving room for one paid text call (MaxTextCostPerRequestUsd), or no video would ever run.
        var config = new AppConfiguration();
        var estimate = config.Video.EstimatedCostPerSecondUsd!.Value * config.Video.GetEffectiveDurationSeconds();

        estimate.Should().Be(0.36m);
        (estimate + config.ModelSelection.MaxTextCostPerRequestUsd)
            .Should().BeLessThanOrEqualTo(config.ModelSelection.MaxCostPerVideoRunUsd);
    }
}
