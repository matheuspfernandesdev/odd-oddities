namespace OddOddities.Domain.Constants;

/// <summary>
/// Pipeline-related constants. Centralized so that magic numbers don't drift
/// across steps and orchestrator.
/// </summary>
public static class PipelineConstants
{
    /// <summary>
    /// Maximum number of text generation attempts per pipeline run (BR-006).
    /// </summary>
    public const int MaxGenerationAttempts = 3;

    /// <summary>
    /// Initial delay in seconds before retrying a transient API error (ADR-007).
    /// </summary>
    public const int RetryBaseDelaySeconds = 10;

    /// <summary>
    /// Exponential backoff multiplier applied per attempt (ADR-007).
    /// </summary>
    public const int RetryMultiplier = 2;

    /// <summary>
    /// Maximum delay in seconds between retries (ADR-007).
    /// </summary>
    public const int RetryMaxDelaySeconds = 120;

    /// <summary>
    /// Maximum number of attempts to wait for the Instagram media container to reach
    /// FINISHED before publishing. Publishing a container that is still processing
    /// makes the Meta API reject the media_publish call.
    /// </summary>
    public const int MaxContainerPollingAttempts = 15;

    /// <summary>
    /// Maximum number of attempts to read the permalink of an already published media.
    /// Best effort: a missing permalink does not fail the publication.
    /// </summary>
    public const int MaxPermalinkPollingAttempts = 6;

    /// <summary>
    /// Hard upper bound (in seconds) for the whole publication step, so a stalled Meta
    /// API call can never block the pipeline indefinitely.
    /// </summary>
    public const int PublicationStepTimeoutSeconds = 240;

    /// <summary>
    /// Polling interval in seconds between Instagram status checks.
    /// </summary>
    public const int PollingIntervalSeconds = 2;

    /// <summary>
    /// Default similarity threshold for textual content (BR-005).
    /// </summary>
    public const double DefaultSimilarityThreshold = 0.80;

    /// <summary>
    /// Window in days for the "least used category" rotation (RF-06).
    /// </summary>
    public const int DefaultCategoryRotationWindowDays = 90;

    /// <summary>
    /// Window in days for ContentHash duplicate detection (BR-004).
    /// </summary>
    public const int DuplicateDetectionWindowDays = 90;

    /// <summary>
    /// Window in days for similarity search (BR-005).
    /// </summary>
    public const int SimilaritySearchWindowDays = 90;

    /// <summary>
    /// Maximum total length of the final Instagram caption (content + source + credit).
    /// Above this limit the Meta API rejects the publication (R-04), so the pipeline
    /// rejects the generated text with CAPTION_TOO_LONG before creating the Post.
    /// </summary>
    public const int InstagramMaxCaptionLength = 2200;

    /// <summary>
    /// Estimated prompt tokens used to estimate text generation cost before the call
    /// (candidate budget filtering). Accounts for the editorial brief in the system prompt.
    /// </summary>
    public const int EstimatedPromptTokens = 2000;

    /// <summary>
    /// Estimated completion tokens used to estimate text generation cost before the call.
    /// Accounts for captions up to AppConfiguration.MaxCaptionContentLength (1600).
    /// </summary>
    public const int EstimatedCompletionTokens = 1200;

    /// <summary>
    /// Default generated video duration in seconds (RF-14, RF-29). 10 s is the longest clip
    /// that fits the default per-run video cost ceiling (US$ 0.40) with room left for a
    /// paid text call; 12 s (~US$ 0.43) needs a higher ceiling.
    /// </summary>
    public const int DefaultVideoDurationSeconds = 10;

    /// <summary>
    /// Maximum video duration in seconds accepted by the video generation request (RF-29).
    /// </summary>
    public const int MaxVideoDurationSeconds = 12;

    /// <summary>
    /// Minimum video duration in seconds accepted by the video generation request (RF-29).
    /// </summary>
    public const int MinVideoDurationSeconds = 8;

