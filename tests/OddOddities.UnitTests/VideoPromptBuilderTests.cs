using System.Text.RegularExpressions;
using FluentAssertions;
using OddOddities.Domain.Constants;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

/// <summary>
/// Covers RF-29: the video prompt asks for a hard cut to a different camera every
/// 3 seconds, with contiguous time ranges that end exactly at the clip duration.
/// </summary>
public class VideoPromptBuilderTests
{
    private static readonly Regex ShotPattern = new(
        @"^Shot (?<n>\d+) \((?<start>\d+)-(?<end>\d+)s, camera (?<camera>\d+)\): (?<setup>.+)\.$",
        RegexOptions.Multiline);

    private sealed record Shot(int Number, int Start, int End, int Camera, string Setup);

    private static List<Shot> ParseShots(string prompt)
        => ShotPattern.Matches(prompt)
            .Select(m => new Shot(
                int.Parse(m.Groups["n"].Value),
                int.Parse(m.Groups["start"].Value),
                int.Parse(m.Groups["end"].Value),
                int.Parse(m.Groups["camera"].Value),
                m.Groups["setup"].Value))
            .ToList();

    [Fact]
    public void CutInterval_IsThreeSeconds()
        => PipelineConstants.VideoCameraCutIntervalSeconds.Should().Be(3);

    [Theory]
    [InlineData(8, 3)]
    [InlineData(9, 3)]
    [InlineData(10, 4)]
    [InlineData(11, 4)]
    [InlineData(12, 4)]
    public void Build_ProducesOneShotPerThreeSeconds(int durationSeconds, int expectedShots)
    {
        var shots = ParseShots(VideoPromptBuilder.Build("a haunted lighthouse", durationSeconds));

        shots.Should().HaveCount(expectedShots);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void Build_TimeRangesAreContiguousAndEndAtTheClipDuration(int durationSeconds)
    {
        var shots = ParseShots(VideoPromptBuilder.Build("a haunted lighthouse", durationSeconds));

        shots.First().Start.Should().Be(0);
        shots.Last().End.Should().Be(durationSeconds);

        for (var i = 0; i < shots.Count; i++)
        {
            shots[i].Number.Should().Be(i + 1);
            shots[i].Camera.Should().Be(i + 1);
            shots[i].Start.Should().Be(i * 3, "a camera cut happens every 3 seconds");
            (shots[i].End - shots[i].Start).Should().BeInRange(1, 3);

            if (i > 0)
                shots[i].Start.Should().Be(shots[i - 1].End);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void Build_EveryShotUsesADifferentCameraSetup(int durationSeconds)
    {
        var shots = ParseShots(VideoPromptBuilder.Build("a haunted lighthouse", durationSeconds));

        shots.Select(s => s.Setup).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Build_KeepsTheThemeAndTheReelsStyleRules()
    {
        var prompt = VideoPromptBuilder.Build("the last woolly mammoths", 8);

        prompt.Should().StartWith("A poetic surreal short video about the last woolly mammoths.");
        prompt.Should().Contain("Hard cut to a different camera every 3 seconds");
        prompt.Should().Contain("same subject, location, lighting");
        prompt.Should().Contain("Vertical 9:16");
        prompt.Should().EndWith("No text or watermarks in the video.");
    }

    [Fact]
    public void Build_ShortClip_StillProducesASingleShot()
    {
        var shots = ParseShots(VideoPromptBuilder.Build("theme", 2));

        shots.Should().ContainSingle();
        shots[0].Start.Should().Be(0);
        shots[0].End.Should().Be(2);
    }
}
