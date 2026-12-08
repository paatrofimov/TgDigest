namespace TgDigest.Core;

public static class ChatSelector
{
    public static bool IsSelected(ChatCandidate chat, DigestOptions options, DateTimeOffset now)
    {
        var hasContent =
            options.Mode == DigestMode.Period
                ? chat.LastMessageAt >= options.Since(now)
                : chat.UnreadCount > 0 || chat.UnreadMark;

        if (Matches(chat, options.IncludeChats))
            return hasContent;
        if (Matches(chat, options.ExcludeChats) || !hasContent)
            return false;
        if (chat.Kind == ChatKind.Channel)
            return options.IncludeChannels && (!chat.IsArchived || options.IncludeArchived);
        if (chat.IsMuted && !options.IncludeMuted)
            return false;
        if (chat.IsArchived && !options.IncludeArchived)
            return false;
        return true;
    }

    private static bool Matches(ChatCandidate chat, IEnumerable<string> keys) =>
        keys.Select(k => k.Trim())
            .Any(k =>
                k.StartsWith('@')
                    ? chat.Username is not null
                        && string.Equals(k[1..], chat.Username, StringComparison.OrdinalIgnoreCase)
                    : long.TryParse(k, out var id) && id == chat.Id
            );
}
