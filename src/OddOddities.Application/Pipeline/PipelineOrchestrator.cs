using Microsoft.Extensions.Logging;
using OddOddities.Application.Ports;
using OddOddities.Domain.Enums;
using OddOddities.Domain.Interfaces;

namespace OddOddities.Application.Pipeline;

/// <summary>
/// Orchestrates the content pipeline (RF-01) with step-level error handling (RF-11).
/// Executes each IPipelineStep in sequence, tracking executionId, step, and outcome
/// via structured logging. On failure, marks the Post as Failed with the appropriate FailureStep.
/// Each execution first checks the Meta token (RF-03) and then, if a Post is waiting to be
/// republished after an Instagram failure, republishes it instead of generating new content.
/// </summary>
public sealed class PipelineOrchestrator
{
    private readonly IEnumerable<IPipelineStep> _steps;
    private readonly ICategorySelectionPort _categorySelectionPort;
    private readonly IPostRepository _postRepository;
    private readonly ITokenRenewalPort _tokenRenewalPort;
    private readonly ILogCorrelationPort _logCorrelation;
    private readonly ILogger<PipelineOrchestrator> _logger;

    public PipelineOrchestrator(
        IEnumerable<IPipelineStep> steps,
        ICategorySelectionPort categorySelectionPort,
        IPostRepository postRepository,
        ITokenRenewalPort tokenRenewalPort,
        ILogCorrelationPort logCorrelation,
        ILogger<PipelineOrchestrator> logger)
    {
        _steps = steps ?? throw new ArgumentNullException(nameof(steps));
        _categorySelectionPort = categorySelectionPort ?? throw new ArgumentNullException(nameof(categorySelectionPort));
        _postRepository = postRepository ?? throw new ArgumentNullException(nameof(postRepository));
        _tokenRenewalPort = tokenRenewalPort ?? throw new ArgumentNullException(nameof(tokenRenewalPort));
        _logCorrelation = logCorrelation ?? throw new ArgumentNullException(nameof(logCorrelation));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Executes the full pipeline: token check, category selection, text generation,
    /// validation, image generation, upload, and publishing. When a Post is pending
    /// republication, generation is skipped and only the publication step runs.
    /// </summary>
    public async Task<PipelineExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var executionId = Guid.NewGuid().ToString("N");

        _logger.LogInformation("Pipeline started for execution {ExecutionId}", executionId);

        await RenewTokenAsync(cancellationToken);

        var context = await CreateContextAsync(executionId, cancellationToken);

        foreach (var step in _steps)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            using (_logCorrelation.PushCorrelation(executionId, step.StepName, "InProgress", 0))
            {
                _logger.LogInformation("Executing step {Step}", step.StepName);
            }

            try
            {
                var result = await step.ExecuteAsync(context, cancellationToken);
                stopwatch.Stop();

                if (result.IsSuccess)
                {
                    using (_logCorrelation.PushCorrelation(executionId, step.StepName, "Success", stopwatch.ElapsedMilliseconds))
                    {
                        _logger.LogInformation(
                            "Step {Step} completed in {Duration}ms",
                            step.StepName,
                            stopwatch.ElapsedMilliseconds);
                    }
                }
                else
                {
                    using (_logCorrelation.PushCorrelation(executionId, step.StepName, "Failed", stopwatch.ElapsedMilliseconds))
                    {
                        _logger.LogError(
                            "Step {Step} failed: {FailureReason} (FailureStep={FailureStep})",
                            step.StepName,
                            result.FailureReason,
                            result.FailureStepName);
                    }

                    var failureReason = result.FailureReason ?? "Unknown failure";

                    await MarkPostAsFailedAsync(
                        context.Text?.PostId ?? 0,
                        result.FailureStep ?? FailureStepMap.FromStepName(step.StepName),
                        failureReason,
                        result.ErrorCode,
                        cancellationToken);

                    return PipelineExecutionResult.Failed(executionId, $"Step {step.StepName} failed: {failureReason}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();

                _logger.LogWarning(
                    "Pipeline cancelled while executing step {Step} for execution {ExecutionId}",
                    step.StepName,
                    executionId);

                return PipelineExecutionResult.Failed(executionId, $"Pipeline cancelled during step {step.StepName}");
            }
            catch (Exception ex)
            {
                stopwatch.Stop();

                using (_logCorrelation.PushCorrelation(executionId, step.StepName, "Failed", stopwatch.ElapsedMilliseconds))
                {
                    _logger.LogError(ex,
                        "Unhandled exception in step {Step}: {ExceptionType}",
                        step.StepName,
                        ex.GetType().Name);
                }

                var failureStep = FailureStepMap.FromStepName(step.StepName);
                var failureReason = $"Unexpected error in {step.StepName}: {ex.Message}";

                await MarkPostAsFailedAsync(
                    context.Text?.PostId ?? 0,
                    failureStep,
                    failureReason,
                    ex.GetType().Name,
                    cancellationToken);

                return PipelineExecutionResult.Failed(executionId, failureReason);
            }
        }

        _logger.LogInformation("Pipeline completed successfully for execution {ExecutionId}", executionId);
        return PipelineExecutionResult.Success(executionId);
    }

    /// <summary>
    /// Renews the Meta token when it is close to expiry (RF-03, BR-010). A renewal problem must
    /// never block the pipeline: the current token may still be valid, and a genuinely invalid
    /// token surfaces as a publication failure that is recorded on the Post.
    /// </summary>
    private async Task RenewTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _tokenRenewalPort.RenewTokenIfNeededAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Meta token renewal check failed; continuing with the current token");
        }
    }

    /// <summary>
    /// Builds the context for this execution. A Post waiting for republication takes priority
    /// over new content: its text and image already exist, so generation is skipped and the
    /// run only retries the publication.
    /// </summary>
    private async Task<PipelineContext> CreateContextAsync(
        string executionId,
        CancellationToken cancellationToken)
    {
        var pending = await _postRepository.GetNextPendingPublicationAsync(cancellationToken);
        if (pending is not null)
        {
            _logger.LogInformation(
                "Republishing pending PostId={PostId} instead of generating new content (last failure: {FailureReason})",
                pending.Id,
                pending.FailureReason);

            return PipelineContext.FromPendingPost(executionId, pending);
        }

        var (selectedCategory, selectedSubcategory) = await _categorySelectionPort
            .SelectBalancedCategoryAsync(cancellationToken);

        _logger.LogInformation(
            "Pipeline selected category {Category}/{Subcategory}",
            selectedCategory.Name,
            selectedSubcategory.Name);

        return PipelineContext.Create(
            executionId,
            selectedCategory,
            selectedSubcategory);
    }

    private async Task MarkPostAsFailedAsync(
        long postId,
        FailureStep failureStep,
        string failureReason,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        if (postId <= 0)
        {
            _logger.LogWarning("Cannot mark post as Failed: postId is {PostId}", postId);
            return;
        }

        try
        {
            var post = await _postRepository.GetByIdAsync(postId, cancellationToken);
            if (post is null)
            {
                _logger.LogWarning("Post {PostId} not found when marking as Failed", postId);
                return;
            }

            post.Status = PostStatus.Failed;
            post.FailureStep = failureStep;
            post.FailureReason = failureReason;
            post.ErrorCode = errorCode;
            post.FailureDetails = failureReason;
            post.UpdatedAt = DateTime.UtcNow;

            await _postRepository.UpdateAsync(post, cancellationToken);

            _logger.LogWarning(
                "Post {PostId} marked as Failed (step={FailureStep}, reason={FailureReason})",
                postId,
                failureStep,
                failureReason);
        }
        catch (Exception ex)
        {
            // Marking the post as Failed must never mask the original step failure.
            _logger.LogError(
                ex,
                "Failed to mark Post {PostId} as Failed (step={FailureStep})",
                postId,
                failureStep);
        }
    }
}
