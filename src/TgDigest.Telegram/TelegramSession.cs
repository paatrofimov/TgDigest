using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TgDigest.Core;
using WTelegram;

namespace TgDigest.Telegram;

public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    public string ApiId { get; set; } = "";

    public string ApiHash { get; set; } = "";

    /// <summary>FLOOD_WAIT короче этого ждем внутри клиента, длиннее – ошибка прогона.</summary>
    public int FloodRetryThresholdSeconds { get; set; } = 60;
}

public sealed class SessionExpiredException()
    : Exception("Сессия Telegram недействительна или отсутствует. Запусти локально --role login.");

/// <summary>Владелец клиента MTProto: создает его из сессии в базе и пишет обновленную сессию обратно.</summary>
public sealed class TelegramSession(
    ISessionStore store,
    IOptions<TelegramOptions> options,
    ILogger<TelegramSession> log
) : IAsyncDisposable
{
    private readonly Lock sync = new();
    private Client? client;
    private byte[]? pendingSession;

    public Client Client =>
        client ?? throw new InvalidOperationException("Сначала вызови ConnectAsync.");

    /// <param name="interactive">
    /// false – роль digest: запрос номера, кода или пароля значит, что сессия умерла, и прогон сразу падает,
    /// а не ждет ввода до таймаута джобы.
    /// </param>
    /// <param name="prompt">Ввод номера, кода и пароля для роли login.</param>
    public async Task<TL.User> ConnectAsync(
        bool interactive,
        Func<string, string?>? prompt,
        CancellationToken ct
    )
    {
        var saved = await store.LoadAsync(ct);
        if (saved is null && !interactive)
            throw new SessionExpiredException();

        Helpers.Log = (level, message) =>
        {
            // Уровни совпадают с Microsoft.Extensions.Logging.LogLevel. Ниже Warning клиент пишет детали трафика.
            if (level >= (int)LogLevel.Warning)
                log.Log((LogLevel)level, "WTelegram: {Message}", message);
        };

        client = new Client(key => Config(key, interactive, prompt), saved, OnSessionSaved)
        {
            FloodRetryThreshold = options.Value.FloodRetryThresholdSeconds,
        };
        return await client.LoginUserIfNeeded(reloginOnFailedResume: interactive);
    }

    /// <summary>Пишет последнюю версию сессии в базу. Клиент сохраняет ее часто, поэтому в базу – только здесь.</summary>
    public async Task FlushAsync(CancellationToken ct)
    {
        byte[]? data;
        lock (sync)
        {
            data = pendingSession;
            pendingSession = null;
        }

        if (data is not null)
            await store.SaveAsync(data, ct);
    }

    public async ValueTask DisposeAsync()
    {
        client?.Dispose();
        client = null;
        await Task.CompletedTask;
    }

    private void OnSessionSaved(byte[] data)
    {
        lock (sync)
            pendingSession = data;
    }

    private string? Config(string key, bool interactive, Func<string, string?>? prompt) =>
        key switch
        {
            "api_id" => options.Value.ApiId,
            "api_hash" => options.Value.ApiHash,
            "phone_number"
            or "verification_code"
            or "password" when interactive && prompt is not null => prompt(key),
            "phone_number"
            or "verification_code"
            or "password"
            or "first_name"
            or "last_name"
            or "email"
            or "email_verification_code" => throw new SessionExpiredException(),
            _ => null,
        };
}
