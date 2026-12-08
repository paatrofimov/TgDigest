namespace TgDigest.Core;

public interface ITelegramReader
{
    Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct);
}

public interface ISummarizer
{
    Task<ChatSummary> SummarizeAsync(ChatHistory chat, CancellationToken ct);
}

public interface IDigestSink
{
    /// <param name="parts">HTML-текст, уже нарезанный под лимит одного сообщения Telegram.</param>
    /// <param name="readMarksId">Набор отметок для кнопки «Прочитать»; null – без кнопки.</param>
    Task SendAsync(IReadOnlyList<string> parts, long? readMarksId, CancellationToken ct);
}

/// <summary>Отметки «докуда прочитано» каждой сводки: кнопка под сводкой ссылается на них по id.</summary>
public interface IReadMarkStore
{
    Task<long> SaveAsync(IReadOnlyList<ReadMark> marks, CancellationToken ct);

    /// <returns>null, если набора нет (удален за давностью).</returns>
    Task<IReadOnlyList<ReadMark>?> LoadAsync(long id, CancellationToken ct);
}

/// <summary>Зашифрованные байты сессии MTProto (шифрует сам WTelegramClient ключом из api_hash).</summary>
public interface ISessionStore
{
    Task<byte[]?> LoadAsync(CancellationToken ct);

    Task SaveAsync(byte[] data, CancellationToken ct);
}
