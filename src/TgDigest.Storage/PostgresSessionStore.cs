using Npgsql;
using TgDigest.Core;

namespace TgDigest.Storage;

/// <summary>Одна строка с id = 1: пользователь один. Таблица создается при первом обращении.</summary>
public sealed class PostgresSessionStore(NpgsqlDataSource dataSource) : ISessionStore
{
    private const int SessionId = 1;
    private bool tableEnsured;

    public async Task<byte[]?> LoadAsync(CancellationToken ct)
    {
        await EnsureTableAsync(ct);
        await using var cmd = dataSource.CreateCommand("select data from tg_session where id = $1");
        cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = SessionId });
        return await cmd.ExecuteScalarAsync(ct) as byte[];
    }

    public async Task SaveAsync(byte[] data, CancellationToken ct)
    {
        await EnsureTableAsync(ct);
        await using var cmd = dataSource.CreateCommand(
            """
            insert into tg_session (id, data, updated_at) values ($1, $2, now())
            on conflict (id) do update set data = excluded.data, updated_at = excluded.updated_at
            """
        );
        cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = SessionId });
        cmd.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = data });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task EnsureTableAsync(CancellationToken ct)
    {
        if (tableEnsured)
            return;
        await using var cmd = dataSource.CreateCommand(
            "create table if not exists tg_session (id int primary key, data bytea not null, updated_at timestamptz not null)"
        );
        await cmd.ExecuteNonQueryAsync(ct);
        tableEnsured = true;
    }
}
