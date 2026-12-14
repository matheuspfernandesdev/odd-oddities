using OddOddities.Domain.Entities;

namespace OddOddities.Domain.Interfaces;

/// <summary>
/// Port for Post persistence operations.
/// </summary>
public interface IPostRepository
{
    Task<Post?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<Post> CreateAsync(Post post, CancellationToken cancellationToken = default);

    Task UpdateAsync(Post post, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Post>> GetRecentPostsAsync(
        int days = 90,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsByContentHashAsync(
        string contentHash,
        int days = 90,
        CancellationToken cancellationToken = default);

    Task<(Category Category, Subcategory Subcategory)> GetLeastUsedCategoryAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Post>> SearchBySummarySimilarityAsync(
        string summary,
        double threshold = 0.80,
        int days = 90,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the next Post that failed at the Instagram step and can safely be republished,
    /// or null when there is none. A Post qualifies when it has a stored image and no
    /// Publication record: Meta never created a media container for it, so it cannot be live.
    /// Posts are ordered by last update, so one that keeps failing moves to the back of the queue.
    /// </summary>
    Task<Post?> GetNextPendingPublicationAsync(CancellationToken cancellationToken = default);
}
