using System.Text.Encodings.Web;
using System.Text.Json;

namespace TgDigest.Core;

/// <summary>
/// Прочитанные чаты в JSON-файле: один раз сходить в Telegram, потом сколько угодно раз гонять по ним промпт.
/// Файл содержит тексты переписок, поэтому только локально и вне репо.
/// </summary>
public static class ChatDump
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task SaveAsync(
        string path,
        IReadOnlyList<ChatHistory> chats,
        CancellationToken ct
    )
    {
        await using var file = File.Create(path);
        await JsonSerializer.SerializeAsync(file, chats, Json, ct);
    }

    public static async Task<IReadOnlyList<ChatHistory>> LoadAsync(
        string path,
        CancellationToken ct
    )
    {
        await using var file = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<ChatHistory>>(file, Json, ct) ?? [];
    }
}

public sealed class ReplayReader(string path) : ITelegramReader
{
    public Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct) =>
        ChatDump.LoadAsync(path, ct);
}

public sealed class DumpingReader(ITelegramReader inner, string path) : ITelegramReader
{
    public async Task<IReadOnlyList<ChatHistory>> ReadAsync(CancellationToken ct)
    {
        var chats = await inner.ReadAsync(ct);
        await ChatDump.SaveAsync(path, chats, ct);
        return chats;
    }
}
