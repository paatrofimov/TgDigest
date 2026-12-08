using System.Net;
using System.Text;

namespace TgDigest.Core;

/// <summary>Собирает сводку в HTML-разметке Telegram (только &lt;b&gt; и &lt;i&gt;) и режет ее на сообщения.</summary>
public static class DigestFormatter
{
    public const int TelegramMessageLimit = 4096;

    public const string EmptyText = "Новых сообщений нет.";

    public static IReadOnlyList<string> Build(
        IReadOnlyList<ChatSummary> summaries,
        string title = "Сводка Telegram",
        int limit = TelegramMessageLimit
    )
    {
        var messageCount = summaries.Sum(s => s.Chat.Messages.Count);
        var header =
            $"<b>{Escape(title)}</b> · чатов: {summaries.Count}, сообщений: {messageCount}";

        var blocks = new List<string>();
        Section(blocks, "Требует ответа", summaries.Where(s => s.NeedsReply));
        Section(
            blocks,
            "Чаты",
            summaries.Where(s => !s.NeedsReply && s.Chat.Kind != ChatKind.Channel)
        );
        Section(
            blocks,
            "Каналы",
            summaries.Where(s => !s.NeedsReply && s.Chat.Kind == ChatKind.Channel)
        );
        return Split(header, blocks, limit);
    }

    private static void Section(List<string> blocks, string name, IEnumerable<ChatSummary> items)
    {
        var ordered = items.OrderByDescending(s => s.Chat.LastMessageAt).ToList();
        if (ordered.Count == 0)
            return;
        blocks.Add($"\n<b>{name}</b>");
        blocks.AddRange(ordered.Select(FormatChat));
    }

    public static string FormatChat(ChatSummary s)
    {
        var line = new StringBuilder();
        line.Append("• <b>")
            .Append(Escape(s.Chat.Title))
            .Append("</b> (")
            .Append(s.Chat.Messages.Count)
            .Append(") — ");
        line.Append(Escape(s.Summary.Trim()));
        if (s.NeedsReply && !string.IsNullOrWhiteSpace(s.Why))
            line.Append("\n  <i>").Append(Escape(s.Why.Trim())).Append("</i>");
        return line.ToString();
    }

    /// <summary>Режет только по границе блока чата. Блок длиннее лимита обрезается: разрыв внутри тега сломал бы разметку.</summary>
    public static IReadOnlyList<string> Split(string header, IEnumerable<string> blocks, int limit)
    {
        var parts = new List<string>();
        var current = new StringBuilder(header);
        foreach (var raw in blocks)
        {
            var block = raw.Length + 1 > limit ? TruncateBlock(raw, limit - 1) : raw;
            if (current.Length + 1 + block.Length > limit)
            {
                parts.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
                current.Append('\n');
            current.Append(block);
        }

        if (current.Length > 0)
            parts.Add(current.ToString());
        return parts;
    }

    public static string Escape(string text) => WebUtility.HtmlEncode(text);

    private static string TruncateBlock(string block, int max)
    {
        // Блок чата: "• <b>title</b> (N) — summary[\n  <i>why</i>]". Обрезаем без тегов, чтобы не оставить незакрытый.
        var plain = WebUtility.HtmlDecode(
            block.Replace("<b>", "").Replace("</b>", "").Replace("<i>", "").Replace("</i>", "")
        );
        var result = new StringBuilder();
        // По Rune, а не char: половинка суррогатной пары (эмодзи) – невалидный UTF-8 для Telegram.
        foreach (var rune in plain.EnumerateRunes())
        {
            var escaped = Escape(rune.ToString());
            if (result.Length + escaped.Length + 1 > max)
                break;
            result.Append(escaped);
        }

        return result.Append('…').ToString();
    }
}
