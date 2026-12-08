using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TgDigest.Bot;

// --role webhook (default): HTTP endpoint for Telegram, run on Cloud Run.
// --role setwebhook: one-shot, points Telegram at Bot:PublicUrl + Bot:Path; needed again only if the url changes.
var role = RoleOf(args);

var builder = WebApplication.CreateBuilder(args);
var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

builder
    .Services.AddOptions<BotOptions>()
    .Bind(builder.Configuration.GetSection(BotOptions.SectionName))
    .Validate(o => o.Token.Length > 0, "Bot:Token is required")
    .Validate(o => o.WebhookSecret.Length > 0, "Bot:WebhookSecret is required")
    .ValidateOnStart();

builder
    .Services.AddOptions<GitHubDispatchOptions>()
    .Bind(builder.Configuration.GetSection(GitHubDispatchOptions.SectionName));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient(WorkflowDispatcher.HttpClientName).AddStandardResilienceHandler();
builder.Services.AddHttpClient("telegram").AddStandardResilienceHandler();
builder.Services.AddSingleton<ITelegramBotClient>(sp => new TelegramBotClient(
    sp.GetRequiredService<IOptions<BotOptions>>().Value.Token,
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("telegram")
));
builder.Services.AddSingleton<WorkflowDispatcher>();
builder.Services.AddSingleton<BotUpdateHandler>();

var app = builder.Build();
var bot = app.Services.GetRequiredService<IOptions<BotOptions>>().Value;

if (role == "setwebhook")
{
    if (string.IsNullOrWhiteSpace(bot.PublicUrl))
    {
        Console.Error.WriteLine("Bot:PublicUrl is required for --role setwebhook");
        return 2;
    }

    var url = bot.PublicUrl.TrimEnd('/') + bot.Path;
    await app
        .Services.GetRequiredService<ITelegramBotClient>()
        .SetWebhook(
            url,
            secretToken: bot.WebhookSecret,
            allowedUpdates: [UpdateType.Message, UpdateType.CallbackQuery],
            dropPendingUpdates: true
        );
    Console.WriteLine($"Вебхук: {url}");
    return 0;
}

if (role != "webhook")
{
    Console.Error.WriteLine($"Unknown role '{role}'. Use webhook or setwebhook.");
    return 2;
}

app.MapGet("/healthz", () => Results.Text("ok"));
app.MapPost(bot.Path, HandleAsync);
await app.RunAsync();
return 0;

// The update is handled before the response: Cloud Run gives the container CPU only while a request is open.
// A failing update still answers 200, otherwise Telegram redelivers it over and over.
static async Task<IResult> HandleAsync(
    HttpRequest request,
    BotUpdateHandler handler,
    IOptions<BotOptions> options,
    ILogger<BotUpdateHandler> log
)
{
    var received = Encoding.UTF8.GetBytes(
        request.Headers["X-Telegram-Bot-Api-Secret-Token"].ToString()
    );
    var expected = Encoding.UTF8.GetBytes(options.Value.WebhookSecret);

    if (!CryptographicOperations.FixedTimeEquals(received, expected))
        return Results.Unauthorized();

    Update? update;
    try
    {
        update = await JsonSerializer.DeserializeAsync<Update>(
            request.Body,
            JsonBotAPI.Options,
            request.HttpContext.RequestAborted
        );
    }
    catch (JsonException)
    {
        return Results.BadRequest();
    }

    if (update is null)
        return Results.BadRequest();

    try
    {
        await handler.HandleAsync(update, request.HttpContext.RequestAborted);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        log.LogError(ex, "Обновление {UpdateId} не обработано", update.Id);
    }

    return Results.Ok();
}

static string RoleOf(string[] args)
{
    var index = Array.IndexOf(args, "--role");
    return index >= 0 && index + 1 < args.Length ? args[index + 1].ToLowerInvariant() : "webhook";
}
