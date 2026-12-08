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
    Task SendAsync(IReadOnlyList<string> parts, CancellationToken ct);
}

/// <summary>Зашифрованные байты сессии MTProto (шифрует сам WTelegramClient ключом из api_hash).</summary>
public interface ISessionStore
{
    Task<byte[]?> LoadAsync(CancellationToken ct);

    Task SaveAsync(byte[] data, CancellationToken ct);
}
