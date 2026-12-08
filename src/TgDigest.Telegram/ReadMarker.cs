using Microsoft.Extensions.Logging;
using TgDigest.Core;
using TL;

namespace TgDigest.Telegram;

/// <summary>
/// Роль markread: помечает прочитанным то, что было в сводке, по кнопке владельца под ней. Единственное место,
/// где разрешены вызовы, меняющие прочитанность (ReadOnlyGuardTests). Сообщения, пришедшие после сводки,
/// остаются непрочитанными: граница – <see cref="ReadMark.UpTo"/>, а не текущее последнее сообщение.
/// </summary>
public sealed class ReadMarker(TelegramSession session, ILogger<ReadMarker> log)
{
    /// <returns>Сколько чатов помечено.</returns>
    public async Task<int> MarkAsync(IReadOnlyList<ReadMark> marks, CancellationToken ct)
    {
        var client = session.Client;
        var dialogs = await client.Messages_GetAllDialogs();
        var byId = new Dictionary<long, (Dialog Dialog, IPeerInfo Peer)>();
        foreach (var dialog in dialogs.dialogs.OfType<Dialog>())
            if (dialogs.UserOrChat(dialog) is { } peer)
                byId.TryAdd(peer.ID, (dialog, peer));

        var marked = 0;
        foreach (var mark in marks)
        {
            ct.ThrowIfCancellationRequested();
            if (!byId.TryGetValue(mark.ChatId, out var found))
                continue;

            var inputPeer = found.Peer switch
            {
                User u => u.ToInputPeer(),
                ChatBase c => c.ToInputPeer(),
                _ => null,
            };
            if (inputPeer is null)
                continue;

            if (found.Dialog.read_inbox_max_id < mark.UpTo)
                await client.ReadHistory(inputPeer, mark.UpTo);
            if (found.Dialog.flags.HasFlag(Dialog.Flags.unread_mark))
                await client.Messages_MarkDialogUnread(inputPeer, unread: false);

            marked++;
            await Task.Delay(Random.Shared.Next(300, 500), ct);
        }

        log.LogInformation("Помечено прочитанным чатов: {Marked} из {Total}", marked, marks.Count);
        return marked;
    }
}