    /// <summary>
    /// Minimum seconds each camera shot lasts inside a generated Reel (RF-29). The first
    /// scene is already camera 1, and the video prompt asks for a hard cut to a different
    /// camera only after a shot has lasted at least this long, so no shot is shorter.
    /// </summary>
    public const int MinVideoShotSeconds = 3;

    /// <summary>
    /// Maximum number of attempts to wait for an asynchronous video generation job to
    /// finish. Together with <see cref="VideoJobPollingIntervalSeconds"/> covers ~15 min.
    /// </summary>
    public const int MaxVideoJobPollingAttempts = 30;

    /// <summary>
    /// Polling interval in seconds between video generation job status checks (30 × 30 s
    /// ≈ 15 min of job time).
    /// </summary>
    public const int VideoJobPollingIntervalSeconds = 30;

    /// <summary>
    /// Maximum number of attempts to wait for the Meta Reels media container to reach
    /// FINISHED before publishing. Together with
    /// <see cref="ReelsContainerPollingIntervalSeconds"/> covers ~5 min of Meta processing.
    /// </summary>
    public const int MaxReelsContainerPollingAttempts = 10;

    /// <summary>
    /// Polling interval in seconds between Reels container status checks (10 × 30 s
    /// ≈ 5 min of Meta processing time).
    /// </summary>
    public const int ReelsContainerPollingIntervalSeconds = 30;

    /// <summary>
    /// Extra seconds added on top of the Reels container polling budget
    /// (<see cref="MaxReelsContainerPollingAttempts"/> ×
    /// <see cref="ReelsContainerPollingIntervalSeconds"/>) to compute the publication
    /// step timeout on video runs, covering media_publish plus permalink polling (RF-18).
    /// </summary>
    public const int ReelsPublicationStepTimeoutMarginSeconds = 60;

    /// <summary>
    /// Maximum number of text models tried, in chain order, to classify the new comments of
    /// a run (RF-30). A model-level failure (rate limit, transport, unusable response)
    /// advances to the next candidate; when all fail the step is skipped and the comments
    /// stay new for the next run.
    /// </summary>
    public const int MaxCommentClassificationModelAttempts = 3;

    /// <summary>
    /// Maximum number of new comments sent to the classifier in one run (RF-30). Larger
    /// backlogs would overflow the model context and output, making every run fail; the
    /// comments left out are not persisted, so they are picked up by the next run.
    /// </summary>
    public const int MaxCommentsPerClassification = 50;
}

/// <summary>
/// Storage / object-storage constants.
/// </summary>
public static class StorageConstants
{
    /// <summary>
    /// Default MinIO quota in bytes (BR-009). 20 GB.
    /// </summary>
    public const long MinioDefaultQuotaBytes = 21_474_836_480L;

    /// <summary>
    /// Presigned URL validity in hours (RF-05).
    /// </summary>
    public const int PresignedUrlExpiryHours = 24;
}

/// <summary>
/// Token / Meta API constants.
/// </summary>
public static class TokenConstants
{
    /// <summary>
    /// Threshold in days before expiry to trigger Meta token renewal (BR-010).
    /// </summary>
    public const int RenewalThresholdDays = 14;

    /// <summary>
    /// SystemSetting key for the encrypted Meta access token.
    /// </summary>
    public const string MetaTokenKey = "META_ACCESS_TOKEN";

    /// <summary>
    /// SystemSetting key for the Meta token expiry date.
    /// </summary>
    public const string MetaTokenExpiresAtKey = "META_TOKEN_EXPIRES_AT";

    /// <summary>
    /// SystemSetting key for the SHA-256 fingerprint of the configured token (META_ACCESS_TOKEN)
    /// that the stored token was derived from. When the configured token changes (manual
    /// rotation after an expiry), the stored token no longer matches and is ignored.
    /// </summary>
    public const string MetaTokenSourceHashKey = "META_ACCESS_TOKEN_SOURCE_HASH";
}

/// <summary>
/// Similarity computation constants.
/// </summary>
public static class SimilarityConstants
{
    /// <summary>
    /// Minimum token length considered for Jaccard similarity (ignore words shorter than 3 chars).
    /// </summary>
    public const int MinTokenLength = 3;
}
