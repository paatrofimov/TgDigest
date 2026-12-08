using FluentAssertions;
using TgDigest.Core;

namespace TgDigest.Tests;

public class ChatSelectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private static ChatCandidate Chat(
        ChatKind kind = ChatKind.Private,
        int unread = 3,
        bool mark = false,
        bool muted = false,
        bool archived = false,
        long id = 42,
        string? username = "friend",
        double lastHoursAgo = 1
    ) =>
        new(
            id,
            username,
            "Title",
            kind,
            unread,
            mark,
            muted,
            archived,
            Now.AddHours(-lastHoursAgo)
        );

    private static bool Selected(ChatCandidate chat, DigestOptions? options = null) =>
        ChatSelector.IsSelected(chat, options ?? new DigestOptions(), Now);

    [Test]
    public void Selects_plain_unread_chat() => Selected(Chat()).Should().BeTrue();

    [Test]
    public void Skips_chat_without_unread() => Selected(Chat(unread: 0)).Should().BeFalse();

    [Test]
    public void Selects_chat_marked_unread() =>
        Selected(Chat(unread: 0, mark: true)).Should().BeTrue();

    [Test]
    public void Includes_muted_chats_by_default() =>
        Selected(Chat(kind: ChatKind.Group, muted: true)).Should().BeTrue();

    [Test]
    public void Muted_chats_can_be_switched_off() =>
        Selected(
                Chat(kind: ChatKind.Group, muted: true),
                new DigestOptions { IncludeMuted = false }
            )
            .Should()
            .BeFalse();

    [Test]
    public void Skips_archived_chats_by_default() =>
        Selected(Chat(kind: ChatKind.Group, archived: true)).Should().BeFalse();

    [Test]
    public void Includes_channels_by_default_even_when_muted() =>
        Selected(Chat(kind: ChatKind.Channel, muted: true)).Should().BeTrue();

    [Test]
    public void Channels_can_be_switched_off() =>
        Selected(Chat(kind: ChatKind.Channel), new DigestOptions { IncludeChannels = false })
            .Should()
            .BeFalse();

    [Test]
    public void Archived_channel_needs_IncludeArchived() =>
        Selected(Chat(kind: ChatKind.Channel, archived: true)).Should().BeFalse();

    [Test]
    public void Each_rule_can_be_switched_off()
    {
        var options = new DigestOptions { IncludeMuted = true, IncludeArchived = true };
        Selected(Chat(kind: ChatKind.Group, muted: true, archived: true), options)
            .Should()
            .BeTrue();
    }

    [TestCase("42")]
    [TestCase("@Friend")]
    public void Exclude_list_wins_over_rules(string key) =>
        Selected(Chat(), new DigestOptions { ExcludeChats = [key] }).Should().BeFalse();

    [Test]
    public void Include_list_wins_over_rules_and_exclude()
    {
        var options = new DigestOptions
        {
            IncludeChats = ["@friend"],
            ExcludeChats = ["42"],
            IncludeChannels = false,
        };
        Selected(Chat(kind: ChatKind.Channel, muted: true, archived: true), options)
            .Should()
            .BeTrue();
    }

    [Test]
    public void Include_list_still_needs_unread() =>
        Selected(Chat(unread: 0), new DigestOptions { IncludeChats = ["42"] }).Should().BeFalse();

    [TestCase(2 * 24, true)]
    [TestCase(4 * 24, false)]
    public void Period_mode_selects_by_last_message_not_by_unread(double hoursAgo, bool expected)
    {
        var options = new DigestOptions { Mode = DigestMode.Period, PeriodDays = 3 };
        Selected(Chat(unread: 0, lastHoursAgo: hoursAgo), options).Should().Be(expected);
    }

    [Test]
    public void Period_mode_skips_chat_with_unknown_last_message()
    {
        var options = new DigestOptions { Mode = DigestMode.Period };
        Selected(Chat() with { LastMessageAt = null }, options).Should().BeFalse();
    }
}
