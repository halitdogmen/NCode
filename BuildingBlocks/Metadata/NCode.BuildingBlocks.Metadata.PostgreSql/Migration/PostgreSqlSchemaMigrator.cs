using System.Security.Cryptography;
using System.Text;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.PostgreSql.Sql;
using Npgsql;

namespace NCode.Metadata.PostgreSql.Migration;

/// <summary>
/// PostgreSQL-backed <see cref="ISchemaMigrator"/>. Compares the IR against the live
/// database and applies additive changes (create table / add column), short-circuiting via
/// a content hash recorded in <c>__SchemaHistory</c>. Retries on transient errors.
/// </summary>
public sealed class PostgreSqlSchemaMigrator : ISchemaMigrator
{
    private const string HistoryTable = "__SchemaHistory";

    private readonly string _connectionString;

    /// <summary>Creates a migrator targeting <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public PostgreSqlSchemaMigrator(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    /// <inheritdoc />
    public async Task<MigrationResult> EnsureSchemaAsync(IrModel ir, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ir);

        const int maxRetries = 3;
        var delay = TimeSpan.FromMilliseconds(100);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await EnsureSchemaCoreAsync(ir, cancellationToken);
            }
            catch (PostgresException ex) when (attempt < maxRetries - 1 && IsTransientError(ex.SqlState))
            {
                await Task.Delay(delay, cancellationToken);
                delay *= 2;
            }
        }
    }

    async Task<MigrationResult> EnsureSchemaCoreAsync(IrModel ir, CancellationToken ct)
    {
        var newHash = ComputeHash(ir);
        var operations = new List<string>();

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        await EnsureHistoryTableAsync(conn, ct);

        if (await ReadLastHashAsync(conn, ct) == newHash)
            return new MigrationResult(Changed: false, OperationCount: 0, Hash: newHash);

        await using var tx = await conn.BeginTransactionAsync(ct);
        var ops = 0;
        foreach (var entity in ir.Entities.Values)
            ops += await DiffEntityAsync(conn, tx, entity, operations, ct);

        await WriteHashAsync(conn, tx, newHash, operations, ct);
        await tx.CommitAsync(ct);

        return new MigrationResult(Changed: true, OperationCount: ops, Hash: newHash, operations);
    }

    static async Task<int> DiffEntityAsync(NpgsqlConnection conn, NpgsqlTransaction tx, IrEntity entity, List<string> operations, CancellationToken ct)
    {
        if (!await TableExistsAsync(conn, tx, entity.Table, ct))
        {
            await ExecAsync(conn, tx, PostgreSqlSql.BuildCreateTable(entity), operations, ct);
            return 1;
        }

        var liveColumns = await ReadColumnNamesAsync(conn, tx, entity.Table, ct);
        var ops = 0;
        foreach (var f in entity.Fields)
        {
            if (string.Equals(f.Name, PostgreSqlSql.KeyColumn, StringComparison.OrdinalIgnoreCase))
                continue;
            if (liveColumns.Contains(f.Name))
                continue;

            await ExecAsync(conn, tx, PostgreSqlSql.BuildAddColumn(entity.Table, f), operations, ct);
            ops++;
        }
        return ops;
    }

    /// <summary>Computes a deterministic SHA-256 hash of the IR's structure for change detection.</summary>
    public static string ComputeHash(IrModel ir)
    {
        ArgumentNullException.ThrowIfNull(ir);

        var sb = new StringBuilder();
        foreach (var e in ir.Entities.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            sb.Append(e.Name).Append('|').Append(e.Table).Append('\n');
            foreach (var f in e.Fields.OrderBy(x => x.Name, StringComparer.Ordinal))
                sb.Append("  ")
                  .Append(f.Name).Append(':')
                  .Append(f.ClrType.FullName).Append('|')
                  .Append(f.Nullable ? '?' : '!').Append('|')
                  .Append(f.StorageType ?? "").Append('\n');
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// Returns <c>true</c> for PostgreSQL <c>SQLSTATE</c> codes worth retrying:
    /// 40001 (serialization failure), 40P01 (deadlock detected), 55P03 (lock not available).
    /// </summary>
    public static bool IsTransientError(string? sqlState) =>
        sqlState is "40001" or "40P01" or "55P03";

    // ─── helpers ────────────────────────────────────────────────────────────────

    static Task EnsureHistoryTableAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        var sql = $"CREATE TABLE IF NOT EXISTS {PostgreSqlSql.Quote(HistoryTable)} (" +
                  $"{PostgreSqlSql.IdentityKeyColumn()}, " +
                  $"{PostgreSqlSql.Quote("Hash")} text NOT NULL, " +
                  $"{PostgreSqlSql.Quote("AppliedAt")} text NOT NULL)";
        return ExecAsync(conn, null, sql, null, ct);
    }

    static async Task<string?> ReadLastHashAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {PostgreSqlSql.Quote("Hash")} FROM {PostgreSqlSql.Quote(HistoryTable)} ORDER BY {PostgreSqlSql.Quote("Id")} DESC LIMIT 1";
        return await cmd.ExecuteScalarAsync(ct) is { } v and not DBNull ? v.ToString() : null;
    }

    static Task WriteHashAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string hash, List<string> operations, CancellationToken ct)
    {
        var sql = $"INSERT INTO {PostgreSqlSql.Quote(HistoryTable)} ({PostgreSqlSql.Quote("Hash")}, {PostgreSqlSql.Quote("AppliedAt")}) VALUES (@h, @t)";
        return ExecAsync(conn, tx, sql, operations, ct, ("@h", hash), ("@t", DateTimeOffset.UtcNow.ToString("O")));
    }

    static async Task<bool> TableExistsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = PostgreSqlSql.TableExistsSql;
        cmd.Parameters.AddWithValue("@t", table);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    static async Task<HashSet<string>> ReadColumnNamesAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = PostgreSqlSql.ColumnNamesSql;
        cmd.Parameters.AddWithValue("@t", table);
        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
            set.Add(rdr.GetString(0));
        return set;
    }

    static async Task ExecAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, List<string>? operations, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.AddWithValue(p.Name, p.Value);
        await cmd.ExecuteNonQueryAsync(ct);
        operations?.Add(sql);
    }
}
