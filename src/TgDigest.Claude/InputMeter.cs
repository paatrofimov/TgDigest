using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TgDigest.Core;

namespace TgDigest.Claude;

/// <param name="Tokens">null, если ключ Claude не задан и токены не считались.</param>
public sealed record InputStats(
    string Mode,
    int Chats,
    int Messages,
    int Requests,
    long Chars,
    long? Tokens
);

/// <summary>Считает объем входа сводки без генерации: модель ничего не пишет, платить не за что.</summary>
/// <remarks>
/// Токены считает эндпоинт count_tokens токенизатором <see cref="ClaudeOptions.Model"/>. Запрос, сводящий части
/// длинного чата, в токены не входит: его вход – ответы частей, их не узнать без генерации.
/// </remarks>
public sealed class InputMeter(HttpClient http, IOptions<ClaudeOptions> options)
{
    public async Task<InputStats> MeasureAsync(
        string mode,
        IReadOnlyList<ChatHistory> chats,
        DigestOptions digest,
        CancellationToken ct
    )
    {
        var opts = options.Value;
        var system = ClaudeSummarizer.LoadPrompt(opts.PromptFile);
        var countTokens = !string.IsNullOrWhiteSpace(opts.ApiKey);
        var withMessages = chats.Where(c => c.Messages.Count > 0).ToList();
        int requests = 0;
        long chars = 0,
            tokens = 0;
        foreach (var chat in withMessages)
        {
            var inputs = ClaudeSummarizer.FirstPassInputs(chat, digest, opts.MaxCharsPerRequest);
            requests += inputs.Count > 1 ? inputs.Count + 1 : 1;
            foreach (var input in inputs)
            {
                chars += system.Length + input.Length;
                if (countTokens)
                    tokens += await CountAsync(opts, system, input, ct);
            }
        }

        return new InputStats(
            mode,
            withMessages.Count,
            withMessages.Sum(c => c.Messages.Count),
            requests,
            chars,
            countTokens ? tokens : null
        );
    }

    private async Task<int> CountAsync(
        ClaudeOptions opts,
        string system,
        string input,
        CancellationToken ct
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://api.anthropic.com/v1/messages/count_tokens"
        )
        {
            Content = JsonContent.Create(
                new
                {
                    model = opts.Model,
                    system,
                    messages = new[] { new { role = "user", content = input } },
                }
            ),
        };
        request.Headers.Add("x-api-key", opts.ApiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Claude count_tokens: {(int)response.StatusCode}");
        var body = await response.Content.ReadFromJsonAsync<CountResponse>(ct);
        return body?.InputTokens ?? 0;
    }

    private sealed record CountResponse(
        [property: JsonPropertyName("input_tokens")] int InputTokens
    );
}
