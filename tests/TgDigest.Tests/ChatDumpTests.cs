using FluentAssertions;
using TgDigest.Core;

namespace TgDigest.Tests;

public class ChatDumpTests
{
    [Test]
    public async Task Dump_then_replay_returns_the_same_chats()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tgdigest-{Guid.NewGuid():N}.dump.json");
        try
        {
            var chats = new[]
            {
                new ChatHistory(
                    -100123,
                    "Канал «Новости» 📰",
                    ChatKind.Channel,
                    [
                        new ChatMessage(
                            5,
                            new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero),
                            "Канал",
                            "текст",
                            false
                        ),
                    ]
                ),
            };

            var read = await new DumpingReader(new FixedReader(chats), path).ReadAsync(
                CancellationToken.None
            );
            var replayed = await new ReplayReader(path).ReadAsync(CancellationToken.None);

            read.Should().BeSameAs(chats);
            replayed.Should().BeEquivalentTo(chats);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FixedReader(IReadOnlyList<ChatHistory> chats) : ITelegramReader
    {
        public Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct) =>
            Task.FromResult(chats);
    }
}
