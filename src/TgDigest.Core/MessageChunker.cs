namespace TgDigest.Core;

/// <summary>Переводит сообщения чата в строки <c>[HH:mm] Автор: текст</c> и режет их на куски под бюджет запроса.</summary>
public static class MessageChunker
{
    public const string MentionMarker = "[упоминание или ответ тебе] ";

    public static string FormatLine(ChatMessage message, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(message.Date, zone);
        var marker = message.MentionsMe ? MentionMarker : "";
        var text = message.Text.ReplaceLineEndings(" ⏎ ");
        return $"[{local:HH:mm}] {marker}{message.Author}: {text}";
    }

    /// <summary>
    /// Куски идут подряд и не делят строку, кроме случая, когда одна строка длиннее бюджета: ее хвост обрезается.
    /// </summary>
    public static IReadOnlyList<string> Chunk(
        IReadOnlyList<ChatMessage> messages,
        TimeZoneInfo zone,
        int maxChars
    )
    {
        var chunks = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var message in messages)
        {
            var line = FormatLine(message, zone);
            if (line.Length > maxChars)
            {
                var cut = maxChars - 1;
                if (char.IsHighSurrogate(line[cut - 1]))
                    cut--;
                line = line[..cut] + "…";
            }
            if (current.Length > 0 && current.Length + 1 + line.Length > maxChars)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
                current.Append('\n');
            current.Append(line);
        }

        if (current.Length > 0)
            chunks.Add(current.ToString());
        return chunks;
    }
}
