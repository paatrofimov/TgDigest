using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TgDigest.Core;

namespace TgDigest.Claude;

public sealed class ClaudeOptions
{
    public const string SectionName = "Claude";

    public string ApiKey { get; set; } = "";

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>
    /// Включает и рассуждения модели: на текущих моделях они идут в этот же лимит. При effort high
    /// рассуждения длинные, с маленьким лимитом ответ обрывается до текста.
    /// </summary>
    public int MaxTokens { get; set; } = 16000;

    /// <summary><c>output_config.effort</c>: low/medium/high. High – самое внимательное чтение, но дороже и дольше.</summary>
    public string Effort { get; set; } = "high";

    /// <summary>Бюджет текста чата на один запрос, в символах. Длиннее – саммари по кускам, затем саммари саммари.</summary>
    public int MaxCharsPerRequest { get; set; } = 60_000;

    /// <summary>Системный промпт. Относительный путь – от папки сборки, куда копируется prompts/ из TgDigest.Host.</summary>
    public string PromptFile { get; set; } = "prompts/summarize.txt";
}

public sealed class ClaudeSummarizer(
    HttpClient http,
    IOptions<ClaudeOptions> options,
    IOptions<DigestOptions> digestOptions
) : ISummarizer
{
    private readonly Lazy<string> systemPrompt = new(() => LoadPrompt(options.Value.PromptFile));

    public async Task<ChatSummary> SummarizeAsync(ChatHistory chat, CancellationToken ct)
    {
        var digest = digestOptions.Value;
        var scope = ScopeOf(digest);
        var inputs = FirstPassInputs(chat, digest, options.Value.MaxCharsPerRequest);
        if (inputs.Count == 1)
            return ToSummary(chat, await AskAsync(inputs[0], ct));

        var partials = new List<ClaudeVerdict>();
        foreach (var input in inputs)
            partials.Add(await AskAsync(input, ct));

        var combined = string.Join(
            "\n",
            partials.Select(
                (p, i) =>
                    $"Часть {i + 1}: {p.Summary}" + (p.NeedsReply ? $" (ждут ответа: {p.Why})" : "")
            )
        );
        var final = await AskAsync(
            BuildInput(chat, combined, scope, "это сводки частей чата по порядку, сведи их в одну"),
            ct
        );
        return ToSummary(
            chat,
            final with
            {
                NeedsReply = final.NeedsReply || partials.Any(p => p.NeedsReply),
            }
        );
    }

    /// <summary>Промпт читается из файла на каждом запуске, чтобы его можно было править без пересборки.</summary>
    public static string LoadPrompt(string path)
    {
        var full = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
        var text = File.ReadAllText(full).Trim();
        return text.Length > 0
            ? text
            : throw new InvalidOperationException($"Пустой файл промпта: {full}");
    }

    /// <summary>
    /// Возвращает запросы первого прохода по чату: один, если чат влезает в лимит, иначе по запросу на кусок.
    /// </summary>
    /// <remarks>Для нескольких кусков после них идет еще один запрос, сводящий ответы частей.</remarks>
    public static IReadOnlyList<string> FirstPassInputs(
        ChatHistory chat,
        DigestOptions digest,
        int maxCharsPerRequest
    )
    {
        var scope = ScopeOf(digest);
        var chunks = MessageChunker.Chunk(
            chat.Messages,
            ResolveZone(digest.TimeZone),
            maxCharsPerRequest
        );
        if (chunks.Count <= 1)
            return [BuildInput(chat, chunks.FirstOrDefault() ?? "", scope)];

        return chunks
            .Select((c, i) => BuildInput(chat, c, scope, $"часть {i + 1} из {chunks.Count}"))
            .ToList();
    }

    public static string ScopeOf(DigestOptions digest) =>
        digest.Mode == DigestMode.Period
            ? $"все сообщения за последние {digest.PeriodDays} дн., включая прочитанные и ответы владельца"
            : "только непрочитанные сообщения";

    public static string BuildInput(
        ChatHistory chat,
        string body,
        string scope,
        string? note = null
    )
    {
        var sb = new StringBuilder();
        sb.Append("Чат: ")
            .Append(chat.Title)
            .Append(" (")
            .Append(KindName(chat.Kind))
            .Append(")\n");
        sb.Append("Что в выборке: ").Append(scope).Append('\n');
        if (note is not null)
            sb.Append("Примечание: ").Append(note).Append('\n');
        // Закрывающий тег внутри сообщений не дает выйти из блока данных.
        sb.Append("<chat>\n").Append(body.Replace("</chat>", "</ chat>")).Append("\n</chat>");
        return sb.ToString();
    }

    private async Task<ClaudeVerdict> AskAsync(string input, CancellationToken ct)
    {
        var opts = options.Value;
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.anthropic.com/v1/messages"
        )
        {
            Content = JsonContent.Create(
                new
                {
                    model = opts.Model,
                    max_tokens = opts.MaxTokens,
                    output_config = new { effort = opts.Effort },
                    system = systemPrompt.Value,
                    messages = new[] { new { role = "user", content = input } },
                }
            ),
        };
        request.Headers.Add("x-api-key", opts.ApiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Claude API: {(int)response.StatusCode}");

        var body = await response.Content.ReadFromJsonAsync<MessagesResponse>(ct);
        var text = string.Concat(
            body?.Content?.Where(c => c.Type == "text").Select(c => c.Text) ?? []
        );
        return ClaudeResponseParser.Parse(text);
    }

    private static ChatSummary ToSummary(ChatHistory chat, ClaudeVerdict v) =>
        new(chat, v.Summary, v.NeedsReply, string.IsNullOrWhiteSpace(v.Why) ? null : v.Why);

    private static TimeZoneInfo ResolveZone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    private static string KindName(ChatKind kind) =>
        kind switch
        {
            ChatKind.Private => "личный чат",
            ChatKind.Bot => "бот",
            ChatKind.Group => "группа",
            ChatKind.Channel => "канал",
            _ => kind.ToString(),
        };

    private sealed record MessagesResponse(
        [property: JsonPropertyName("content")] ContentBlock[]? Content
    );

    private sealed record ContentBlock(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text
    );
}

public sealed record ClaudeVerdict(string Summary, bool NeedsReply, string? Why);

public static class ClaudeResponseParser
{
    /// <summary>
    /// Достает JSON из ответа модели, даже если он обернут в ```json или окружен текстом.
    /// Битый JSON не роняет сводку: текст ответа идет в summary как есть.
    /// </summary>
    public static ClaudeVerdict Parse(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            try
            {
                using var doc = JsonDocument.Parse(text[start..(end + 1)]);
                var root = doc.RootElement;
                if (
                    root.TryGetProperty("summary", out var summary)
                    && summary.ValueKind == JsonValueKind.String
                )
                {
                    var needsReply =
                        root.TryGetProperty("needs_reply", out var nr)
                        && nr.ValueKind is JsonValueKind.True;
                    var why =
                        root.TryGetProperty("why", out var w) && w.ValueKind == JsonValueKind.String
                            ? w.GetString()
                            : null;
                    return new ClaudeVerdict(summary.GetString()!, needsReply, why);
                }
            }
            catch (JsonException) { }
        }

        var fallback = text.Trim();
        return new ClaudeVerdict(
            fallback.Length == 0 ? "пустой ответ модели, открой чат" : fallback,
            false,
            null
        );
    }
}
