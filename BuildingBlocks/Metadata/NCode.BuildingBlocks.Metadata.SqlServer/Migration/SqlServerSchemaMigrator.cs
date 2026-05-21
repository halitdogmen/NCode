using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.SqlServer.Sql;

namespace NCode.Metadata.SqlServer.Migration;

/// <summary>
/// SQL Server-backed <see cref="ISchemaMigrator"/>. Compares the IR against the live
/// database and applies additive changes (create table / add column), short-circuiting via
/// a content hash recorded in <c>__SchemaHistory</c>. Retries on transient SQL errors.
/// </summary>
public sealed class SqlServerSchemaMigrator : ISchemaMigrator
{
    private const string HistoryTable = "__SchemaHistory";

    private readonly string _connectionString;

    /// <summary>Creates a migrator targeting <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public SqlServerSchemaMigrator(string connectionString)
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
            catch (SqlException ex) when (attempt < maxRetries - 1 && IsTransientError(ex.Number))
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

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);

        await EnsureHistoryTableAsync(conn, ct);

        if (await ReadLastHashAsync(conn, ct) == newHash)
            return new MigrationResult(Changed: false, OperationCount: 0, Hash: newHash);

        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        var ops = 0;
        foreach (var entity in ir.Entities.Values)
            ops += await DiffEntityAsync(conn, tx, entity, operations, ct);

        await WriteHashAsync(conn, tx, newHash, operations, ct);
        await tx.CommitAsync(ct);

        return new MigrationResult(Changed: true, OperationCount: ops, Hash: newHash, operations);
    }

    static async Task<int> DiffEntityAsync(SqlConnection conn, SqlTransaction tx, IrEntity entity, List<string> operations, CancellationToken ct)
    {
        if (!await TableExistsAsync(conn, tx, entity.Table, ct))
        {
            await ExecAsync(conn, tx, SqlServerSql.BuildCreateTable(entity), operations, ct);
            return 1;
        }

        var liveColumns = await ReadColumnNamesAsync(conn, tx, entity.Table, ct);
        var ops = 0;
        foreach (var f in entity.Fields)
        {
            if (string.Equals(f.Name, SqlServerSql.KeyColumn, StringComparison.OrdinalIgnoreCase))
                continue;
            if (liveColumns.Contains(f.Name))
                continue;

            await ExecAsync(conn, tx, SqlServerSql.BuildAddColumn(entity.Table, f), operations, ct);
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
    /// Returns <c>true</c> for SQL Server error numbers worth retrying: 1205 (deadlock
    /// victim), 1222 (lock request timeout), and -2 (command timeout).
    /// </summary>
    public static bool IsTransientError(int number) =>
        number is 1205 or 1222 or -2;

    // ─── helpers ────────────────────────────────────────────────────────────────

    static async Task EnsureHistoryTableAsync(SqlConnection conn, CancellationToken ct)
    {
        var sql = $"IF OBJECT_ID(N'{HistoryTable}', N'U') IS NULL BEGIN " +
                  $"CREATE TABLE {SqlServerSql.Quote(HistoryTable)} (" +
                  $"{SqlServerSql.Quote("Id")} BIGINT IDENTITY(1,1) PRIMARY KEY, " +
                  $"{SqlServerSql.Quote("Hash")} NVARCHAR(64) NOT NULL, " +
                  $"{SqlServerSql.Quote("AppliedAt")} NVARCHAR(40) NOT NULL) END";
        await ExecAsync(conn, null, sql, null, ct);
    }

    static async Task<string?> ReadLastHashAsync(SqlConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT TOP 1 {SqlServerSql.Quote("Hash")} FROM {SqlServerSql.Quote(HistoryTable)} ORDER BY {SqlServerSql.Quote("Id")} DESC";
        return await cmd.ExecuteScalarAsync(ct) is { } v and not DBNull ? v.ToString() : null;
    }

    static Task WriteHashAsync(SqlConnection conn, SqlTransaction tx, string hash, List<string> operations, CancellationToken ct)
    {
        var sql = $"INSERT INTO {SqlServerSql.Quote(HistoryTable)} ({SqlServerSql.Quote("Hash")}, {SqlServerSql.Quote("AppliedAt")}) VALUES (@h, @t)";
        return ExecAsync(conn, tx, sql, operations, ct, ("@h", hash), ("@t", DateTimeOffset.UtcNow.ToString("O")));
    }

    static async Task<bool> TableExistsAsync(SqlConnection conn, SqlTransaction tx, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = SqlServerSql.TableExistsSql;
        cmd.Parameters.AddWithValue("@t", table);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    static async Task<HashSet<string>> ReadColumnNamesAsync(SqlConnection conn, SqlTransaction tx, string table, CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = SqlServerSql.ColumnNamesSql;
        cmd.Parameters.AddWithValue("@t", table);
        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
            set.Add(rdr.GetString(0));
        return set;
    }

    static async Task ExecAsync(SqlConnection conn, SqlTransaction? tx, string sql, List<string>? operations, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.AddWithValue(p.Name, p.Value);
        await cmd.ExecuteNonQueryAsync(ct);
        operations?.Add(sql);
    }
}
