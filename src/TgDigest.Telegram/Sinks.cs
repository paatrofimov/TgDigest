using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TgDigest.Core;
using TL;

namespace TgDigest.Telegram;

/// <summary>
/// Сообщение себе в «Избранное» от своего же аккаунта: бот не нужен, но и уведомления нет.
/// Кнопки «Прочитать» здесь нет: ее нажатие принимает только бот.
/// </summary>
public sealed class SavedMessagesSink(TelegramSession session) : IDigestSink
{
    public async Task SendAsync(
        IReadOnlyList<string> parts,
        long? readMarksId,
        CancellationToken ct
    )
    {
        foreach (var part in parts)
        {
            ct.ThrowIfCancellationRequested();
            var text = part;
            var entities = session.Client.HtmlToEntities(ref text);
            await session.Client.SendMessageAsync(InputPeer.Self, text, entities: entities);
        }
    }
}

public sealed class BotSink(HttpClient http, IOptions<DigestOptions> options) : IDigestSink
{
    /// <summary>Формат callback_data кнопки «Прочитать»; разбирает его DigestMenu в TgDigest.Bot.</summary>
    public static string ReadButtonData(long readMarksId) => $"read:{readMarksId}";

    // Без null-полей: reply_markup: null Bot API не обязан принимать.
    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task SendAsync(
        IReadOnlyList<string> parts,
        long? readMarksId,
        CancellationToken ct
    )
    {
        var opts = options.Value;
        if (string.IsNullOrWhiteSpace(opts.BotToken) || string.IsNullOrWhiteSpace(opts.ChatId))
            throw new InvalidOperationException(
                "Для Digest__Delivery=Bot нужны Digest__BotToken и Digest__ChatId."
            );

        for (var i = 0; i < parts.Count; i++)
        {
            object? keyboard =
                readMarksId is { } id && i == parts.Count - 1
                    ? new
                    {
                        inline_keyboard = new[]
                        {
                            new[]
                            {
                                new
                                {
                                    text = "✅ Прочитать всё из сводки",
                                    callback_data = ReadButtonData(id),
                                },
                            },
                        },
                    }
                    : null;
            var response = await http.PostAsJsonAsync(
                $"https://api.telegram.org/bot{opts.BotToken}/sendMessage",
                new
                {
                    chat_id = opts.ChatId,
                    text = parts[i],
                    parse_mode = "HTML",
                    link_preview_options = new { is_disabled = true },
                    reply_markup = keyboard,
                },
                Json,
                ct
            );
            // Тело ответа не логируем и в исключение не кладем: в нем эхо текста сводки.
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Bot API sendMessage: {(int)response.StatusCode}");
        }
    }
}
