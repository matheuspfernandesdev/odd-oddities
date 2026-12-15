using OddOddities.Domain.Enums;

namespace OddOddities.Domain.Entities;

/// <summary>
/// Represents a complete post (curiosity + image) ready for or published to Instagram.
/// </summary>
public sealed class Post
{
    public long Id { get; set; }
    public long CategoryId { get; set; }
    public long SubcategoryId { get; set; }
    public string TextContent { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Theme { get; set; } = string.Empty;

    /// <summary>
    /// Concrete visual subject at the heart of the curiosity, used as the central
    /// subject of the generated image. NULL when the model did not provide one
    /// (falls back to <see cref="Theme"/> at generation time).
    /// </summary>
    public string? ImageFocus { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public string ImageObjectKey { get; set; } = string.Empty;
    public int ImageWidth { get; set; } = 1080;
    public int ImageHeight { get; set; } = 1080;
    public long ImageBytes { get; set; }
    public string? VideoObjectKey { get; set; }
    public long? VideoBytes { get; set; }
    public int? VideoDurationSeconds { get; set; }
    public PostStatus Status { get; set; } = PostStatus.Generated;
    public FailureStep? FailureStep { get; set; }
    public string? FailureReason { get; set; }
    public string? ErrorCode { get; set; }
    public string? FailureDetails { get; set; }
    public string Caption { get; set; } = string.Empty;

    /// <summary>Set when the post was generated from an accepted comment suggestion (RF-19).</summary>
    public long? SourceCommentSuggestionId { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }

    public Category Category { get; set; } = null!;
    public Subcategory Subcategory { get; set; } = null!;
    public Publication? Publication { get; set; }
    public CommentSuggestion? SourceCommentSuggestion { get; set; }
    public ICollection<GenerationAttempt> GenerationAttempts { get; set; } = new List<GenerationAttempt>();
}
