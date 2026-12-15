using System.Text.RegularExpressions;
using FluentAssertions;
using OddOddities.Domain.Constants;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

/// <summary>
/// Covers RF-29: the video prompt is a multi-camera shot list in which the first scene is
/// camera 1 and every shot lasts at least 3 seconds, with contiguous time ranges that end
/// exactly at the clip duration.
/// </summary>
public class VideoPromptBuilderTests
{
    private static readonly Regex ShotPattern = new(
        @"^Shot (?<n>\d+) \((?<start>\d+)-(?<end>\d+)s, camera (?<camera>\d+)\): (?<setup>.+)\.$",
        RegexOptions.Multiline);

    private sealed record Shot(int Number, int Start, int End, int Camera, string Setup)
    {
        public int Length => End - Start;
    }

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
    public void MinShotSeconds_IsThreeSeconds()
        => PipelineConstants.MinVideoShotSeconds.Should().Be(3);

    [Theory]
    [InlineData(8, new[] { 4, 4 })]
    [InlineData(9, new[] { 3, 3, 3 })]
    [InlineData(10, new[] { 3, 3, 4 })]
    [InlineData(11, new[] { 3, 4, 4 })]
    [InlineData(12, new[] { 3, 3, 3, 3 })]
    public void SplitIntoShots_UsesAsManyShotsAsFit_AndSpreadsTheLeftoverOverTheLastShots(
        int durationSeconds,
        int[] expectedShotLengths)
        => VideoPromptBuilder.SplitIntoShots(durationSeconds).Should().Equal(expectedShotLengths);

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(17)]
    [InlineData(20)]
    public void SplitIntoShots_NoShotIsShorterThanTheMinimum_AndTheyAddUpToTheDuration(int durationSeconds)
    {
        var shots = VideoPromptBuilder.SplitIntoShots(durationSeconds);

        shots.Should().OnlyContain(length => length >= PipelineConstants.MinVideoShotSeconds);
        shots.Sum().Should().Be(durationSeconds);
        shots.Count.Should().Be(durationSeconds / PipelineConstants.MinVideoShotSeconds);
    }

    [Fact]
    public void SplitIntoShots_ClipShorterThanTheMinimum_StaysASingleShot()
        => VideoPromptBuilder.SplitIntoShots(2).Should().Equal(2);

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void Build_TimeRangesAreContiguousAndEndAtTheClipDuration(int durationSeconds)
    {
        var shots = ParseShots(VideoPromptBuilder.Build("a haunted lighthouse", durationSeconds));

        shots.Select(s => s.Length).Should().Equal(VideoPromptBuilder.SplitIntoShots(durationSeconds));
        shots.First().Start.Should().Be(0, "the first scene already is camera 1");
        shots.Last().End.Should().Be(durationSeconds);

        for (var i = 0; i < shots.Count; i++)
        {
            shots[i].Number.Should().Be(i + 1);
            shots[i].Camera.Should().Be(i + 1);
            shots[i].Length.Should().BeGreaterThanOrEqualTo(3, "no camera shot may be shorter than 3 seconds");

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
    public void Build_TenSeconds_HasNoTrailingShortShot()
    {
        var prompt = VideoPromptBuilder.Build("theme", 10);

        prompt.Should().Contain("Shot 1 (0-3s, camera 1)");
        prompt.Should().Contain("Shot 2 (3-6s, camera 2)");
        prompt.Should().Contain("Shot 3 (6-10s, camera 3)");
        prompt.Should().NotContain("Shot 4");
    }

    [Fact]
    public void Build_KeepsTheThemeTheMinimumShotRuleAndTheReelsStyleRules()
    {
        var prompt = VideoPromptBuilder.Build("the last woolly mammoths", 10);

        prompt.Should().StartWith("A poetic surreal short video about the last woolly mammoths.");
        prompt.Should().Contain("Each camera holds its shot for at least 3 seconds");
        prompt.Should().Contain("hard-cuts to a different camera");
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
