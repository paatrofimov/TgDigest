using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace TgDigest.Bot;

/// <summary>Starts <c>digest.yml</c> through the GitHub <c>workflow_dispatch</c> API.</summary>
public sealed class WorkflowDispatcher(
    IHttpClientFactory httpFactory,
    IOptions<GitHubDispatchOptions> options,
    ILogger<WorkflowDispatcher> log
)
{
    public const string HttpClientName = "github";

    public async Task<bool> DispatchAsync(DigestRequest request, CancellationToken ct)
    {
        var opts = options.Value;

        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"https://api.github.com/repos/{opts.Repository}/actions/workflows/{opts.Workflow}/dispatches"
        );

        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opts.Token);
        message.Headers.Accept.ParseAdd("application/vnd.github+json");
        message.Headers.UserAgent.ParseAdd("TgDigest");
        message.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        message.Content = JsonContent.Create(new { @ref = opts.Ref, inputs = Inputs(request) });

        try
        {
            using var response = await httpFactory
                .CreateClient(HttpClientName)
                .SendAsync(message, ct);

            if (response.IsSuccessStatusCode)
            {
                log.LogInformation(
                    "Сводка запущена: {Mode}, {Days} дн.",
                    request.Mode,
                    request.PeriodDays
                );
                return true;
            }

            var body = await response.Content.ReadAsStringAsync(ct);
            log.LogWarning(
                "GitHub не запустил сводку: {Status} {Body}",
                (int)response.StatusCode,
                body
            );
            return false;
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning(ex, "GitHub не запустил сводку");
            return false;
        }
    }

    /// <summary>
    /// Values are strings: the dispatch API rejects numbers. The digest goes back to the bot chat whatever
    /// <c>DIGEST_DELIVERY</c> says, and an empty one is still sent so a tap is always answered.
    /// </summary>
    public static Dictionary<string, string> Inputs(DigestRequest request) =>
        new()
        {
            ["mode"] = request.Mode,
            ["period-days"] = (request.PeriodDays ?? 1).ToString(),
            ["delivery"] = "Bot",
            ["send-empty"] = "true",
        };
}
