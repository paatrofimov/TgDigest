using FluentAssertions;
using TgDigest.Claude;
using TgDigest.Core;

namespace TgDigest.Tests;

public class FirstPassInputsTests
{
    private static ChatHistory Chat(int messages, int length) =>
        new(
            1,
            "Чат",
            ChatKind.Group,
            Enumerable
                .Range(1, messages)
                .Select(i => new ChatMessage(
                    i,
                    DateTimeOffset.UtcNow,
                    "Аня",
                    new string('а', length),
                    false
                ))
                .ToList()
        );

    [Test]
    public void Short_chat_is_one_request()
    {
        ClaudeSummarizer
            .FirstPassInputs(Chat(3, 50), new DigestOptions(), 60_000)
            .Should()
            .ContainSingle();
    }

    [Test]
    public void Chat_without_messages_is_still_one_request()
    {
        ClaudeSummarizer
            .FirstPassInputs(Chat(0, 0), new DigestOptions(), 60_000)
            .Should()
            .ContainSingle();
    }

    [Test]
    public void Long_chat_is_split_into_numbered_parts()
    {
        var inputs = ClaudeSummarizer.FirstPassInputs(Chat(10, 500), new DigestOptions(), 1_200);

        inputs.Should().HaveCountGreaterThan(1);
        inputs[0].Should().Contain($"часть 1 из {inputs.Count}");
    }
}
