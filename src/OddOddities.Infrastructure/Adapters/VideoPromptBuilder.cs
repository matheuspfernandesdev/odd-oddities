using OddOddities.Domain.Constants;

namespace OddOddities.Infrastructure.Adapters;

/// <summary>
/// Builds the creative-direction prompt sent to the video model (RF-17 AC4, RF-29).
/// Same poetic/surreal identity as the image prompt, plus a multi-camera shot list: the
/// clip is described as one continuous scene covered by several cameras, with a hard cut
/// to a different camera position and angle after each shot. The first scene already is
/// camera 1 and every shot lasts at least
/// <see cref="PipelineConstants.MinVideoShotSeconds"/> seconds (see
/// <see cref="SplitIntoShots"/>). Shot lists with explicit time ranges and one angle per
/// shot are the form video models follow most reliably; the model may still drift a
/// little from the requested timing.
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
    /// Splits a clip into camera shots of at least
    /// <see cref="PipelineConstants.MinVideoShotSeconds"/> seconds each. It uses as many
    /// shots as fit (duration / minimum, rounded down) and spreads the leftover seconds
    /// one by one over the last shots, so every shot of an 8-12 s Reel lasts 3-4 s:
    /// 8 s = 4+4, 9 s = 3+3+3, 10 s = 3+3+4, 11 s = 3+4+4, 12 s = 3+3+3+3. A clip shorter
    /// than the minimum stays a single shot.
    /// </summary>
    public static IReadOnlyList<int> SplitIntoShots(int durationSeconds)
    {
        var shotCount = Math.Max(1, durationSeconds / PipelineConstants.MinVideoShotSeconds);
        var baseSeconds = durationSeconds / shotCount;
        var longerShots = durationSeconds % shotCount;

        var lengths = new int[shotCount];
        for (var shot = 0; shot < shotCount; shot++)
            lengths[shot] = baseSeconds + (shot >= shotCount - longerShots ? 1 : 0);

        return lengths;
    }

    /// <summary>
    /// Builds the prompt for a clip of <paramref name="durationSeconds"/> seconds about
    /// <paramref name="theme"/>, with one time-ranged line per camera shot.
    /// </summary>
    public static string Build(string theme, int durationSeconds)
    {
        var lines = new List<string>
        {
            $"A poetic surreal short video about {theme}.",
            "Multi-camera coverage of one continuous scene: the same subject, location, lighting " +
            "and dreamlike art style in every shot, with the action moving forward in real time.",
            $"Each camera holds its shot for at least {PipelineConstants.MinVideoShotSeconds} seconds, " +
            "then the edit hard-cuts to a different camera at a new position and angle " +
            "(no zooms, pans or morphs between cameras)."
        };

        var start = 0;
        var shots = SplitIntoShots(durationSeconds);

        for (var shot = 0; shot < shots.Count; shot++)
        {
            var end = start + shots[shot];

            lines.Add(
                $"Shot {shot + 1} ({start}-{end}s, camera {shot + 1}): {CameraSetups[shot % CameraSetups.Length]}.");

            start = end;
        }

        lines.Add(
            "Vertical 9:16, artistic dreamlike quality, suitable for Instagram Reels. " +
            "No text or watermarks in the video.");

        return string.Join('\n', lines);
    }
}
