using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OddOddities.Domain.Entities;
using OddOddities.Domain.Enums;
using OddOddities.Infrastructure.Adapters;
using OddOddities.Infrastructure.Data;

namespace OddOddities.UnitTests;

public class PostgresPostRepositoryTests
{
    private static readonly DateTime T0 = new(2026, 11, 12, 22, 0, 0, DateTimeKind.Utc);

    private static OddOdditiesDbContext NewContext()
        => new(new DbContextOptionsBuilder<OddOdditiesDbContext>()
            .UseInMemoryDatabase($"posts-{Guid.NewGuid():N}")
            .Options);

    private static Post Post(
        long id,
        DateTime updatedAt,
        PostStatus status = PostStatus.Failed,
        FailureStep? failureStep = FailureStep.InstagramApi,
        string imageKey = "0123456789abcdef0123456789abcdef")
        => new()
        {
            Id = id,
            CategoryId = 7,
            SubcategoryId = 35,
            TextContent = "text",
            Summary = "summary",
            Theme = "theme",
            ContentHash = $"hash-{id}",
            SourceUrl = "https://source",
            Caption = "caption",
            ImageObjectKey = imageKey,
            Status = status,
            FailureStep = failureStep,
            CreatedAt = updatedAt,
            UpdatedAt = updatedAt
        };

    [Fact]
    public async Task GetNextPendingPublication_ReturnsTheLeastRecentlyUpdatedPost()
    {
        await using var context = NewContext();
        context.Posts.AddRange(
            Post(2, T0.AddDays(2)),
            Post(1, T0.AddDays(1)),
            Post(3, T0.AddDays(3)));
        await context.SaveChangesAsync();

        var next = await new PostgresPostRepository(context).GetNextPendingPublicationAsync();

        next.Should().NotBeNull();
        next!.Id.Should().Be(1);
    }

    [Fact]
    public async Task GetNextPendingPublication_SkipsPostsThatAreNotSafeToRepublish()
    {
        await using var context = NewContext();
        context.Posts.AddRange(
            Post(1, T0.AddDays(1), PostStatus.Published, failureStep: null),
            Post(2, T0.AddDays(2), failureStep: FailureStep.ImageGeneration),
            Post(3, T0.AddDays(3), imageKey: string.Empty),
            Post(4, T0.AddDays(4)),
            Post(5, T0.AddDays(5)));
        context.Publications.Add(new Publication
        {
            PostId = 4,
            MetaMediaId = "container-4",
            MetaMediaStatus = "ERROR",
            MetaMediaStatusCode = "ERROR"
        });
        await context.SaveChangesAsync();

        var next = await new PostgresPostRepository(context).GetNextPendingPublicationAsync();

        // 1 is live, 2 failed before it had an image, 3 has no image, 4 reached Meta (may be live).
        next.Should().NotBeNull();
        next!.Id.Should().Be(5);
    }

    [Fact]
    public async Task GetNextPendingPublication_NothingPending_ReturnsNull()
    {
        await using var context = NewContext();
        context.Posts.Add(Post(1, T0, PostStatus.Published, failureStep: null));
        await context.SaveChangesAsync();

        var next = await new PostgresPostRepository(context).GetNextPendingPublicationAsync();

        next.Should().BeNull();
    }

    [Fact]
    public async Task GetNextPendingPublication_PostThatFailedAgain_MovesBehindTheOthers()
    {
        await using var context = NewContext();
        var first = Post(1, T0.AddDays(1));
        context.Posts.AddRange(first, Post(2, T0.AddDays(2)));
        await context.SaveChangesAsync();

        // Post 1 is retried and fails again, which stamps UpdatedAt.
        first.UpdatedAt = T0.AddDays(10);
        await context.SaveChangesAsync();

        var next = await new PostgresPostRepository(context).GetNextPendingPublicationAsync();

        next!.Id.Should().Be(2);
    }
}
