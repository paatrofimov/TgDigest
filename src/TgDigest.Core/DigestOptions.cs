namespace TgDigest.Core;

public enum DeliveryKind
{
    SavedMessages,
    Bot,
}

public enum DigestMode
{
    /// <summary>Все непрочитанное, любой давности; на чат – не больше <see cref="DigestOptions.MaxMessagesPerChat"/> последних.</summary>
    Unread,

    /// <summary>Все сообщения за <see cref="DigestOptions.PeriodDays"/>, прочитанные и свои тоже.</summary>
    Period,
}

public sealed class DigestOptions
{
    public const string SectionName = "Digest";

    public DigestMode Mode { get; set; } = DigestMode.Unread;

    public int PeriodDays { get; set; } = 3;

    public DeliveryKind Delivery { get; set; } = DeliveryKind.SavedMessages;

    public string? BotToken { get; set; }

    public string? ChatId { get; set; }

    /// <summary>Замьюченные личные чаты и группы. На каналы не влияет: они берутся и замьюченными.</summary>
    public bool IncludeMuted { get; set; } = true;

    public bool IncludeChannels { get; set; } = true;

    public bool IncludeArchived { get; set; }

    /// <summary>Id или @username. Перекрывают правила выше и <see cref="ExcludeChats"/>.</summary>
    public string[] IncludeChats { get; set; } = [];

    /// <summary>Id или @username. Сюда же – чаты, текст которых нельзя отдавать в Anthropic API.</summary>
    public string[] ExcludeChats { get; set; } = [];

    public int MaxMessagesPerChat { get; set; } = 200;

    /// <summary>Лимит на чат в режиме <see cref="DigestMode.Period"/>: за неделю активный чат пишет больше.</summary>
    public int PeriodMaxMessagesPerChat { get; set; } = 500;

    public bool SendEmpty { get; set; }

    /// <summary>Печатать сводку в stdout вместо отправки. В CI stdout попадает в лог, поэтому только локально.</summary>
    public bool DryRun { get; set; }

    /// <summary>
    /// Только локально: куда сохранить прочитанные чаты (JSON с текстами переписок), чтобы потом гонять по ним
    /// промпт через <see cref="ReplayPath"/>, не ходя в Telegram.
    /// </summary>
    public string? DumpPath { get; set; }

    /// <summary>Только локально: брать чаты из файла <see cref="DumpPath"/> вместо Telegram. Включает DryRun.</summary>
    public string? ReplayPath { get; set; }

    /// <summary>IANA-зона для времени сообщений в запросе к модели, например <c>Europe/Moscow</c>.</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Нижняя граница по дате; null – без границы (режим Unread).</summary>
    public DateTimeOffset? Since(DateTimeOffset now) =>
        Mode == DigestMode.Period ? now.AddDays(-PeriodDays) : null;

    public int MessageLimit =>
        Mode == DigestMode.Period ? PeriodMaxMessagesPerChat : MaxMessagesPerChat;

    public string Title =>
        Mode == DigestMode.Period
            ? $"Сводка Telegram за {PeriodDays} дн."
            : "Сводка Telegram: непрочитанное";
}
