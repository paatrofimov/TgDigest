using System.Text.Json;
using Npgsql;
using TgDigest.Core;

namespace TgDigest.Storage;

/// <summary>
/// Наборы отметок храним 14 дней: кнопка под сводкой старше этого уже не сработает.
/// Названий и текстов здесь нет – только id чатов и сообщений.
/// </summary>
public sealed class PostgresReadMarkStore(NpgsqlDataSource dataSource) : IReadMarkStore
{
    private bool tableEnsured;

    public async Task<long> SaveAsync(IReadOnlyList<ReadMark> marks, CancellationToken ct)
    {
        await EnsureTableAsync(ct);
        await using (
            var cleanup = dataSource.CreateCommand(
                "delete from tg_read_marks where created_at < now() - interval '14 days'"
            )
        )
            await cleanup.ExecuteNonQueryAsync(ct);

        await using var cmd = dataSource.CreateCommand(
            "insert into tg_read_marks (marks, created_at) values ($1::jsonb, now()) returning id"
        );
        cmd.Parameters.Add(
            new NpgsqlParameter<string> { TypedValue = JsonSerializer.Serialize(marks) }
        );
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<ReadMark>?> LoadAsync(long id, CancellationToken ct)
    {
        await EnsureTableAsync(ct);
        await using var cmd = dataSource.CreateCommand(
            "select marks::text from tg_read_marks where id = $1"
        );
        cmd.Parameters.Add(new NpgsqlParameter<long> { TypedValue = id });
        return await cmd.ExecuteScalarAsync(ct) is string json
            ? JsonSerializer.Deserialize<List<ReadMark>>(json)
            : null;
    }

    private async Task EnsureTableAsync(CancellationToken ct)
    {
        if (tableEnsured)
            return;
        await using var cmd = dataSource.CreateCommand(
            "create table if not exists tg_read_marks (id bigint generated always as identity primary key, marks jsonb not null, created_at timestamptz not null)"
        );
        await cmd.ExecuteNonQueryAsync(ct);
        tableEnsured = true;
    }
}
