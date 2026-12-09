using System.Runtime.InteropServices;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Npgsql;
using TgDigest.Claude;
using TgDigest.Core;
using TgDigest.Storage;
using TgDigest.Telegram;

// `--role login` – один раз локально: вход в аккаунт и сохранение сессии в базу.
// `--role digest` – один проход сводки, его запускает бот через CI. Режим и период – Digest:Mode, Digest:PeriodDays.
// `--role markread` – пометить прочитанным то, что было в сводке с кнопкой; набор отметок – MarkRead:Id.
// `--role stats` – только локально: объем входа сводки по режимам, без генерации и без текстов в выводе.
var builder = Host.CreateApplicationBuilder(args);
var role = builder.Configuration["role"] ?? "digest";
if (role is not ("login" or "digest" or "markread" or "stats"))
{
    Console.Error.WriteLine(
        $"Неизвестная роль '{role}'. Ожидается --role login, digest, markread или stats."
    );
    return 2;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<DigestOptions>(
    builder.Configuration.GetSection(DigestOptions.SectionName)
);
builder.Services.Configure<TelegramOptions>(
    builder.Configuration.GetSection(TelegramOptions.SectionName)
);
builder.Services.Configure<ClaudeOptions>(
    builder.Configuration.GetSection(ClaudeOptions.SectionName)
);

var digestConfig = builder.Configuration.GetSection(DigestOptions.SectionName).Get<DigestOptions>()
    ?? new DigestOptions();

// Повтор по дампу – для настройки промпта: ни Telegram, ни база не нужны, сводка только печатается.
var replay = role == "digest" && !string.IsNullOrWhiteSpace(digestConfig.ReplayPath);

if (!replay)
{
    builder.Services.AddNpgsqlDataSource(
        builder.Configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Не задан ConnectionStrings__Postgres.")
    );
    builder.Services.AddSingleton<ISessionStore, PostgresSessionStore>();
    builder.Services.AddSingleton<TelegramSession>();
    builder.Services.AddSingleton<TelegramReader>();
    builder.Services.AddSingleton<ReadMarker>();
    // Кнопку «Прочитать» принимает только бот, поэтому отметки нужны только при доставке ботом.
    if (role == "markread" || (digestConfig.Delivery == DeliveryKind.Bot && !digestConfig.DryRun))
        builder.Services.AddSingleton<IReadMarkStore, PostgresReadMarkStore>();
}

if (replay)
{
    builder.Services.PostConfigure<DigestOptions>(o => o.DryRun = true);
    builder.Services.AddSingleton<ITelegramReader>(new ReplayReader(digestConfig.ReplayPath!));
}
else if (!string.IsNullOrWhiteSpace(digestConfig.DumpPath))
    builder.Services.AddSingleton<ITelegramReader>(sp => new DumpingReader(
        sp.GetRequiredService<TelegramReader>(),
        digestConfig.DumpPath
    ));
else
    builder.Services.AddSingleton<ITelegramReader>(sp => sp.GetRequiredService<TelegramReader>());

builder.Services.AddSingleton<DigestRunner>();

builder
    .Services.AddHttpClient<ISummarizer, ClaudeSummarizer>()
    .AddStandardResilienceHandler(o =>
    {
        // Ответ Opus с effort high идет минутами, а не стандартные 10 секунд на попытку.
        // SamplingDuration обязан быть не меньше двух AttemptTimeout, иначе опции не пройдут валидацию.
        o.AttemptTimeout.Timeout = TimeSpan.FromMinutes(5);
        o.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(12);
        o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(10);
    });
builder.Services.AddHttpClient<BotSink>().AddStandardResilienceHandler();
builder.Services.AddHttpClient<InputMeter>().AddStandardResilienceHandler();

if (replay || digestConfig.DryRun)
    builder.Services.AddSingleton<IDigestSink, ConsoleSink>();
else if (digestConfig.Delivery == DeliveryKind.Bot)
    builder.Services.AddSingleton<IDigestSink>(sp => sp.GetRequiredService<BotSink>());
else
    builder.Services.AddSingleton<IDigestSink, SavedMessagesSink>();

using var host = builder.Build();
var log = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("TgDigest");

// Отмена по SIGTERM/SIGINT (отмена джобы, таймаут CI): finally ниже успевает сохранить сессию.
using var cts = new CancellationTokenSource();
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Cancel);
using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, Cancel);

