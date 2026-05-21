using Microsoft.Data.Sqlite;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using Semver;

namespace NCode.Metadata.Sqlite.Modules;

/// <summary>
/// SQLite-backed <see cref="IMetadataStore"/>. Stores module metadata in normalized,
/// <c>__Meta_</c>-prefixed tables that live in the same database as the dynamic entity
/// tables but are name-separated from them. Enum values are persisted by name and the
/// module version by its canonical SemVer string.
/// </summary>
public sealed class SqliteMetadataStore : IMetadataStore
{
    private const string Modules            = "__Meta_Modules";
    private const string ModuleVersions     = "__Meta_ModuleVersions";
    private const string Objects            = "__Meta_Objects";
    private const string Fields             = "__Meta_Fields";
    private const string Relations          = "__Meta_Relations";
    private const string ObjectExtensions   = "__Meta_ObjectExtensions";
    private const string ExtensionFields    = "__Meta_ExtensionFields";
    private const string ExtensionRelations = "__Meta_ExtensionRelations";

    private const string ObjectOwner    = "ObjectId";
    private const string ExtensionOwner = "ExtensionId";

    private readonly string _connectionString;

    /// <summary>Creates a store over the database at <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public SqliteMetadataStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    /// <inheritdoc />
    public async Task EnsureStoreSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        await ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{Modules}"" (
                ""Id""   INTEGER PRIMARY KEY AUTOINCREMENT,
                ""Name"" TEXT NOT NULL COLLATE NOCASE UNIQUE
            );", cancellationToken);

        await ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{ModuleVersions}"" (
                ""Id""          INTEGER PRIMARY KEY AUTOINCREMENT,
                ""ModuleId""    INTEGER NOT NULL REFERENCES ""{Modules}""(""Id""),
                ""Version""     TEXT NOT NULL,
                ""State""       TEXT NOT NULL,
                ""CreatedAt""   TEXT NOT NULL,
                ""PublishedAt"" TEXT NULL
            );", cancellationToken);

        // At most one draft per module, and no duplicate published versions per module.
        await ExecAsync(conn, null,
            $@"CREATE UNIQUE INDEX IF NOT EXISTS ""ux_{ModuleVersions}_draft"" ON ""{ModuleVersions}""(""ModuleId"") WHERE ""State"" = 'Draft';", cancellationToken);
        await ExecAsync(conn, null,
            $@"CREATE UNIQUE INDEX IF NOT EXISTS ""ux_{ModuleVersions}_pub"" ON ""{ModuleVersions}""(""ModuleId"", ""Version"") WHERE ""State"" = 'Published';", cancellationToken);

        await ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{Objects}"" (
                ""Id""              INTEGER PRIMARY KEY AUTOINCREMENT,
                ""ModuleVersionId"" INTEGER NOT NULL REFERENCES ""{ModuleVersions}""(""Id""),
                ""Key""             TEXT NOT NULL,
                ""TableName""       TEXT NOT NULL,
                ""Ordinal""         INTEGER NOT NULL
            );", cancellationToken);

        await CreateFieldTableAsync(conn, Fields, ObjectOwner, Objects, cancellationToken);
        await CreateRelationTableAsync(conn, Relations, ObjectOwner, Objects, cancellationToken);

        await ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{ObjectExtensions}"" (
                ""Id""              INTEGER PRIMARY KEY AUTOINCREMENT,
                ""ModuleVersionId"" INTEGER NOT NULL REFERENCES ""{ModuleVersions}""(""Id""),
                ""TargetModule""    TEXT NOT NULL,
                ""TargetObject""    TEXT NOT NULL,
                ""Ordinal""         INTEGER NOT NULL
            );", cancellationToken);

