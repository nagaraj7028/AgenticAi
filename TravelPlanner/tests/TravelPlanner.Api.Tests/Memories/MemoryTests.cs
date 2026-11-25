using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TravelPlanner.Api.Conversations;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Planning;
using TravelPlanner.Api.Tests.Fakes;
using TravelPlanner.Api.Trips;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Tests.Memories;

public sealed class MemoryTests : IDisposable
{
    private static readonly UserId Alice = new(Guid.NewGuid());
    private static readonly UserId Bob = new(Guid.NewGuid());

    private readonly AppDbContext db = new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose() => db.Dispose();

    [Fact]
    public async Task Adds_facts_proposed_by_the_model()
    {
        var thread = await ChatAsync(Alice, "I'm vegetarian and I live in Pune.");
        var model = Model("""{"operations":[{"action":"add","memoryNumber":0,"text":"Is vegetarian","category":"need"},{"action":"add","memoryNumber":0,"text":"Lives in Pune","category":"profile"}]}""");

        Assert.Equal(2, await Extractor(model).ExtractAsync(thread.Id, default));

        Assert.Equal(["Is vegetarian", "Lives in Pune"], await AliceMemoryTextsAsync());
        Assert.Contains("user: I'm vegetarian and I live in Pune.", model.Calls[0][1].Text);
        Assert.Contains("(none)", model.Calls[0][1].Text);
    }

    [Fact]
    public async Task Updates_and_deletes_by_number_from_the_saved_list()
    {
        await SeedMemoryAsync(Alice, "Is vegetarian", minutesAgo: 2);
        await SeedMemoryAsync(Alice, "Lives in Pune", minutesAgo: 1);
        var thread = await ChatAsync(Alice, "I eat fish now. And forget where I live.");
        // Saved list is newest first: 1 = Lives in Pune, 2 = Is vegetarian.
        var model = Model("""{"operations":[{"action":"update","memoryNumber":2,"text":"Is pescatarian","category":"need"},{"action":"delete","memoryNumber":1,"text":"","category":""}]}""");

        Assert.Equal(2, await Extractor(model).ExtractAsync(thread.Id, default));

        Assert.Contains("1. (preference) Lives in Pune", model.Calls[0][1].Text);
        Assert.Equal(["Is pescatarian"], await AliceMemoryTextsAsync());
    }

    [Fact]
    public async Task Ignores_invalid_operations()
    {
        await SeedMemoryAsync(Alice, "Is vegetarian");
        var thread = await ChatAsync(Alice, "Hello");
        var model = Model($$"""
            {"operations":[
              {"action":"delete","memoryNumber":9,"text":"","category":""},
              {"action":"update","memoryNumber":1,"text":"","category":"need"},
              {"action":"add","memoryNumber":0,"text":"IS VEGETARIAN","category":"need"},
              {"action":"add","memoryNumber":0,"text":"{{new string('x', MemoryLimits.MaxTextLength + 1)}}","category":"need"},
              {"action":"explode","memoryNumber":1,"text":"x","category":"need"}
            ]}
            """);

        Assert.Equal(0, await Extractor(model).ExtractAsync(thread.Id, default));
        Assert.Equal(["Is vegetarian"], await AliceMemoryTextsAsync());
    }

    [Fact]
    public async Task Never_touches_another_users_memories()
    {
        await SeedMemoryAsync(Bob, "Loves trekking");
        var thread = await ChatAsync(Alice, "Forget everything about me.");
        var model = Model("""{"operations":[{"action":"delete","memoryNumber":1,"text":"","category":""}]}""");

        Assert.Equal(0, await Extractor(model).ExtractAsync(thread.Id, default));

        Assert.DoesNotContain("Loves trekking", model.Calls[0][1].Text);
        Assert.Single(await db.Memories.Where(m => m.UserId == Bob.Value).ToListAsync());
    }

    [Fact]
    public async Task Stops_adding_at_the_per_user_limit()
    {
        for (var i = 0; i < MemoryLimits.MaxPerUser; i++)
        {
            await SeedMemoryAsync(Alice, $"Fact {i}");
        }

        var thread = await ChatAsync(Alice, "I love street food.");
        var model = Model("""{"operations":[{"action":"add","memoryNumber":0,"text":"Loves street food","category":"preference"}]}""");

        Assert.Equal(0, await Extractor(model).ExtractAsync(thread.Id, default));
        Assert.Equal(MemoryLimits.MaxPerUser, await db.Memories.CountAsync());
    }

