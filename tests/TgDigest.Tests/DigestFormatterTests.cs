using FluentAssertions;
using TgDigest.Core;

namespace TgDigest.Tests;

public class DigestFormatterTests
{
    private static ChatSummary Summary(
        string title,
        bool needsReply,
        int minutesAgo,
        string summary = "обсудили",
        string? why = null,
        ChatKind kind = ChatKind.Group
    )
    {
        var at = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero).AddMinutes(-minutesAgo);
        var chat = new ChatHistory(
            title.GetHashCode(),
            title,
            kind,
            [new ChatMessage(1, at, "A", "t", false)]
        );
        return new ChatSummary(chat, summary, needsReply, why);
    }

    [Test]
    public void Puts_needs_reply_first_then_rest_by_last_message()
    {
        var parts = DigestFormatter.Build([
            Summary("old", false, 60),
            Summary("ask", true, 120, why: "ждут"),
            Summary("new", false, 5),
        ]);

        var text = parts.Should().ContainSingle().Subject;
        text.Should().StartWith("<b>Сводка Telegram</b> · чатов: 3, сообщений: 3");
        text.IndexOf("Требует ответа").Should().BeLessThan(text.IndexOf("<b>ask</b>"));
        text.IndexOf("<b>ask</b>").Should().BeLessThan(text.IndexOf("<b>new</b>"));
        text.IndexOf("<b>new</b>").Should().BeLessThan(text.IndexOf("<b>old</b>"));
        text.Should().Contain("<i>ждут</i>");
    }

    [Test]
    public void Channels_go_to_their_own_section_after_chats_with_the_given_title()
    {
        var text = DigestFormatter
            .Build(
                [Summary("news", false, 1, kind: ChatKind.Channel), Summary("friends", false, 60)],
                "Сводка Telegram за 7 дн."
            )
            .Should()
            .ContainSingle()
            .Subject;

        text.Should().StartWith("<b>Сводка Telegram за 7 дн.</b>");
        text.IndexOf("<b>Чаты</b>").Should().BeLessThan(text.IndexOf("<b>friends</b>"));
        text.IndexOf("<b>friends</b>").Should().BeLessThan(text.IndexOf("<b>Каналы</b>"));
        text.IndexOf("<b>Каналы</b>").Should().BeLessThan(text.IndexOf("<b>news</b>"));
    }

    [Test]
    public void Escapes_html_in_titles_and_summaries()
    {
        var line = DigestFormatter.FormatChat(Summary("<script>&", false, 0, summary: "a < b"));
        line.Should().Contain("<b>&lt;script&gt;&amp;</b>").And.Contain("a &lt; b");
    }

    [Test]
    public void Splits_only_between_chat_blocks_and_respects_limit()
    {
        var summaries = Enumerable
            .Range(0, 40)
            .Select(i => Summary($"chat{i:00}", false, i, new string('x', 150)))
            .ToList();
        var parts = DigestFormatter.Build(summaries, limit: 1000);

        parts.Should().HaveCountGreaterThan(1);
        parts.Should().OnlyContain(p => p.Length <= 1000);
        // Ни один блок чата не разрезан: каждое название встречается целиком ровно один раз.
        for (var i = 0; i < 40; i++)
            parts.Count(p => p.Contains($"<b>chat{i:00}</b>")).Should().Be(1);
    }

    [Test]
    public void Truncates_block_longer_than_limit_without_broken_tags()
    {
        var parts = DigestFormatter.Build(
            [Summary("big", false, 0, new string('<', 3000))],
            limit: 500
        );
        parts.Should().OnlyContain(p => p.Length <= 500);
        parts[^1].Should().NotContain("<b>big").And.EndWith("…");
    }
}
