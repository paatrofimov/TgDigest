using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;

namespace TgDigest.Bot;

public sealed class BotUpdateHandler(
    ITelegramBotClient bot,
    WorkflowDispatcher dispatcher,
    IOptions<BotOptions> options,
    TimeProvider clock,
    ILogger<BotUpdateHandler> log
)
{
    // Registered as a singleton; Cloud Run runs one instance at most, so this is the whole cooldown state.
    private readonly Lock sync = new();
    private DateTimeOffset lastDispatch = DateTimeOffset.MinValue;

    public async Task HandleAsync(Update update, CancellationToken ct)
    {
        var owner = options.Value.OwnerChatId;

        if (update.CallbackQuery is { } callback)
        {
            // И нажал владелец, и кнопка в личном чате с ним: бота могли добавить в группу.
            if (callback.From.Id != owner || callback.Message?.Chat.Id != owner)
            {
                log.LogInformation("Нажатие не от владельца пропущено");
                return;
            }

            await HandleTapAsync(callback, ct);
            return;
        }

        if (update.Message is { } message)
        {
            if (message.Chat.Id != owner || message.From?.Id != owner)
            {
                log.LogInformation("Сообщение не от владельца пропущено");
                return;
            }

            await bot.SendMessage(
                owner,
                DigestMenu.Prompt,
                replyMarkup: DigestMenu.Keyboard(),
                cancellationToken: ct
            );
        }
    }

    private async Task HandleTapAsync(CallbackQuery callback, CancellationToken ct)
    {
        if (DigestMenu.ParseRead(callback.Data) is { } read)
        {
            await HandleReadAsync(callback, read, ct);
            return;
        }

        var request = DigestMenu.Parse(callback.Data);

        if (request is null)
        {
            await bot.AnswerCallbackQuery(
                callback.Id,
                "Кнопка устарела, отправь /start",
                cancellationToken: ct
            );
            return;
        }

        if (!TryStartCooldown())
        {
            await bot.AnswerCallbackQuery(
                callback.Id,
                "Сводка уже готовится, подожди минуту",
                cancellationToken: ct
            );
            return;
        }

        var started = await dispatcher.DispatchAsync(request, ct);

        if (!started)
            ResetCooldown();

        await bot.AnswerCallbackQuery(
            callback.Id,
            started ? "Запустил" : "Не удалось запустить, попробуй еще раз",
            cancellationToken: ct
        );

        if (started && callback.Message is { } menu)
        {
            await bot.EditMessageText(
                menu.Chat.Id,
                menu.Id,
                $"Готовлю сводку: {request.Label}. Придет сюда через несколько минут.\n\n{DigestMenu.Prompt}",
                replyMarkup: DigestMenu.Keyboard(),
                cancellationToken: ct
            );
        }
    }

    private async Task HandleReadAsync(
        CallbackQuery callback,
        ReadRequest read,
        CancellationToken ct
    )
    {
        var started = await dispatcher.DispatchAsync(read, ct);

        await bot.AnswerCallbackQuery(
            callback.Id,
            started ? "Помечаю прочитанным…" : "Не удалось запустить, попробуй еще раз",
            cancellationToken: ct
        );

        // Кнопку убираем, чтобы не нажать дважды; текст сводки остается.
        if (started && callback.Message is { } digest)
            await bot.EditMessageReplyMarkup(digest.Chat.Id, digest.Id, cancellationToken: ct);
    }

    private bool TryStartCooldown()
    {
        var now = clock.GetUtcNow();

        lock (sync)
        {
            if (now - lastDispatch < TimeSpan.FromSeconds(options.Value.CooldownSeconds))
                return false;

            lastDispatch = now;
            return true;
        }
    }

    private void ResetCooldown()
    {
        lock (sync)
            lastDispatch = DateTimeOffset.MinValue;
    }
}
