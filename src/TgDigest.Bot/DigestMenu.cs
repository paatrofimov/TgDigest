using Telegram.Bot.Types.ReplyMarkups;

namespace TgDigest.Bot;

/// <summary>What one button asks for: <c>PeriodDays</c> is null for the unread-only digest.</summary>
public sealed record DigestRequest(int? PeriodDays)
{
    public string Mode => PeriodDays is null ? "Unread" : "Period";

    public string Label =>
        PeriodDays switch
        {
            null => "непрочитанное",
            1 => "за 1 день",
            _ => $"за {PeriodDays} дн.",
        };
}

/// <summary>Tap on «Прочитать» under a digest: mark read what that digest covered.</summary>
public sealed record ReadRequest(long MarksId);

public static class DigestMenu
{
    /// <summary>The button is sent by the digest job (BotSink.ReadButtonData), not by this menu.</summary>
    private const string ReadPrefix = "read:";

    public static ReadRequest? ParseRead(string? data) =>
        data is not null
        && data.StartsWith(ReadPrefix, StringComparison.Ordinal)
        && long.TryParse(data[ReadPrefix.Length..], out var id)
        && id > 0
            ? new ReadRequest(id)
            : null;

    public const string Prompt = "Сводка Telegram. Что собрать?";

    private const string Prefix = "digest:";
    private const string Unread = "unread";

    public static readonly IReadOnlyList<int> Periods = [1, 3, 7];

    public static InlineKeyboardMarkup Keyboard() =>
        new([
            [InlineKeyboardButton.WithCallbackData("📬 Непрочитанное", Prefix + Unread)],
            Periods
                .Select(days => InlineKeyboardButton.WithCallbackData($"{days} дн.", Prefix + days))
                .ToArray(),
        ]);

    /// <summary>Null for data the menu never produces, e.g. a button of an older version of the bot.</summary>
    public static DigestRequest? Parse(string? data)
    {
        if (data is null || !data.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        var value = data[Prefix.Length..];

        if (value == Unread)
            return new DigestRequest(null);

        return int.TryParse(value, out var days) && Periods.Contains(days)
            ? new DigestRequest(days)
            : null;
    }
}
