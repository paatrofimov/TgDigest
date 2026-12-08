namespace TgDigest.Bot;

public sealed class BotOptions
{
    public const string SectionName = "Bot";

    public string Token { get; set; } = "";

    /// <summary>The only chat the bot answers; updates from anyone else are dropped without a reply.</summary>
    public long OwnerChatId { get; set; }

    /// <summary>Telegram sends it in <c>X-Telegram-Bot-Api-Secret-Token</c>; a request without it is rejected.</summary>
    public string WebhookSecret { get; set; } = "";

    /// <summary>Public base url of the service, needed only by <c>--role setwebhook</c>.</summary>
    public string? PublicUrl { get; set; }

    public string Path { get; set; } = "/telegram";

    /// <summary>Taps within this window after a dispatch do not start another run.</summary>
    public int CooldownSeconds { get; set; } = 60;
}

public sealed class GitHubDispatchOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Fine-grained PAT on this repository only, permission Actions: read and write.</summary>
    public string Token { get; set; } = "";

    /// <summary><c>owner/name</c>.</summary>
    public string Repository { get; set; } = "";

    public string Workflow { get; set; } = "digest.yml";

    public string MarkReadWorkflow { get; set; } = "markread.yml";

    public string Ref { get; set; } = "main";
}
