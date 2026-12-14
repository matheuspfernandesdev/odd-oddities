using OddOddities.Domain.Entities;

namespace OddOddities.Application.Pipeline;

/// <summary>
/// Shared mutable context for a single pipeline execution. Sub-contexts are filled in
/// by the steps that produce them and consumed by later steps. Kept as a class (not a
/// record) because the orchestrator runs steps in a foreach and each step needs to
/// progressively set state on the same instance.
/// </summary>
public sealed class PipelineContext
{
    public string ExecutionId { get; set; } = string.Empty;
    public CategorySelection Selection { get; set; } = new(0, 0, string.Empty, string.Empty);
    public TextContext Text { get; set; } = new(0, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
    public ImageContext Image { get; set; } = new(string.Empty, 0, 0, 0);
    public PublicationContext Publication { get; set; } = new(string.Empty, string.Empty, string.Empty, string.Empty);

    /// <summary>
    /// Accumulated USD cost of this pipeline execution (text + image), used to
    /// enforce ModelSelection.MaxCostPerRunUsd across generation attempts.
    /// </summary>
    public decimal AccumulatedCostUsd { get; set; }

    /// <summary>
    /// True when a Post already exists for this execution (the text step has run, or the
    /// execution republishes a stored post).
    /// </summary>
    public bool HasText => Text.PostId > 0;

    /// <summary>
    /// True when the Post image is already generated and stored.
    /// </summary>
    public bool HasImage => !string.IsNullOrEmpty(Image.ImageObjectKey);

    public static PipelineContext Create(
        string executionId,
        Category category,
        Subcategory subcategory) =>
        new()
        {
            ExecutionId = executionId,
            Selection = new CategorySelection(
                category.Id,
                subcategory.Id,
                category.Name,
                subcategory.Name)
        };

    /// <summary>
    /// Creates the context for republishing a Post whose text and image already exist, so
    /// the generation steps skip themselves and only the publication step does work.
    /// </summary>
    public static PipelineContext FromPendingPost(string executionId, Post post) =>
        new()
        {
            ExecutionId = executionId,
            Selection = new CategorySelection(
                post.CategoryId,
                post.SubcategoryId,
                string.Empty,
                string.Empty),
            Text = new TextContext(
                post.Id,
                post.TextContent,
                post.Summary,
                post.Theme,
                post.ContentHash,
                post.SourceUrl,
                post.Caption,
                post.ImageFocus ?? string.Empty),
            Image = new ImageContext(
                post.ImageObjectKey,
                post.ImageWidth,
                post.ImageHeight,
                post.ImageBytes)
        };
}

/// <summary>
/// Category/subcategory selection produced at the start of the pipeline.
/// </summary>
public sealed record CategorySelection(
    long CategoryId,
    long SubcategoryId,
    string CategoryName,
    string SubcategoryName);

/// <summary>
/// Output of the text generation step.
/// </summary>
public sealed record TextContext(
    long PostId,
    string TextContent,
    string Summary,
    string Theme,
    string ContentHash,
    string SourceUrl,
    string Caption,
    string ImageFocus = "");

/// <summary>
/// Output of the image generation step.
/// </summary>
public sealed record ImageContext(
    string ImageObjectKey,
    int Width,
    int Height,
    long Bytes);

/// <summary>
/// Output of the publication step.
/// </summary>
public sealed record PublicationContext(
    string MetaMediaId,
    string MetaPermalink,
    string MetaMediaStatus,
    string MetaMediaStatusCode);
