using OddOddities.Domain.Constants;

namespace OddOddities.Infrastructure.Adapters;

/// <summary>
/// Builds the creative-direction prompt sent to the video model (RF-17 AC4, RF-29).
/// Same poetic/surreal identity as the image prompt, plus a multi-camera shot list: the
/// clip is described as one continuous scene covered by several cameras, with a hard cut
/// to a different camera position and angle every
/// <see cref="PipelineConstants.VideoCameraCutIntervalSeconds"/> seconds. Shot lists with
/// explicit time ranges and one angle per shot are the form video models follow most
/// reliably; the model may still drift a little from the requested timing.
/// </summary>
public static class VideoPromptBuilder
{
    /// <summary>
    /// One camera setup per shot, ordered so that consecutive shots differ as much as
    /// possible in distance, height and side. Four entries cover the longest allowed clip
    /// (12 s / 3 s); a longer clip would reuse the list from the start.
    /// </summary>
    private static readonly string[] CameraSetups =
    [
        "wide establishing shot from a low angle, camera far from the subject",
        "tight close-up from the side, camera very close to the subject",
        "high overhead angle looking straight down on the scene",
        "medium shot from the opposite side at eye level"
    ];

    /// <summary>
    /// Builds the prompt for a clip of <paramref name="durationSeconds"/> seconds about
    /// <paramref name="theme"/>. The last shot is shorter when the duration is not a
    /// multiple of the cut interval (e.g. 8 s = 3 s + 3 s + 2 s).
    /// </summary>
    public static string Build(string theme, int durationSeconds)
    {
        var cutInterval = PipelineConstants.VideoCameraCutIntervalSeconds;
        var shotCount = Math.Max(1, (int)Math.Ceiling(durationSeconds / (double)cutInterval));

        var lines = new List<string>
        {
            $"A poetic surreal short video about {theme}.",
            "Multi-camera coverage of one continuous scene: the same subject, location, lighting " +
            "and dreamlike art style in every shot, with the action moving forward in real time.",
            $"Hard cut to a different camera every {cutInterval} seconds, each one at a new position " +
            "and angle (no zooms, pans or morphs between cameras)."
        };

        for (var shot = 0; shot < shotCount; shot++)
        {
            var start = shot * cutInterval;
            var end = Math.Min(start + cutInterval, durationSeconds);

            lines.Add(
                $"Shot {shot + 1} ({start}-{end}s, camera {shot + 1}): {CameraSetups[shot % CameraSetups.Length]}.");
        }

        lines.Add(
            "Vertical 9:16, artistic dreamlike quality, suitable for Instagram Reels. " +
            "No text or watermarks in the video.");

        return string.Join('\n', lines);
    }
}
