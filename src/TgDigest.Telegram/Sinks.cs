using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using TgDigest.Core;
using TL;

namespace TgDigest.Telegram;

/// <summary>Сообщение себе в «Избранное» от своего же аккаунта: бот не нужен, но и уведомления нет.</summary>
public sealed class SavedMessagesSink(TelegramSession session) : IDigestSink
{
    public async Task SendAsync(IReadOnlyList<string> parts, CancellationToken ct)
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
    public async Task SendAsync(IReadOnlyList<string> parts, CancellationToken ct)
    {
        var opts = options.Value;
        if (string.IsNullOrWhiteSpace(opts.BotToken) || string.IsNullOrWhiteSpace(opts.ChatId))
            throw new InvalidOperationException(
                "Для Digest__Delivery=Bot нужны Digest__BotToken и Digest__ChatId."
            );

        foreach (var part in parts)
        {
            var response = await http.PostAsJsonAsync(
                $"https://api.telegram.org/bot{opts.BotToken}/sendMessage",
                new
                {
                    chat_id = opts.ChatId,
                    text = part,
                    parse_mode = "HTML",
                    link_preview_options = new { is_disabled = true },
                },
                ct
            );
            // Тело ответа не логируем и в исключение не кладем: в нем эхо текста сводки.
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Bot API sendMessage: {(int)response.StatusCode}");
        }
    }
}
