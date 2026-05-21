using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Migration;

namespace NCode.Metadata.Sqlite.Migration;

/// <summary>
/// Brings a SQLite database in line with the IR model at startup. It compares what the
/// compiler wants (the IR) against what the database currently has and applies the
/// difference.
/// <para>The algorithm is:</para>
/// <list type="number">
/// <item>Compute a deterministic content hash of the IR.</item>
/// <item>Read the most recent hash from the <c>__SchemaHistory</c> table.</item>
/// <item>If the hashes match, return immediately — this is the common startup path.</item>
/// <item>Otherwise diff each live table against the IR, emit <c>CREATE</c>/<c>ALTER</c>
/// statements inside a transaction, and record the new hash.</item>
/// </list>
/// <para>This is a deliberately minimal implementation: it adds tables and columns but
/// does not drop or alter existing ones, and targets SQLite only.</para>
/// </summary>
public static class SchemaMigrator
{
    private const string HistoryTable    = "__SchemaHistory";
    private const string HashColumn     = "Hash";
    private const string AppliedAtColumn = "AppliedAt";
    private const string KeyColumn       = "Id";

    /// <summary>
    /// Ensures the database schema matches <paramref name="ir"/>. Uses the content hash
    /// to short-circuit when nothing has changed, so it is cheap to call on every startup.
    /// </summary>
    /// <param name="ir">The model the schema should conform to.</param>
    /// <param name="connectionString">SQLite connection string.</param>
    /// <returns>A <see cref="MigrationResult"/> describing what (if anything) was applied.</returns>
    public static MigrationResult EnsureSchema(IrModel ir, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(ir);
        ArgumentNullException.ThrowIfNull(connectionString);

        var newHash = ComputeHash(ir);
        var operations = new List<string>();

        using var conn = new SqliteConnection(connectionString);
        conn.OpenWithRetry();

        EnsureHistoryTable(conn);

        var currentHash = ReadLastHash(conn);

        // Fast path: the schema already matches the IR, so there is nothing to do.
        if (currentHash == newHash)
            return new MigrationResult(Changed: false, OperationCount: 0, Hash: newHash);

        // All DDL is applied in a single transaction so a failure leaves the schema
        // (and the recorded hash) untouched.
        using var tx = conn.BeginTransaction();
        var ops = 0;

        foreach (var entity in ir.Entities.Values)
            ops += DiffEntity(conn, tx, entity, operations);

        WriteHash(conn, tx, newHash, operations);
        tx.Commit();

        return new MigrationResult(Changed: true, OperationCount: ops, Hash: newHash, operations);
    }

    /// <summary>
    /// Async wrapper around <see cref="EnsureSchema"/> that retries on transient SQLite
    /// errors (busy/locked) with exponential backoff.
    /// </summary>
    public static async Task<MigrationResult> EnsureSchemaAsync(
        IrModel ir,
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        const int maxRetries = 3;
        var delay = TimeSpan.FromMilliseconds(100);

        for (int i = 0; i < maxRetries; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return EnsureSchema(ir, connectionString);
            }
            catch (SqliteException ex) when (i < maxRetries - 1 && IsTransientError(ex))
            {
                await Task.Delay(delay, cancellationToken);
                delay *= 2;
            }
        }

