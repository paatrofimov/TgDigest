namespace TgDigest.Core;

public enum ChatKind
{
    Private,
    Bot,
    Group,
    Channel,
}

/// <summary>Диалог из списка Telegram до применения правил выбора.</summary>
/// <param name="LastMessageAt">Дата последнего сообщения; null, если Telegram ее не вернул.</param>
public sealed record ChatCandidate(
    long Id,
    string? Username,
    string Title,
    ChatKind Kind,
    int UnreadCount,
    bool UnreadMark,
    bool IsMuted,
    bool IsArchived,
    DateTimeOffset? LastMessageAt = null
);

/// <param name="MentionsMe">Telegram ставит этот флаг и на упоминание, и на ответ на сообщение владельца аккаунта.</param>
public sealed record ChatMessage(
    int Id,
    DateTimeOffset Date,
    string Author,
    string Text,
    bool MentionsMe
);

/// <param name="Messages">От старых к новым.</param>
public sealed record ChatHistory(
    long Id,
    string Title,
    ChatKind Kind,
    IReadOnlyList<ChatMessage> Messages
)
{
    public DateTimeOffset LastMessageAt =>
        Messages.Count == 0 ? DateTimeOffset.MinValue : Messages[^1].Date;
}

public sealed record ChatSummary(ChatHistory Chat, string Summary, bool NeedsReply, string? Why);
