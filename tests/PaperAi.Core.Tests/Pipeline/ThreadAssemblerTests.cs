using PaperAi.Core.Pipeline;

namespace PaperAi.Core.Tests.Pipeline;

public class ThreadAssemblerTests
{
    [Fact]
    public void Depth_zero_keeps_every_post_separate()
    {
        var items = new[] { Make.Item(1, "a"), Make.Item(2, "b", replyTo: "1") };

        var stories = ThreadAssembler.Build(items, [], 0);

        Assert.Equal(2, stories.Count);
        Assert.All(stories, s => Assert.Single(s.Items));
    }

    [Fact]
    public void Replies_are_glued_up_to_the_depth_and_deeper_ones_start_a_new_story()
    {
        // 1 <- 2 <- 3 <- 4 <- 5
        var items = new[]
        {
            Make.Item(1, "root"),
            Make.Item(2, "r1", replyTo: "1"),
            Make.Item(3, "r2", replyTo: "2"),
            Make.Item(4, "r3", replyTo: "3"),
            Make.Item(5, "r4", replyTo: "4"),
        };

        var stories = ThreadAssembler.Build(items, [], 3);

        Assert.Equal(2, stories.Count);
        var first = stories.Single(s => s.Items[0].Id == 1);
        Assert.Equal([1L, 2, 3, 4], first.Items.Select(i => i.Id));
        var second = stories.Single(s => s.Items[0].Id == 5);
        Assert.Single(second.Items);
    }

    [Fact]
    public void Siblings_join_the_same_story_in_publication_order()
    {
        var items = new[]
        {
            Make.Item(1, "root"),
            Make.Item(3, "later reply", replyTo: "1"),
            Make.Item(2, "earlier reply", replyTo: "1"),
        };

        var story = Assert.Single(ThreadAssembler.Build(items, [], 1));

        Assert.Equal([1L, 2, 3], story.Items.Select(i => i.Id));
    }

    [Fact]
    public void Ancestor_outside_the_window_is_context_and_the_reply_is_the_news()
    {
        var parent = Make.Item(1, "old post");
        var reply = Make.Item(2, "update", replyTo: "1");

        var story = Assert.Single(ThreadAssembler.Build([reply], [parent], 3));

        Assert.Equal([1L, 2], story.Items.Select(i => i.Id));
        Assert.Contains(1L, story.ContextIds);
        Assert.Equal(2, story.Anchor.Id);
        Assert.Equal([2L], story.NewsItems.Select(i => i.Id));
    }

    [Fact]
    public void Context_without_news_is_dropped()
    {
        var stories = ThreadAssembler.Build([Make.Item(5, "news")], [Make.Item(1, "unrelated context")], 3);

        var story = Assert.Single(stories);
        Assert.Equal(5, story.Anchor.Id);
    }

    [Fact]
    public void Replies_in_other_sources_are_not_glued()
    {
        var a = Make.Item(1, "root", sourceId: 1);
        var b = Make.Item(2, "reply in another source", replyTo: "1", sourceId: 2);

        Assert.Equal(2, ThreadAssembler.Build([a, b], [], 3).Count);
    }

    [Fact]
    public void Reply_cycles_do_not_hang()
    {
        var a = Make.Item(1, "a", replyTo: "2");
        var b = Make.Item(2, "b", replyTo: "1");

        var stories = ThreadAssembler.Build([a, b], [], 3);

        Assert.Equal(2, stories.Sum(s => s.Items.Count));
    }
}
