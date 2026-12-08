using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TgDigest.Core;

/// <summary>
/// Один проход роли digest. В лог пишутся только счетчики: названия и тексты попали бы в публичные логи CI.
/// </summary>
/// <param name="readMarks">Есть только при доставке ботом: кнопка «Прочитать» бывает только там.</param>
public sealed class DigestRunner(
    ITelegramReader reader,
    ISummarizer summarizer,
    IDigestSink sink,
    IOptions<DigestOptions> options,
    ILogger<DigestRunner> log,
    IReadMarkStore? readMarks = null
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
                await sink.SendAsync([DigestFormatter.EmptyText], readMarksId: null, ct);
            return;
        }

        var summaries = await SummarizeAllAsync(chats, ct);
        var parts = DigestFormatter.Build(summaries, options.Value.Title);
        var marks = chats
            .Where(c => c.ReadUpTo > 0)
            .Select(c => new ReadMark(c.Id, c.ReadUpTo))
            .ToList();
        long? marksId =
            readMarks is not null && marks.Count > 0 ? await readMarks.SaveAsync(marks, ct) : null;
        await sink.SendAsync(parts, marksId, ct);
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
}

/// <summary>Доставка для DryRun: печать в stdout. В CI stdout попадает в лог, поэтому только локально.</summary>
public sealed class ConsoleSink : IDigestSink
{
    public Task SendAsync(IReadOnlyList<string> parts, long? readMarksId, CancellationToken ct)
    {
        foreach (var part in parts)
            Console.WriteLine(part + "\n----");
        return Task.CompletedTask;
    }
}
