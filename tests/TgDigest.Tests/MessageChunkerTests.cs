using FluentAssertions;
using TgDigest.Core;

namespace TgDigest.Tests;

public class MessageChunkerTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 8, 5, 7, 0, TimeSpan.Zero);

    [Test]
    public void Formats_time_in_zone_author_and_mention_marker()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "plus4",
            TimeSpan.FromHours(4),
            "plus4",
            "plus4"
        );
        var line = MessageChunker.FormatLine(
            new ChatMessage(1, At, "Аня", "привет\nкак дела", MentionsMe: true),
            zone
        );
        line.Should().Be("[09:07] [упоминание или ответ тебе] Аня: привет ⏎ как дела");
    }

    [Test]
    public void Keeps_everything_in_one_chunk_when_it_fits()
    {
        var messages = Enumerable
            .Range(1, 5)
            .Select(i => new ChatMessage(i, At, "A", "x", false))
            .ToList();
        MessageChunker.Chunk(messages, TimeZoneInfo.Utc, 10_000).Should().ContainSingle();
    }

    [Test]
    public void Splits_by_whole_lines_within_budget_and_keeps_order()
    {
        var messages = Enumerable
            .Range(1, 50)
            .Select(i => new ChatMessage(i, At, "A", $"m{i:00}", false))
            .ToList();
        var chunks = MessageChunker.Chunk(messages, TimeZoneInfo.Utc, 100);

        chunks.Should().HaveCountGreaterThan(1);
        chunks.Should().OnlyContain(c => c.Length <= 100);
        var lines = string.Join("\n", chunks).Split('\n');
        lines.Should().HaveCount(50);
        lines[0].Should().EndWith("m01");
        lines[^1].Should().EndWith("m50");
    }

    [Test]
    public void Truncates_single_line_longer_than_budget()
    {
        var messages = new[] { new ChatMessage(1, At, "A", new string('x', 500), false) };
        var chunks = MessageChunker.Chunk(messages, TimeZoneInfo.Utc, 100);
        chunks.Should().ContainSingle().Which.Should().HaveLength(100).And.EndWith("…");
    }
}
