using GrifballWebApp.Application.Blog;
using GrifballWebApp.Domain.Blog;
using GrifballWebApp.Infrastructure.Blog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Quartz;
using NSubstitute;

namespace GrifballWebApp.Infrastructure.Test;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
[Parallelizable(ParallelScope.All)]
public class BlogImageCleanupJobTests : SqliteContextFixture
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Test]
    public async Task ItDeletesTheOldImagesNoPostHolds_Daily()
    {
        // Uploaded long ago, and a recent one that is still waiting for its post
        var old = await new BlogService(Context, new FakeTimeProvider(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero))).UploadImageAsync(Png);
        var recent = await new BlogService(Context).UploadImageAsync(Png);
        using var cts = new CancellationTokenSource();

        await new BlogImageCleanupJob(new BlogService(Context)).Execute(Substitute.For<IJobExecutionContext>(), cts.Token);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await Context.BlogImages.Select(i => i.BlogImageID).ToListAsync(), Is.EqualTo(new[] { recent.BlogImageID }));
            Assert.That(old.BlogImageID, Is.Not.EqualTo(recent.BlogImageID));
            var trigger = (ISimpleTrigger)BlogImageCleanupJob.Definition.DefaultTrigger(DateTimeOffset.UtcNow);
            Assert.That(trigger.RepeatInterval, Is.EqualTo(TimeSpan.FromDays(1)));
            Assert.That(BlogImageCleanupJob.Key.Name, Is.EqualTo("blog-image-cleanup"));
        }
    }
}
