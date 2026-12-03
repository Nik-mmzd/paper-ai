using TL;

namespace PaperAi.Sources.Telegram.Tests;

/// <summary>Messages in the library's own types (as Telegram sends them) become plugin messages.</summary>
public class MappingTests
{
    [Fact]
    public void Collects_every_address_of_a_message()
    {
        const string text = "Подробности 🔥 на example.com/news и тут";
        var start = text.IndexOf("example.com/news", StringComparison.Ordinal);
        var message = new Message
        {
            id = 42,
            date = new DateTime(2026, 12, 3, 9, 30, 0, DateTimeKind.Utc),
            message = text,
            entities =
            [
                new MessageEntityUrl { offset = start, length = "example.com/news".Length },
                new MessageEntityTextUrl { offset = text.Length - 3, length = 3, url = "https://hidden.example/?erid=abc" },
            ],
            reply_markup = new ReplyInlineMarkup
            {
                rows = [new KeyboardInlineButtonRow { buttons = [new KeyboardInlineButton { text = "Купить", type = new InlineButtonTypeUrl { url = "https://shop.example/" } }] }],
            },
            media = new MessageMediaWebPage { webpage = new WebPage { url = "https://example.com/news" } },
            reply_to = new MessageReplyHeader { reply_to_msg_id = 40 },
            grouped_id = 777,
        };

        var mapped = WTelegramGateway.Map(message)!;

        Assert.Equal(42, mapped.Id);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 9, 30, 0, TimeSpan.Zero), mapped.Date);
        Assert.Equal(text, mapped.Text);
        Assert.Equal(["example.com/news", "https://hidden.example/?erid=abc", "https://shop.example/", "https://example.com/news"], mapped.Links);
        Assert.Equal(40, mapped.ReplyToId);
        Assert.Equal(777, mapped.GroupedId);
        Assert.False(mapped.IsService);
    }

    [Fact]
    public void Replies_to_other_chats_and_service_messages()
    {
        var crossChat = new Message
        {
            id = 1,
            message = "x",
            reply_to = new MessageReplyHeader { reply_to_msg_id = 5, reply_to_peer_id = new PeerChannel { channel_id = 9 } },
        };
        var service = new MessageService { id = 2 };

        Assert.Null(WTelegramGateway.Map(crossChat)!.ReplyToId);
        Assert.Null(WTelegramGateway.Map(crossChat)!.GroupedId);
        Assert.True(WTelegramGateway.Map(service)!.IsService);
    }

    [Fact]
    public void Channels_keep_their_username_and_kind()
    {
        var channel = new Channel { id = 1001, access_hash = 7, title = "Новости", username = "newsday", flags = Channel.Flags.broadcast };
        var group = new Channel { id = 1002, title = "Чат", flags = Channel.Flags.megagroup };

        Assert.Equal(new TgChannel(1001, 7, "Новости", "newsday", true), WTelegramGateway.Map(channel));
        Assert.False(WTelegramGateway.Map(group).IsBroadcast);
    }
}