    [Fact]
    public async Task Scans_each_message_only_once()
    {
        var thread = await ChatAsync(Alice, "I'm vegetarian.");
        var model = Model("""{"operations":[]}""", """{"operations":[]}""");
        var extractor = Extractor(model);

        await extractor.ExtractAsync(thread.Id, default);
        await extractor.ExtractAsync(thread.Id, default);
        Assert.Single(model.Calls);

        await ChatAsync(Alice, "I prefer trains.", thread);
        await extractor.ExtractAsync(thread.Id, default);

        var prompt = model.Calls[1][1].Text;
        Assert.Contains("I prefer trains.", prompt);
        Assert.DoesNotContain("I'm vegetarian.", prompt);
    }

    [Fact]
    public async Task Users_can_only_list_and_delete_their_own_memories()
    {
        var aliceMemory = await SeedMemoryAsync(Alice, "Is vegetarian");
        await SeedMemoryAsync(Bob, "Loves trekking");
        var store = new MemoryStore(db);

        Assert.False(await store.DeleteAsync(Bob, aliceMemory.Id, default));
        Assert.Equal(["Loves trekking"], (await store.ListAsync(Bob, default)).Select(m => m.Text));

        Assert.Equal(1, await store.DeleteAllAsync(Alice, default));
        Assert.Empty(await store.ListAsync(Alice, default));
        Assert.Single(await store.ListAsync(Bob, default));
    }

    [Fact]
    public async Task Context_includes_facts_and_recent_trips()
    {
        await SeedMemoryAsync(Alice, "Is vegetarian");
        await new TripStore(db, TestTools.Clock()).SaveAsync(Alice, Itinerary("Goa", days: 3), new DateOnly(2026, 12, 10), default);

        var context = await new MemoryStore(db).GetContextAsync(Alice, default);

        Assert.Equal(["Is vegetarian"], context.Facts);
        Assert.Equal(["Goa, 3 days from 2026-12-10"], context.RecentTrips);
        Assert.Contains("- Is vegetarian", context.ToPrompt());
        Assert.Null((await new MemoryStore(db).GetContextAsync(Bob, default)).ToPrompt());
    }

    [Fact]
    public async Task Trips_round_trip_and_are_private()
    {
        var trips = new TripStore(db, TestTools.Clock());
        var id = await trips.SaveAsync(Alice, Itinerary("Jaipur", days: 2), null, default);

        var loaded = await trips.GetAsync(Alice, id, default);
        Assert.NotNull(loaded);
        Assert.Equal(("Jaipur", 2, id), (loaded.Destination, loaded.Days.Count, loaded.TripId!.Value));

        Assert.Null(await trips.GetAsync(Bob, id, default));
        Assert.Empty(await trips.ListAsync(Bob, default));
        Assert.False(await trips.DeleteAsync(Bob, id, default));
        Assert.True(await trips.DeleteAsync(Alice, id, default));
    }

    private static ScriptedChatClient Model(params string[] responses) =>
        new([.. responses.Select(ScriptedChatClient.Text)]);

    private MemoryExtractor Extractor(ScriptedChatClient model) =>
        new(db, model, TestTools.Clock(), NullLogger<MemoryExtractor>.Instance);

    private async Task<ConversationThread> ChatAsync(UserId user, string message, ConversationThread? thread = null)
    {
        var store = new ConversationStore(db, TestTools.Clock(), Options.Create(new ConversationOptions()));
        thread ??= store.StartThread(user, message);
        await store.AddMessageAsync(thread, ConversationRoles.User, message, default);
        await store.AddMessageAsync(thread, ConversationRoles.Assistant, "Noted!", default);
        return thread;
    }

    private async Task<UserMemory> SeedMemoryAsync(UserId user, string text, int minutesAgo = 0)
    {
        var at = TestTools.Now.AddMinutes(-minutesAgo);
        var memory = new UserMemory
        {
            Id = Guid.NewGuid(), UserId = user.Value, Text = text, Category = MemoryCategories.Preference, CreatedAt = at, UpdatedAt = at,
        };
        db.Memories.Add(memory);
        await db.SaveChangesAsync();
        return memory;
    }

    private async Task<List<string>> AliceMemoryTextsAsync() =>
        await db.Memories.Where(m => m.UserId == Alice.Value).OrderBy(m => m.Text).Select(m => m.Text).ToListAsync();

    private static Itinerary Itinerary(string destination, int days) =>
        new(destination, "Summary", 2, "INR", 10000,
            [.. Enumerable.Range(1, days).Select(d => new DayPlan(d, $"Day {d}", "Not available", [], 0))],
            [], 0, true, [], [], [], []);
}