        return EnsureSchema(ir, connectionString);
    }

    // ─── entity diff ─────────────────────────────────────────────────────────

    // Reconciles a single entity: creates the table when missing, otherwise adds any
    // columns that exist in the IR but not yet in the live table. Returns the number of
    // statements executed.
    static int DiffEntity(
        SqliteConnection conn,
        SqliteTransaction tx,
        IrEntity entity,
        List<string> operations)
    {
        var tableName = entity.Table;
        var ops = 0;

        var tableExists = TableExists(conn, tx, tableName);

        if (!tableExists)
        {
            var sql = BuildCreateTable(entity, tableName);
            Exec(conn, tx, sql, operations);
            ops++;
            return ops;
        }

        var liveColumns = ReadColumnNames(conn, tx, tableName);

        foreach (var f in entity.Fields)
        {
            // The key column is created with the table; SQLite cannot ALTER it in later.
            if (string.Equals(f.Name, KeyColumn, StringComparison.OrdinalIgnoreCase))
                continue;

            // Column already present — nothing to add.
            if (liveColumns.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
                continue;

            var sql = $"ALTER TABLE {Q(tableName)} ADD COLUMN {BuildColumnDef(f)}";
            Exec(conn, tx, sql, operations);
            ops++;
        }

        return ops;
    }

    // ─── SQL builders ─────────────────────────────────────────────────────────

    // Builds the CREATE TABLE statement, ensuring exactly one "Id" INTEGER primary key:
    // it reuses an "Id" field from the metadata if present, otherwise synthesizes one.
    static string BuildCreateTable(IrEntity e, string tableName)
    {
        var columns = new List<string>();
        var hasId = false;

        foreach (var f in e.Fields)
        {
            if (string.Equals(f.Name, KeyColumn, StringComparison.OrdinalIgnoreCase))
            {
                hasId = true;
                columns.Insert(0, $"{Q(f.Name)} INTEGER PRIMARY KEY AUTOINCREMENT");
            }
            else
            {
                columns.Add(BuildColumnDef(f));
            }
        }

        if (!hasId)
            columns.Insert(0, $"{Q(KeyColumn)} INTEGER PRIMARY KEY AUTOINCREMENT");

        return $"CREATE TABLE {Q(tableName)} ({string.Join(", ", columns)})";
    }

    // Renders a single column definition: "<name> <sqlType> NULL|NOT NULL".
    static string BuildColumnDef(IrField f)
    {
        var sqlType    = f.StorageType ?? MapSqliteType(f.ClrType);
        var nullClause = f.Nullable ? " NULL" : " NOT NULL";
        return $"{Q(f.Name)} {sqlType}{nullClause}";
    }

    // Maps a CLR type to a SQLite storage class (used when no explicit StorageType is set).
    static string MapSqliteType(Type t)
    {
        var underlying = Nullable.GetUnderlyingType(t) ?? t;
        return underlying switch
        {
            var x when x == typeof(int) || x == typeof(long) || x == typeof(bool) => "INTEGER",
            var x when x == typeof(decimal) || x == typeof(double) || x == typeof(float) => "NUMERIC",
            _ => "TEXT"
        };
    }

    // Quotes a SQL identifier and escapes embedded double quotes, guarding against
    // identifiers that contain reserved words or special characters.
    static string Q(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

    // ─── IR content hash ──────────────────────────────────────────────────────

    /// <summary>
    /// Computes a deterministic SHA-256 hash of the structural parts of the IR (entity
    /// name/table, and each field's name, CLR type, nullability, and storage type).
    /// Entities and fields are ordered first so the hash is stable regardless of
    /// declaration order, making it a reliable "has the schema changed?" signal.
    /// </summary>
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

    // ─── history table ──────────────────────────────────────────────────────

    // Creates the hash-history table if it does not already exist.
    static void EnsureHistoryTable(SqliteConnection conn)
    {
        Exec(conn, null,
            $"CREATE TABLE IF NOT EXISTS {Q(HistoryTable)} ({Q(HashColumn)} TEXT NOT NULL, {Q(AppliedAtColumn)} TEXT NOT NULL)");
    }

    // Returns the most recently written hash, or null when the history is empty.
    static string? ReadLastHash(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Q(HashColumn)} FROM {Q(HistoryTable)} ORDER BY rowid DESC LIMIT 1";
        return cmd.ExecuteScalar() is { } v and not DBNull ? v.ToString() : null;
    }

    // Appends the new hash and a UTC timestamp to the history table.
    static void WriteHash(SqliteConnection conn, SqliteTransaction tx, string hash, List<string> operations)
    {
        var appliedAt = DateTime.UtcNow.ToString("O");
        Exec(conn, tx,
            $"INSERT INTO {Q(HistoryTable)} ({Q(HashColumn)}, {Q(AppliedAtColumn)}) VALUES (@h, @t)",
            operations,
            ("@h", hash), ("@t", appliedAt));
    }

    // ─── helpers ──────────────────────────────────────────────────────────────

    static bool TableExists(SqliteConnection conn, SqliteTransaction tx, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name = @t";
        cmd.Parameters.AddWithValue("@t", tableName);
        return cmd.ExecuteScalar() is not null;
    }

    static HashSet<string> ReadColumnNames(SqliteConnection conn, SqliteTransaction tx, string table)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info({Q(table)})";
        using var rdr = cmd.ExecuteReader();
        while (rdr.Read()) set.Add(rdr.GetString(1));
        return set;
    }

    // Executes a statement and records its SQL in the operations log.
    static void Exec(SqliteConnection conn, SqliteTransaction? tx, string sql,
        List<string> operations, params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.AddWithValue(p.Name, p.Value);
        cmd.ExecuteNonQuery();
        operations.Add(sql);
    }

    // Executes a statement without logging it (used for bootstrap DDL like the history table).
    static void Exec(SqliteConnection conn, SqliteTransaction? tx, string sql,
        params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters) cmd.Parameters.AddWithValue(p.Name, p.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Returns <c>true</c> for SQLite errors that are worth retrying — namely
    /// <c>SQLITE_BUSY</c> (5) and <c>SQLITE_LOCKED</c> (6), which arise from transient
    /// contention rather than a real schema problem.
    /// </summary>
    public static bool IsTransientError(SqliteException ex) =>
        ex.SqliteErrorCode == 5 || // SQLITE_BUSY
        ex.SqliteErrorCode == 6;    // SQLITE_LOCKED
}
