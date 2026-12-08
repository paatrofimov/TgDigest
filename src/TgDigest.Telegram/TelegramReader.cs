using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TgDigest.Core;
using TL;

namespace TgDigest.Telegram;

/// <summary>
/// Только чтение: Messages_GetHistory не меняет счетчики непрочитанного. Пометить прочитанным может только
/// <see cref="ReadMarker"/> по кнопке владельца, это проверяет тест ReadOnlyGuardTests.
/// </summary>
public sealed class TelegramReader(
    TelegramSession session,
    IOptions<DigestOptions> options,
    TimeProvider time,
    ILogger<TelegramReader> log
) : ITelegramReader
{
    public const string OwnerAuthor = "Владелец аккаунта";

    private const int ArchiveFolderId = 1;
    private const int PageSize = 100;

    public async Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct)
    {
        var client = session.Client;
        var opts = options.Value;
        var now = time.GetUtcNow();
        var dialogs = await client.Messages_GetAllDialogs();
        var topDates = dialogs
            .messages.OfType<Message>()
            .GroupBy(m => (m.peer_id.ID, m.id))
            .ToDictionary(g => g.Key, g => (DateTimeOffset)g.First().date);

        var selected = new List<(Dialog Dialog, IPeerInfo Peer, ChatCandidate Candidate)>();
        foreach (var dialog in dialogs.dialogs.OfType<Dialog>())
        {
            var peer = dialogs.UserOrChat(dialog);
            if (peer is null)
                continue;
            DateTimeOffset? lastAt = topDates.TryGetValue(
                (dialog.peer.ID, dialog.top_message),
                out var d
            )
                ? d
                : null;
            var candidate = ToCandidate(dialog, peer, now, lastAt);
            if (ChatSelector.IsSelected(candidate, opts, now))
                selected.Add((dialog, peer, candidate));
        }

        log.LogInformation(
            "Режим {Mode}, диалогов: {Total}, выбрано: {Selected}",
            opts.Mode,
            dialogs.dialogs.Length,
            selected.Count
        );

        var since = opts.Since(now);
        var result = new List<ChatHistory>();
        foreach (var (dialog, peer, candidate) in selected)
        {
            ct.ThrowIfCancellationRequested();
            var messages = await ReadChatAsync(dialog, peer, dialogs.users, since, opts);
            // Без id и названия: лог джобы в публичном репо виден всем.
            log.LogInformation(
                "Чат {Index}/{Total} ({Kind}): сообщений {Count}",
                result.Count + 1,
                selected.Count,
                candidate.Kind,
                messages.Count
            );
            result.Add(
                new ChatHistory(
                    candidate.Id,
                    candidate.Title,
                    candidate.Kind,
                    messages,
                    dialog.top_message
                )
            );
            // Последовательно и с паузой, чтобы не выглядеть для Telegram как парсер.
            await Task.Delay(Random.Shared.Next(300, 500), ct);
        }

        return result;
    }

    private async Task<IReadOnlyList<ChatMessage>> ReadChatAsync(
        Dialog dialog,
        IPeerInfo peer,
        Dictionary<long, User> knownUsers,
        DateTimeOffset? since,
        DigestOptions opts
    )
    {
        var client = session.Client;
        var inputPeer = peer switch
        {
            User u => u.ToInputPeer(),
            ChatBase c => c.ToInputPeer(),
            _ => throw new NotSupportedException(peer.GetType().Name),
        };

        var period = opts.Mode == DigestMode.Period;
        // Unread: только новее прочитанного; отметка «непрочитано» без новых сообщений – хотя бы последнее.
        // Period: граница только по дате.
        var minId =
            period ? 0
            : dialog.unread_count > 0 ? dialog.read_inbox_max_id
            : Math.Max(0, dialog.top_message - 1);
        var max = opts.MessageLimit;
        var collected = new List<ChatMessage>();
        var offsetId = 0;
        while (collected.Count < max)
        {
            var page = await client.Messages_GetHistory(
                inputPeer,
                offset_id: offsetId,
                limit: Math.Min(PageSize, max - collected.Count),
                min_id: minId
            );
            var batch = page.Messages;
            if (batch.Length == 0)
                break;

            var tooOld = false;
            foreach (var item in batch)
            {
                offsetId = item.ID;
                if (item is not Message m)
                    continue;
                if (since is { } from && m.date < from)
                {
                    tooOld = true;
                    break;
                }

                var mine = m.flags.HasFlag(Message.Flags.out_);
                // Свои сообщения в режиме Period нужны модели, чтобы понять, ответил ли уже владелец.
                if ((mine && !period) || string.IsNullOrWhiteSpace(m.message))
                    continue;
                var author = mine ? OwnerAuthor : AuthorOf(m, page, knownUsers, peer);
                collected.Add(
                    new ChatMessage(
                        m.id,
                        m.date,
                        author,
                        m.message,
                        m.flags.HasFlag(Message.Flags.mentioned)
                    )
                );
            }

            if (tooOld || batch.Length < PageSize)
                break;
        }

        collected.Reverse();
        return collected;
    }

    private static string AuthorOf(
        Message m,
        Messages_MessagesBase page,
        Dictionary<long, User> knownUsers,
        IPeerInfo chatPeer
    )
    {
        var from = m.from_id ?? m.peer_id;
        var info = page.UserOrChat(from) ?? (knownUsers.TryGetValue(from.ID, out var u) ? u : null);
        return info switch
        {
            User user => user.ToString(),
            ChatBase chat => chat.Title,
            _ => chatPeer is ChatBase c ? c.Title : "?",
        };
    }

    private static ChatCandidate ToCandidate(
        Dialog dialog,
        IPeerInfo peer,
        DateTimeOffset now,
        DateTimeOffset? lastMessageAt
    )
    {
        var (title, kind) = peer switch
        {
            User u => (u.ToString(), u.IsBot ? ChatKind.Bot : ChatKind.Private),
            ChatBase c => (c.Title, c.IsChannel ? ChatKind.Channel : ChatKind.Group),
            _ => ("?", ChatKind.Group),
        };
        return new ChatCandidate(
            peer.ID,
            peer.MainUsername,
            title,
            kind,
            dialog.unread_count,
            dialog.flags.HasFlag(Dialog.Flags.unread_mark),
            IsMuted: dialog.notify_settings?.mute_until > now.UtcDateTime,
            IsArchived: dialog.folder_id == ArchiveFolderId,
            LastMessageAt: lastMessageAt
        );
    }
}
