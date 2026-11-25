using Microsoft.Extensions.Time.Testing;
using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Knowledge;

public class GuideIngestionQueueTests
{
    [Fact]
    public async Task On_demand_requests_for_the_same_destination_are_deduplicated_for_an_hour()
    {
        var clock = new FakeTimeProvider(TestTools.Now);
        var queue = new GuideIngestionQueue(clock);

        Assert.True(queue.TryEnqueueOnDemand("Udaipur"));
        Assert.False(queue.TryEnqueueOnDemand(" udaipur "));

        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True(queue.TryEnqueueOnDemand("Udaipur"));

        Assert.Equal(["Udaipur", "Udaipur"], await ReadAvailableAsync(queue, 2));
    }

    [Fact]
    public async Task Scheduled_refreshes_bypass_the_on_demand_cooldown()
    {
        var queue = new GuideIngestionQueue(new FakeTimeProvider(TestTools.Now));
        queue.TryEnqueueOnDemand("Jaipur");

        queue.EnqueueRefresh("Jaipur");

        Assert.Equal(["Jaipur", "Jaipur"], await ReadAvailableAsync(queue, 2));
    }

    private static async Task<List<string>> ReadAvailableAsync(GuideIngestionQueue queue, int count)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var items = new List<string>();
        await foreach (var item in queue.ReadAllAsync(timeout.Token))
        {
            items.Add(item);
            if (items.Count == count)
            {
                break;
            }
        }

        return items;
    }
}
