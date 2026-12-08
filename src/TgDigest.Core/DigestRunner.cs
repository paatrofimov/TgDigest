using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TgDigest.Core;

/// <summary>
/// Один проход роли digest. В лог пишутся только счетчики и id чатов: названия и тексты попали бы в логи CI.
/// </summary>
public sealed class DigestRunner(
    ITelegramReader reader,
    ISummarizer summarizer,
    IDigestSink sink,
    IOptions<DigestOptions> options,
    ILogger<DigestRunner> log
)
{
    public const int MaxParallelSummaries = 4;

    public async Task RunAsync(CancellationToken ct)
    {
        var chats = await reader.ReadAsync(ct);
        chats = chats.Where(c => c.Messages.Count > 0).ToList();
        log.LogInformation(
            "Чатов с сообщениями: {Chats}, сообщений: {Messages}",
            chats.Count,
            chats.Sum(c => c.Messages.Count)
        );

        if (chats.Count == 0)
        {
            if (options.Value.SendEmpty || options.Value.DryRun)
                await DeliverAsync([DigestFormatter.EmptyText], ct);
            return;
        }

        var summaries = await SummarizeAllAsync(chats, ct);
        var parts = DigestFormatter.Build(summaries, options.Value.Title);
        await DeliverAsync(parts, ct);
        log.LogInformation(
            "Сводка отправлена: частей {Parts}, требуют ответа {NeedsReply}",
            parts.Count,
            summaries.Count(s => s.NeedsReply)
        );
    }

    private async Task<IReadOnlyList<ChatSummary>> SummarizeAllAsync(
        IReadOnlyList<ChatHistory> chats,
        CancellationToken ct
    )
    {
        using var gate = new SemaphoreSlim(MaxParallelSummaries);
        var tasks = chats.Select(async chat =>
        {
            await gate.WaitAsync(ct);
            try
            {
                return await summarizer.SummarizeAsync(chat, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Один сбойный чат не должен оставить без сводки остальные.
                log.LogWarning(
                    "Саммаризация чата ({Kind}) упала: {Error}",
                    chat.Kind,
                    e.GetType().Name
                );
                return new ChatSummary(
                    chat,
                    "не удалось сжать, открой чат",
                    NeedsReply: false,
                    Why: null
                );
            }
            finally
            {
                gate.Release();
            }
        });
        return await Task.WhenAll(tasks);
    }

    private Task DeliverAsync(IReadOnlyList<string> parts, CancellationToken ct) =>
        sink.SendAsync(parts, ct);
}

/// <summary>Доставка для DryRun: печать в stdout. В CI stdout попадает в лог, поэтому только локально.</summary>
public sealed class ConsoleSink : IDigestSink
{
    public Task SendAsync(IReadOnlyList<string> parts, CancellationToken ct)
    {
        foreach (var part in parts)
            Console.WriteLine(part + "\n----");
        return Task.CompletedTask;
    }
}