        await CreateFieldTableAsync(conn, ExtensionFields, ExtensionOwner, ObjectExtensions, cancellationToken);
        await CreateRelationTableAsync(conn, ExtensionRelations, ExtensionOwner, ObjectExtensions, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListModuleNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var names = new List<string>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"SELECT ""Name"" FROM ""{Modules}"" ORDER BY ""Name"";";
        await using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await rdr.ReadAsync(cancellationToken))
            names.Add(rdr.GetString(0));
        return names;
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetDraftAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var row = await GetVersionRowAsync(conn, moduleName, ModuleState.Draft, cancellationToken);
        return row is null ? null : await LoadModuleAsync(conn, row.Value.Id, moduleName, row.Value.Version, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SaveDraftAsync(ModuleMetadata draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, draft.Name, cancellationToken);
        await DeleteDraftGraphAsync(conn, tx, moduleId, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, draft, ModuleState.Draft, publishedAt: null, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetLatestPublishedAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var versions = await ReadPublishedVersionRowsAsync(conn, moduleName, cancellationToken);
        if (versions.Count == 0)
            return null;

        var latest = versions.MaxBy(v => v.Version, SemVersion.PrecedenceComparer)!;
        return await LoadModuleAsync(conn, latest.Id, moduleName, latest.Version.ToString(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PublishedModuleInfo>> ListPublishedAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var versions = await ReadPublishedVersionRowsAsync(conn, moduleName, cancellationToken);
        return versions
            .OrderByDescending(v => v.Version, SemVersion.PrecedenceComparer)
            .Select(v => new PublishedModuleInfo(moduleName, v.Version, v.PublishedAt!.Value))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetPublishedAsync(string moduleName, SemVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(version);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var versions = await ReadPublishedVersionRowsAsync(conn, moduleName, cancellationToken);
        var match = versions.FirstOrDefault(v => SemVersion.PrecedenceComparer.Compare(v.Version, version) == 0);
        return match is null ? null : await LoadModuleAsync(conn, match.Id, moduleName, match.Version.ToString(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddPublishedAsync(ModuleMetadata published, DateTimeOffset publishedAt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(published);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, published.Name, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, published, ModuleState.Published, publishedAt, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    // ─── schema helpers ────────────────────────────────────────────────────────

    // Field and extension-field tables are identical apart from the owner FK column.
    static Task CreateFieldTableAsync(SqliteConnection conn, string table, string ownerColumn, string ownerTable, CancellationToken ct) =>
        ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{table}"" (
                ""Id""           INTEGER PRIMARY KEY AUTOINCREMENT,
                ""{ownerColumn}"" INTEGER NOT NULL REFERENCES ""{ownerTable}""(""Id""),
                ""Name""         TEXT NOT NULL,
                ""Type""         TEXT NOT NULL,
                ""Nullable""     INTEGER NOT NULL,
                ""IsFilterable"" INTEGER NOT NULL,
                ""IsSortable""   INTEGER NOT NULL,
                ""StorageType""  TEXT NULL,
                ""Ordinal""      INTEGER NOT NULL
            );", ct);

    static Task CreateRelationTableAsync(SqliteConnection conn, string table, string ownerColumn, string ownerTable, CancellationToken ct) =>
        ExecAsync(conn, null,
            $@"CREATE TABLE IF NOT EXISTS ""{table}"" (
                ""Id""           INTEGER PRIMARY KEY AUTOINCREMENT,
                ""{ownerColumn}"" INTEGER NOT NULL REFERENCES ""{ownerTable}""(""Id""),
                ""FromEntity""   TEXT NOT NULL,
                ""ToEntity""     TEXT NOT NULL,
                ""Kind""         TEXT NOT NULL,
                ""ForeignKey""   TEXT NOT NULL,
                ""Ordinal""      INTEGER NOT NULL
            );", ct);

    // ─── write helpers ──────────────────────────────────────────────────────

    static async Task<long> GetOrCreateModuleIdAsync(SqliteConnection conn, SqliteTransaction tx, string name, CancellationToken ct)
    {
        var existing = await ExecScalarAsync(conn, tx,
            $@"SELECT ""Id"" FROM ""{Modules}"" WHERE ""Name"" = $name;", ct, ("$name", name));
        if (existing is long id)
            return id;

        await ExecAsync(conn, tx, $@"INSERT INTO ""{Modules}"" (""Name"") VALUES ($name);", ct, ("$name", name));
        return (long)(await ExecScalarAsync(conn, tx, "SELECT last_insert_rowid();", ct))!;
    }

    static async Task DeleteDraftGraphAsync(SqliteConnection conn, SqliteTransaction tx, long moduleId, CancellationToken ct)
    {
        const string draft = nameof(ModuleState.Draft);

        // Extension children → extensions.
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{ExtensionRelations}"" WHERE ""{ExtensionOwner}"" IN (
                 SELECT e.""Id"" FROM ""{ObjectExtensions}"" e JOIN ""{ModuleVersions}"" v ON e.""ModuleVersionId"" = v.""Id""
                 WHERE v.""ModuleId"" = $m AND v.""State"" = '{draft}');", ct, ("$m", moduleId));
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{ExtensionFields}"" WHERE ""{ExtensionOwner}"" IN (
                 SELECT e.""Id"" FROM ""{ObjectExtensions}"" e JOIN ""{ModuleVersions}"" v ON e.""ModuleVersionId"" = v.""Id""
                 WHERE v.""ModuleId"" = $m AND v.""State"" = '{draft}');", ct, ("$m", moduleId));
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{ObjectExtensions}"" WHERE ""ModuleVersionId"" IN (
                 SELECT ""Id"" FROM ""{ModuleVersions}"" WHERE ""ModuleId"" = $m AND ""State"" = '{draft}');", ct, ("$m", moduleId));

        // Object children → objects.
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{Relations}"" WHERE ""{ObjectOwner}"" IN (
                 SELECT o.""Id"" FROM ""{Objects}"" o JOIN ""{ModuleVersions}"" v ON o.""ModuleVersionId"" = v.""Id""
                 WHERE v.""ModuleId"" = $m AND v.""State"" = '{draft}');", ct, ("$m", moduleId));
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{Fields}"" WHERE ""{ObjectOwner}"" IN (
                 SELECT o.""Id"" FROM ""{Objects}"" o JOIN ""{ModuleVersions}"" v ON o.""ModuleVersionId"" = v.""Id""
                 WHERE v.""ModuleId"" = $m AND v.""State"" = '{draft}');", ct, ("$m", moduleId));
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{Objects}"" WHERE ""ModuleVersionId"" IN (
                 SELECT ""Id"" FROM ""{ModuleVersions}"" WHERE ""ModuleId"" = $m AND ""State"" = '{draft}');", ct, ("$m", moduleId));

        // Finally the draft version row.
        await ExecAsync(conn, tx,
            $@"DELETE FROM ""{ModuleVersions}"" WHERE ""ModuleId"" = $m AND ""State"" = '{draft}';", ct, ("$m", moduleId));
    }

    static async Task InsertVersionGraphAsync(
        SqliteConnection conn, SqliteTransaction tx, long moduleId,
        ModuleMetadata module, ModuleState state, DateTimeOffset? publishedAt, CancellationToken ct)
    {
        await ExecAsync(conn, tx,
            $@"INSERT INTO ""{ModuleVersions}"" (""ModuleId"", ""Version"", ""State"", ""CreatedAt"", ""PublishedAt"")
               VALUES ($m, $v, $s, $c, $p);", ct,
            ("$m", moduleId),
            ("$v", module.Version.ToString()),
            ("$s", state.ToString()),
            ("$c", DateTimeOffset.UtcNow.ToString("O")),
            ("$p", publishedAt?.ToString("O")));
        var versionId = (long)(await ExecScalarAsync(conn, tx, "SELECT last_insert_rowid();", ct))!;

        var objectOrdinal = 0;
        foreach (var obj in module.Objects)
        {
            await ExecAsync(conn, tx,
                $@"INSERT INTO ""{Objects}"" (""ModuleVersionId"", ""Key"", ""TableName"", ""Ordinal"")
                   VALUES ($v, $k, $t, $o);", ct,
                ("$v", versionId), ("$k", obj.Key), ("$t", obj.Table), ("$o", objectOrdinal++));
            var objectId = (long)(await ExecScalarAsync(conn, tx, "SELECT last_insert_rowid();", ct))!;

            await InsertFieldsAsync(conn, tx, Fields, ObjectOwner, objectId, obj.Fields, ct);
            await InsertRelationsAsync(conn, tx, Relations, ObjectOwner, objectId, obj.Relations, ct);
        }

        var extensionOrdinal = 0;
        foreach (var ext in module.Extensions)
        {
            await ExecAsync(conn, tx,
                $@"INSERT INTO ""{ObjectExtensions}"" (""ModuleVersionId"", ""TargetModule"", ""TargetObject"", ""Ordinal"")
                   VALUES ($v, $tm, $to, $o);", ct,
                ("$v", versionId), ("$tm", ext.TargetModule), ("$to", ext.TargetObject), ("$o", extensionOrdinal++));
            var extensionId = (long)(await ExecScalarAsync(conn, tx, "SELECT last_insert_rowid();", ct))!;

            await InsertFieldsAsync(conn, tx, ExtensionFields, ExtensionOwner, extensionId, ext.Fields, ct);
            await InsertRelationsAsync(conn, tx, ExtensionRelations, ExtensionOwner, extensionId, ext.Relations, ct);
        }
    }

    static async Task InsertFieldsAsync(SqliteConnection conn, SqliteTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<FieldMetadata> fields, CancellationToken ct)
    {
        var ordinal = 0;
        foreach (var f in fields)
        {
            await ExecAsync(conn, tx,
                $@"INSERT INTO ""{table}"" (""{ownerColumn}"", ""Name"", ""Type"", ""Nullable"", ""IsFilterable"", ""IsSortable"", ""StorageType"", ""Ordinal"")
                   VALUES ($owner, $n, $ty, $nu, $fi, $so, $st, $or);", ct,
                ("$owner", ownerId), ("$n", f.Name), ("$ty", f.Type.ToString()),
                ("$nu", f.Nullable), ("$fi", f.IsFilterable), ("$so", f.IsSortable),
                ("$st", f.StorageType), ("$or", ordinal++));
        }
    }

    static async Task InsertRelationsAsync(SqliteConnection conn, SqliteTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<RelationMetadata> relations, CancellationToken ct)
    {
        var ordinal = 0;
        foreach (var r in relations)
        {
            await ExecAsync(conn, tx,
                $@"INSERT INTO ""{table}"" (""{ownerColumn}"", ""FromEntity"", ""ToEntity"", ""Kind"", ""ForeignKey"", ""Ordinal"")
                   VALUES ($owner, $fe, $te, $ki, $fk, $or);", ct,
                ("$owner", ownerId), ("$fe", r.FromEntity), ("$te", r.ToEntity),
                ("$ki", r.Kind.ToString()), ("$fk", r.ForeignKey), ("$or", ordinal++));
        }
    }

    // ─── read helpers ──────────────────────────────────────────────────────

    static async Task<(long Id, string Version)?> GetVersionRowAsync(SqliteConnection conn, string moduleName, ModuleState state, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $@"SELECT v.""Id"", v.""Version"" FROM ""{ModuleVersions}"" v
               JOIN ""{Modules}"" m ON v.""ModuleId"" = m.""Id""
               WHERE m.""Name"" = $n AND v.""State"" = $s LIMIT 1;";
        cmd.Parameters.AddWithValue("$n", moduleName);
        cmd.Parameters.AddWithValue("$s", state.ToString());

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        if (!await rdr.ReadAsync(ct))
            return null;
        return (rdr.GetInt64(0), rdr.GetString(1));
    }

    sealed record PublishedRow(long Id, SemVersion Version, DateTimeOffset? PublishedAt);

    static async Task<List<PublishedRow>> ReadPublishedVersionRowsAsync(SqliteConnection conn, string moduleName, CancellationToken ct)
    {
        var rows = new List<PublishedRow>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $@"SELECT v.""Id"", v.""Version"", v.""PublishedAt"" FROM ""{ModuleVersions}"" v
               JOIN ""{Modules}"" m ON v.""ModuleId"" = m.""Id""
               WHERE m.""Name"" = $n AND v.""State"" = 'Published';";
        cmd.Parameters.AddWithValue("$n", moduleName);

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
        {
            var version = SemVersion.Parse(rdr.GetString(1), SemVersionStyles.Strict);
            DateTimeOffset? publishedAt = rdr.IsDBNull(2) ? null : DateTimeOffset.Parse(rdr.GetString(2));
            rows.Add(new PublishedRow(rdr.GetInt64(0), version, publishedAt));
        }
        return rows;
    }

    static async Task<ModuleMetadata> LoadModuleAsync(SqliteConnection conn, long versionId, string moduleName, string versionString, CancellationToken ct)
    {
        var objects = await LoadObjectsAsync(conn, versionId, ct);
        var extensions = await LoadExtensionsAsync(conn, versionId, ct);
        var version = SemVersion.Parse(versionString, SemVersionStyles.Strict);
        return new ModuleMetadata(moduleName, version, objects, extensions);
    }

    static async Task<List<ObjectMetadata>> LoadObjectsAsync(SqliteConnection conn, long versionId, CancellationToken ct)
    {
        var objectRows = new List<(long Id, string Key, string Table)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $@"SELECT ""Id"", ""Key"", ""TableName"" FROM ""{Objects}"" WHERE ""ModuleVersionId"" = $v ORDER BY ""Ordinal"";";
            cmd.Parameters.AddWithValue("$v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                objectRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var objects = new List<ObjectMetadata>(objectRows.Count);
        foreach (var (id, key, table) in objectRows)
        {
            var fields = await LoadFieldsAsync(conn, Fields, ObjectOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, Relations, ObjectOwner, id, ct);
            objects.Add(new ObjectMetadata(key, table, fields, relations));
        }
        return objects;
    }

    static async Task<List<ObjectExtensionMetadata>> LoadExtensionsAsync(SqliteConnection conn, long versionId, CancellationToken ct)
    {
        var extensionRows = new List<(long Id, string TargetModule, string TargetObject)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $@"SELECT ""Id"", ""TargetModule"", ""TargetObject"" FROM ""{ObjectExtensions}"" WHERE ""ModuleVersionId"" = $v ORDER BY ""Ordinal"";";
            cmd.Parameters.AddWithValue("$v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                extensionRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var extensions = new List<ObjectExtensionMetadata>(extensionRows.Count);
        foreach (var (id, targetModule, targetObject) in extensionRows)
        {
            var fields = await LoadFieldsAsync(conn, ExtensionFields, ExtensionOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, ExtensionRelations, ExtensionOwner, id, ct);
            extensions.Add(new ObjectExtensionMetadata(targetModule, targetObject, fields, relations));
        }
        return extensions;
    }

    static async Task<List<FieldMetadata>> LoadFieldsAsync(SqliteConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
    {
        var list = new List<FieldMetadata>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $@"SELECT ""Name"", ""Type"", ""Nullable"", ""IsFilterable"", ""IsSortable"", ""StorageType""
               FROM ""{table}"" WHERE ""{ownerColumn}"" = $o ORDER BY ""Ordinal"";";
        cmd.Parameters.AddWithValue("$o", ownerId);

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
        {
            list.Add(new FieldMetadata(
                name: rdr.GetString(0),
                type: Enum.Parse<FieldType>(rdr.GetString(1)),
                nullable: rdr.GetBoolean(2),
                isFilterable: rdr.GetBoolean(3),
                isSortable: rdr.GetBoolean(4),
                storageType: rdr.IsDBNull(5) ? null : rdr.GetString(5)));
        }
        return list;
    }

    static async Task<List<RelationMetadata>> LoadRelationsAsync(SqliteConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
    {
        var list = new List<RelationMetadata>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $@"SELECT ""FromEntity"", ""ToEntity"", ""Kind"", ""ForeignKey""
               FROM ""{table}"" WHERE ""{ownerColumn}"" = $o ORDER BY ""Ordinal"";";
        cmd.Parameters.AddWithValue("$o", ownerId);

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
        {
            list.Add(new RelationMetadata(
                fromEntity: rdr.GetString(0),
                toEntity: rdr.GetString(1),
                kind: Enum.Parse<RelationKind>(rdr.GetString(2)),
                foreignKey: rdr.GetString(3)));
        }
        return list;
    }

    // ─── ADO.NET helpers ──────────────────────────────────────────────────────

    static async Task ExecAsync(SqliteConnection conn, SqliteTransaction? tx, string sql, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    static async Task<object?> ExecScalarAsync(SqliteConnection conn, SqliteTransaction? tx, string sql, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value ?? DBNull.Value);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is DBNull ? null : result;
    }
}
