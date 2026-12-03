using GrifballWebApp.Application.Blog;
using GrifballWebApp.Infrastructure.Jobs;
using Quartz;

namespace GrifballWebApp.Infrastructure.Blog;

/// <summary>Deletes the blog's images no post holds any more (removed from a post, or uploaded and never saved), a day after they were uploaded; daily.</summary>
public sealed class BlogImageCleanupJob : IJob
{
    public static readonly JobKey Key = new("blog-image-cleanup", RecurringJobs.Group);

    /// <summary>How long an image waits for the post that will hold it.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromDays(1);

    public static RecurringJob Definition => new()
    {
        Key = Key,
        Description = "Deletes blog images no post holds",
        DefaultSchedule = (trigger, now) => trigger
            .StartAt(now + TimeSpan.FromMinutes(20))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromDays(1)).RepeatForever().WithMisfireInstruction(SimpleTriggerMisfireInstruction.NowWithExistingCount)),
    };

    private readonly BlogService _blog;

    public BlogImageCleanupJob(BlogService blog)
    {
        _blog = blog;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        => await _blog.RemoveUnusedImagesAsync(Grace, cancellationToken);
}