var session = replay ? null : host.Services.GetRequiredService<TelegramSession>();
try
{
    if (role == "login")
    {
        var me = await session!.ConnectAsync(interactive: true, Prompt, cts.Token);
        Console.WriteLine($"Вошли как {me} (id {me.id}). Сессия сохранена в базу.");
    }
    else if (role == "markread")
    {
        var id = builder.Configuration.GetValue<long?>("MarkRead:Id")
            ?? throw new InvalidOperationException("Не задан MarkRead__Id.");
        var marks = await host
            .Services.GetRequiredService<IReadMarkStore>()
            .LoadAsync(id, cts.Token);
        var bot = host.Services.GetRequiredService<BotSink>();
        if (marks is null)
        {
            await bot.SendAsync(["Сводка слишком старая, отметок уже нет."], null, cts.Token);
            return 0;
        }

        await session!.ConnectAsync(interactive: false, prompt: null, cts.Token);
        var marked = await host
            .Services.GetRequiredService<ReadMarker>()
            .MarkAsync(marks, cts.Token);
        await bot.SendAsync([$"✅ Прочитано: чатов {marked}."], null, cts.Token);
    }
    else if (role == "stats")
    {
        await session!.ConnectAsync(interactive: false, prompt: null, cts.Token);
        await PrintStatsAsync(host.Services, session, digestConfig, cts.Token);
    }
    else
    {
        if (session is not null)
            await session.ConnectAsync(interactive: false, prompt: null, cts.Token);
        await host.Services.GetRequiredService<DigestRunner>().RunAsync(cts.Token);
    }

    return 0;
}
catch (SessionExpiredException e)
{
    log.LogError("{Message}", e.Message);
    return 3;
}
catch (TL.RpcException e) when (e.Code == 401)
{
    // AUTH_KEY_UNREGISTERED, SESSION_REVOKED и т.п.: сессию отозвали в «Устройствах» или Telegram ее сбросил.
    log.LogError("{Message} ({Error})", new SessionExpiredException().Message, e.Message);
    return 3;
}
catch (OperationCanceledException) when (cts.IsCancellationRequested)
{
    log.LogWarning("Прогон отменен.");
    return 4;
}
finally
{
    if (session is not null)
    {
        await session.FlushAsync(CancellationToken.None);
        await session.DisposeAsync();
    }
}

// Тот же отбор чатов и те же запросы, что у сводки, но в вывод идут только числа: без названий и текстов.
static async Task PrintStatsAsync(
    IServiceProvider services,
    TelegramSession session,
    DigestOptions config,
    CancellationToken ct
)
{
    var meter = services.GetRequiredService<InputMeter>();
    var modes = new (string Name, DigestMode Mode, int Days)[]
    {
        ("Непрочитанное", DigestMode.Unread, config.PeriodDays),
        ("1 день", DigestMode.Period, 1),
        ("3 дня", DigestMode.Period, 3),
    };
    var rows = new List<InputStats>();
    foreach (var (name, mode, days) in modes)
    {
        var digest = services
            .GetRequiredService<IConfiguration>()
            .GetSection(DigestOptions.SectionName)
            .Get<DigestOptions>()
            ?? new DigestOptions();
        digest.Mode = mode;
        digest.PeriodDays = days;
        var reader = new TelegramReader(
            session,
            Options.Create(digest),
            TimeProvider.System,
            services.GetRequiredService<ILogger<TelegramReader>>()
        );
        var chats = await reader.ReadAsync(ct);
        rows.Add(await meter.MeasureAsync(name, chats, digest, ct));
    }

    Console.WriteLine();
    Console.WriteLine("Режим          | Чатов | Сообщений | Запросов | Символов  | Токенов входа");
    foreach (var r in rows)
        Console.WriteLine(
            $"{r.Mode, -14} | {r.Chats, 5} | {r.Messages, 9} | {r.Requests, 8} | {r.Chars, 9} | {r.Tokens?.ToString() ?? "нет ключа Claude"}"
        );
}

void Cancel(PosixSignalContext context)
{
    context.Cancel = true;
    cts.Cancel();
}

static string? Prompt(string what)
{
    var label = what switch
    {
        "phone_number" => "Номер телефона в международном формате (+…)",
        "verification_code" => "Код из Telegram",
        "password" => "Пароль 2FA",
        _ => what,
    };
    Console.Write($"{label}: ");
    return what == "password" ? ReadHidden() : Console.ReadLine();
}

static string ReadHidden()
{
    var chars = new List<char>();
    while (true)
    {
        var key = Console.ReadKey(intercept: true);
        if (key.Key == ConsoleKey.Enter)
            break;
        if (key.Key == ConsoleKey.Backspace)
        {
            if (chars.Count > 0)
                chars.RemoveAt(chars.Count - 1);
        }
        else
            chars.Add(key.KeyChar);
    }

    Console.WriteLine();
    return new string(chars.ToArray());
}
