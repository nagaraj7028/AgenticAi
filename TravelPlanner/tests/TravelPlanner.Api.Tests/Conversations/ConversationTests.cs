using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TravelPlanner.Api.Conversations;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Tests.Fakes;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Tests.Conversations;

public sealed class ConversationTests : IDisposable
{
    private static readonly UserId Alice = new(Guid.NewGuid());
    private static readonly UserId Bob = new(Guid.NewGuid());

    private readonly AppDbContext db = new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private readonly ConversationOptions settings = new() { KeepRecentMessages = 4, SummarizeAfterMessages = 6, MaxContextMessages = 8 };

    public void Dispose() => db.Dispose();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Rejects_missing_or_invalid_user_ids(string? header)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (header is not null)
        {
            context.Request.Headers[UserId.HeaderName] = header;
        }

        Assert.Null(await UserId.BindAsync(context));
    }

    [Fact]
    public async Task Binds_a_valid_user_id()
    {
        var id = Guid.NewGuid();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Headers[UserId.HeaderName] = id.ToString();

        Assert.Equal(new UserId(id), await UserId.BindAsync(context));
    }

    [Fact]
    public async Task A_new_thread_is_only_saved_with_its_first_message()
    {
        var store = Store();
        var thread = store.StartThread(Alice, "Plan a\nweekend in Goa");

        Assert.Empty(await store.ListAsync(Alice, default));
        Assert.Equal("Plan a weekend in Goa", thread.Title);

        await store.AddMessageAsync(thread, ConversationRoles.User, "Plan a weekend in Goa", default);

        var listed = Assert.Single(await store.ListAsync(Alice, default));
        Assert.Equal(thread.Id, listed.Id);
    }

    [Fact]
    public void Long_titles_are_truncated()
    {
        var thread = Store().StartThread(Alice, new string('x', 200));

        Assert.Equal(ConversationStore.MaxTitleLength, thread.Title.Length);
        Assert.EndsWith("…", thread.Title);
    }

    [Fact]
    public async Task Users_cannot_see_or_delete_each_others_threads()
    {
        var store = Store();
        var thread = await SeedThreadAsync(store, Alice, 2);

        Assert.Null(await store.FindAsync(Bob, thread.Id, default));
        Assert.Null(await store.GetAsync(Bob, thread.Id, default));
        Assert.Empty(await store.ListAsync(Bob, default));
        Assert.False(await store.DeleteAsync(Bob, thread.Id, default));

        Assert.NotNull(await store.GetAsync(Alice, thread.Id, default));
        Assert.True(await store.DeleteAsync(Alice, thread.Id, default));
        Assert.Empty(await db.Messages.ToListAsync());
    }

    [Fact]
    public async Task Context_is_the_summary_plus_unsummarized_messages()
    {
        var store = Store();
        var thread = await SeedThreadAsync(store, Alice, 6);
        thread.Summary = "The user wants Goa in December.";
        thread.SummarizedMessageCount = 4;
        await db.SaveChangesAsync();

        var context = await store.GetContextAsync(thread, default);

        Assert.Equal("The user wants Goa in December.", context.Summary);
        Assert.Equal(["message 5", "message 6"], context.Messages.Select(m => m.Text));
        Assert.Equal(ChatRole.User, context.Messages[0].Role);
    }

    [Fact]
    public async Task Context_is_capped_when_summarization_falls_behind()
    {
        var store = Store();
        var thread = await SeedThreadAsync(store, Alice, 12);

        var context = await store.GetContextAsync(thread, default);

        Assert.Equal(settings.MaxContextMessages, context.Messages.Count);
        Assert.Equal("message 12", context.Messages[^1].Text);
    }

    [Fact]
    public async Task Does_not_summarize_short_conversations()
    {
        var thread = await SeedThreadAsync(Store(), Alice, settings.SummarizeAfterMessages);
        var model = new ScriptedChatClient();

        Assert.False(await Summarizer(model).SummarizeIfNeededAsync(thread.Id, default));
        Assert.Empty(model.Calls);
    }

    [Fact]
    public async Task Summarizes_older_messages_and_keeps_recent_ones_verbatim()
    {
        var store = Store();
        var thread = await SeedThreadAsync(store, Alice, 8);
        thread.Summary = "Earlier summary.";
        await db.SaveChangesAsync();
        var model = new ScriptedChatClient(ScriptedChatClient.Text(" Updated summary. "));

        Assert.True(await Summarizer(model).SummarizeIfNeededAsync(thread.Id, default));

        // 8 messages, keep the last 4: messages 1-4 are summarized.
        var prompt = model.Calls.Single()[^1].Text;
        Assert.Contains("Earlier summary.", prompt);
        Assert.Contains("assistant: message 4", prompt);
        Assert.DoesNotContain("message 5", prompt);

        var saved = await db.Threads.SingleAsync();
        Assert.Equal("Updated summary.", saved.Summary);
        Assert.Equal(4, saved.SummarizedMessageCount);

        var context = await store.GetContextAsync(saved, default);
        Assert.Equal(["message 5", "message 6", "message 7", "message 8"], context.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task Kept_window_starts_on_a_user_message()
    {
        // 9 messages: keeping the last 4 would start on "assistant: message 6", so message 6 is summarized too.
        var thread = await SeedThreadAsync(Store(), Alice, 9);
        var model = new ScriptedChatClient(ScriptedChatClient.Text("Summary."));

        await Summarizer(model).SummarizeIfNeededAsync(thread.Id, default);

        Assert.Equal(6, (await db.Threads.SingleAsync()).SummarizedMessageCount);
    }

    [Fact]
    public async Task Keeps_the_old_summary_when_the_model_returns_nothing()
    {
        var thread = await SeedThreadAsync(Store(), Alice, 8);
        var model = new ScriptedChatClient(ScriptedChatClient.Text("  "));

        Assert.False(await Summarizer(model).SummarizeIfNeededAsync(thread.Id, default));
        Assert.Equal(0, (await db.Threads.SingleAsync()).SummarizedMessageCount);
    }

    private ConversationStore Store() => new(db, TestTools.Clock(), Options.Create(settings));

    private ConversationSummarizer Summarizer(IChatClient model) =>
        new(db, model, Options.Create(settings), NullLogger<ConversationSummarizer>.Instance);

    // Alternating user/assistant messages named "message 1".."message n".
    private static async Task<ConversationThread> SeedThreadAsync(ConversationStore store, UserId user, int count)
    {
        var thread = store.StartThread(user, "Trip");
        for (var i = 1; i <= count; i++)
        {
            var role = i % 2 == 1 ? ConversationRoles.User : ConversationRoles.Assistant;
            await store.AddMessageAsync(thread, role, $"message {i}", default);
        }

        return thread;
    }
}
