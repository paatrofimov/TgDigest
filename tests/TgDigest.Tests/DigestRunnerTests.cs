using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TgDigest.Core;

namespace TgDigest.Tests;

public class DigestRunnerTests
{
    private const string SecretText = "пароль от сейфа 1234";
    private const string SecretTitle = "Тайный чат";

    [Test]
    public async Task Sends_digest_and_logs_no_titles_or_texts()
    {
        var sink = new FakeSink();
        var logs = new CapturingLogger<DigestRunner>();
        var chat = new ChatHistory(
            7,
            SecretTitle,
            ChatKind.Group,
            [new ChatMessage(1, DateTimeOffset.UtcNow, "Аня", SecretText, false)]
        );

        await Runner([chat], sink, logs, new DigestOptions()).RunAsync(CancellationToken.None);

        sink.Parts.Should().ContainSingle().Which.Should().Contain(SecretTitle);
        logs.Lines.Should().NotBeEmpty();
        logs.Lines.Should()
            .NotContain(l =>
                l.Contains(SecretText) || l.Contains(SecretTitle) || l.Contains("Аня")
            );
    }

    [Test]
    public async Task Failed_summary_of_one_chat_does_not_drop_the_digest()
    {
        var sink = new FakeSink();
        var ok = new ChatHistory(
            1,
            "ok",
            ChatKind.Group,
            [new ChatMessage(1, DateTimeOffset.UtcNow, "A", "t", false)]
        );
        var bad = new ChatHistory(
            2,
            "bad",
            ChatKind.Group,
            [new ChatMessage(1, DateTimeOffset.UtcNow, "A", "boom", false)]
        );

        await Runner([ok, bad], sink, new CapturingLogger<DigestRunner>(), new DigestOptions())
            .RunAsync(CancellationToken.None);

        sink.Parts.Should()
            .ContainSingle()
            .Which.Should()
            .Contain("<b>ok</b>")
            .And.Contain("не удалось сжать");
    }

    [TestCase(false, 0)]
    [TestCase(true, 1)]
    public async Task Empty_digest_is_sent_only_with_SendEmpty(bool sendEmpty, int expectedParts)
    {
        var sink = new FakeSink();
        await Runner(
                [],
                sink,
                new CapturingLogger<DigestRunner>(),
                new DigestOptions { SendEmpty = sendEmpty }
            )
            .RunAsync(CancellationToken.None);
        sink.Parts.Should().HaveCount(expectedParts);
    }

    private static DigestRunner Runner(
        IReadOnlyList<ChatHistory> chats,
        FakeSink sink,
        ILogger<DigestRunner> log,
        DigestOptions options
    ) => new(new FakeReader(chats), new FakeSummarizer(), sink, Options.Create(options), log);

    private sealed class FakeReader(IReadOnlyList<ChatHistory> chats) : ITelegramReader
    {
        public Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct) =>
            Task.FromResult(chats);
    }

    private sealed class FakeSummarizer : ISummarizer
    {
        public Task<ChatSummary> SummarizeAsync(ChatHistory chat, CancellationToken ct) =>
            chat.Messages.Any(m => m.Text == "boom")
                ? throw new HttpRequestException("Claude API: 500")
                : Task.FromResult(new ChatSummary(chat, "кратко", false, null));
    }

    private sealed class FakeSink : IDigestSink
    {
        public List<string> Parts { get; } = [];

        public Task SendAsync(IReadOnlyList<string> parts, CancellationToken ct)
        {
            Parts.AddRange(parts);
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            lock (Lines)
                Lines.Add(formatter(state, exception) + exception);
        }
    }
}
