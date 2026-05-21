using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.PostgreSql.Sql;
using Npgsql;
using Semver;

namespace NCode.Metadata.PostgreSql.Modules;

/// <summary>
/// PostgreSQL-backed <see cref="IMetadataStore"/>. Stores module metadata in normalized,
/// <c>__Meta_</c>-prefixed tables (DDL from <see cref="PostgreSqlSql"/>), separate by name
/// from the dynamic entity tables. Enum values are persisted by name and the module version
/// by its canonical SemVer string. New ids are obtained via <c>INSERT … RETURNING</c>.
/// </summary>
public sealed class PostgreSqlMetadataStore : IMetadataStore
{
    private readonly string _connectionString;

    /// <summary>Creates a store over <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public PostgreSqlMetadataStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    static string Q(string identifier) => PostgreSqlSql.Quote(identifier);

    /// <inheritdoc />
    public async Task EnsureStoreSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        foreach (var statement in PostgreSqlSql.StoreSchemaStatements())
            await ExecAsync(conn, null, statement, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListModuleNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var names = new List<string>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Q("Name")} FROM {Q(PostgreSqlSql.Modules)} ORDER BY {Q("Name")}";
        await using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await rdr.ReadAsync(cancellationToken))
            names.Add(rdr.GetString(0));
        return names;
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetDraftAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var row = await GetVersionRowAsync(conn, moduleName, ModuleState.Draft, cancellationToken);
        return row is null ? null : await LoadModuleAsync(conn, row.Value.Id, moduleName, row.Value.Version, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SaveDraftAsync(ModuleMetadata draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, draft.Name, cancellationToken);
        await DeleteDraftGraphAsync(conn, tx, moduleId, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, draft, ModuleState.Draft, publishedAt: null, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetLatestPublishedAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new NpgsqlConnection(_connectionString);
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

        await using var conn = new NpgsqlConnection(_connectionString);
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

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var versions = await ReadPublishedVersionRowsAsync(conn, moduleName, cancellationToken);
        var match = versions.FirstOrDefault(v => SemVersion.PrecedenceComparer.Compare(v.Version, version) == 0);
        return match is null ? null : await LoadModuleAsync(conn, match.Id, moduleName, match.Version.ToString(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddPublishedAsync(ModuleMetadata published, DateTimeOffset publishedAt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(published);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, published.Name, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, published, ModuleState.Published, publishedAt, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    // ─── write helpers ──────────────────────────────────────────────────────

    static async Task<long> GetOrCreateModuleIdAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string name, CancellationToken ct)
    {
        var existing = await ExecScalarAsync(conn, tx, $"SELECT {Q("Id")} FROM {Q(PostgreSqlSql.Modules)} WHERE {Q("Name")} = @name", ct, ("@name", name));
        if (existing is long id)
            return id;

        return (long)(await ExecScalarAsync(conn, tx, $"INSERT INTO {Q(PostgreSqlSql.Modules)} ({Q("Name")}) VALUES (@name) RETURNING {Q("Id")}", ct, ("@name", name)))!;
    }

    static async Task DeleteDraftGraphAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long moduleId, CancellationToken ct)
    {
        const string draft = nameof(ModuleState.Draft);
        string Versions(string state) => $"SELECT {Q("Id")} FROM {Q(PostgreSqlSql.ModuleVersions)} WHERE {Q("ModuleId")} = @m AND {Q("State")} = '{state}'";
        string OwnerIds(string ownerTable, string state) =>
            $"SELECT o.{Q("Id")} FROM {Q(ownerTable)} o JOIN {Q(PostgreSqlSql.ModuleVersions)} v ON o.{Q("ModuleVersionId")} = v.{Q("Id")} WHERE v.{Q("ModuleId")} = @m AND v.{Q("State")} = '{state}'";

        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.ExtensionRelations)} WHERE {Q(PostgreSqlSql.ExtensionOwner)} IN ({OwnerIds(PostgreSqlSql.ObjectExtensions, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.ExtensionFields)} WHERE {Q(PostgreSqlSql.ExtensionOwner)} IN ({OwnerIds(PostgreSqlSql.ObjectExtensions, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.ObjectExtensions)} WHERE {Q("ModuleVersionId")} IN ({Versions(draft)})", ct, ("@m", moduleId));

        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.Relations)} WHERE {Q(PostgreSqlSql.ObjectOwner)} IN ({OwnerIds(PostgreSqlSql.Objects, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.Fields)} WHERE {Q(PostgreSqlSql.ObjectOwner)} IN ({OwnerIds(PostgreSqlSql.Objects, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.Objects)} WHERE {Q("ModuleVersionId")} IN ({Versions(draft)})", ct, ("@m", moduleId));

        await ExecAsync(conn, tx, $"DELETE FROM {Q(PostgreSqlSql.ModuleVersions)} WHERE {Q("ModuleId")} = @m AND {Q("State")} = '{draft}'", ct, ("@m", moduleId));
    }

    static async Task InsertVersionGraphAsync(NpgsqlConnection conn, NpgsqlTransaction tx, long moduleId, ModuleMetadata module, ModuleState state, DateTimeOffset? publishedAt, CancellationToken ct)
    {
        var versionId = (long)(await ExecScalarAsync(conn, tx,
            $"INSERT INTO {Q(PostgreSqlSql.ModuleVersions)} ({Q("ModuleId")}, {Q("Version")}, {Q("State")}, {Q("CreatedAt")}, {Q("PublishedAt")}) VALUES (@m, @v, @s, @c, @p) RETURNING {Q("Id")}", ct,
            ("@m", moduleId), ("@v", module.Version.ToString()), ("@s", state.ToString()),
            ("@c", DateTimeOffset.UtcNow.ToString("O")), ("@p", (object?)publishedAt?.ToString("O") ?? DBNull.Value)))!;

        var objectOrdinal = 0;
        foreach (var obj in module.Objects)
        {
            var objectId = (long)(await ExecScalarAsync(conn, tx,
                $"INSERT INTO {Q(PostgreSqlSql.Objects)} ({Q("ModuleVersionId")}, {Q("Key")}, {Q("TableName")}, {Q("Ordinal")}) VALUES (@v, @k, @t, @o) RETURNING {Q("Id")}", ct,
                ("@v", versionId), ("@k", obj.Key), ("@t", obj.Table), ("@o", objectOrdinal++)))!;

            await InsertFieldsAsync(conn, tx, PostgreSqlSql.Fields, PostgreSqlSql.ObjectOwner, objectId, obj.Fields, ct);
            await InsertRelationsAsync(conn, tx, PostgreSqlSql.Relations, PostgreSqlSql.ObjectOwner, objectId, obj.Relations, ct);
        }

        var extensionOrdinal = 0;
        foreach (var ext in module.Extensions)
        {
            var extensionId = (long)(await ExecScalarAsync(conn, tx,
                $"INSERT INTO {Q(PostgreSqlSql.ObjectExtensions)} ({Q("ModuleVersionId")}, {Q("TargetModule")}, {Q("TargetObject")}, {Q("Ordinal")}) VALUES (@v, @tm, @to, @o) RETURNING {Q("Id")}", ct,
                ("@v", versionId), ("@tm", ext.TargetModule), ("@to", ext.TargetObject), ("@o", extensionOrdinal++)))!;

            await InsertFieldsAsync(conn, tx, PostgreSqlSql.ExtensionFields, PostgreSqlSql.ExtensionOwner, extensionId, ext.Fields, ct);
            await InsertRelationsAsync(conn, tx, PostgreSqlSql.ExtensionRelations, PostgreSqlSql.ExtensionOwner, extensionId, ext.Relations, ct);
        }
    }

    static async Task InsertFieldsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<FieldMetadata> fields, CancellationToken ct)
    {
        var ordinal = 0;
        foreach (var f in fields)
        {
            await ExecAsync(conn, tx,
                $"INSERT INTO {Q(table)} ({Q(ownerColumn)}, {Q("Name")}, {Q("Type")}, {Q("Nullable")}, {Q("IsFilterable")}, {Q("IsSortable")}, {Q("StorageType")}, {Q("Ordinal")}) VALUES (@owner, @n, @ty, @nu, @fi, @so, @st, @or)", ct,
                ("@owner", ownerId), ("@n", f.Name), ("@ty", f.Type.ToString()),
                ("@nu", f.Nullable), ("@fi", f.IsFilterable), ("@so", f.IsSortable),
                ("@st", (object?)f.StorageType ?? DBNull.Value), ("@or", ordinal++));
        }
    }

    static async Task InsertRelationsAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<RelationMetadata> relations, CancellationToken ct)
    {
        var ordinal = 0;
        foreach (var r in relations)
        {
            await ExecAsync(conn, tx,
                $"INSERT INTO {Q(table)} ({Q(ownerColumn)}, {Q("FromEntity")}, {Q("ToEntity")}, {Q("Kind")}, {Q("ForeignKey")}, {Q("Ordinal")}) VALUES (@owner, @fe, @te, @ki, @fk, @or)", ct,
                ("@owner", ownerId), ("@fe", r.FromEntity), ("@te", r.ToEntity),
                ("@ki", r.Kind.ToString()), ("@fk", r.ForeignKey), ("@or", ordinal++));
        }
    }

    // ─── read helpers ──────────────────────────────────────────────────────

    static async Task<(long Id, string Version)?> GetVersionRowAsync(NpgsqlConnection conn, string moduleName, ModuleState state, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT v.{Q("Id")}, v.{Q("Version")} FROM {Q(PostgreSqlSql.ModuleVersions)} v " +
            $"JOIN {Q(PostgreSqlSql.Modules)} m ON v.{Q("ModuleId")} = m.{Q("Id")} " +
            $"WHERE m.{Q("Name")} = @n AND v.{Q("State")} = @s LIMIT 1";
        cmd.Parameters.AddWithValue("@n", moduleName);
        cmd.Parameters.AddWithValue("@s", state.ToString());

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        if (!await rdr.ReadAsync(ct))
            return null;
        return (rdr.GetInt64(0), rdr.GetString(1));
    }

    sealed record PublishedRow(long Id, SemVersion Version, DateTimeOffset? PublishedAt);

    static async Task<List<PublishedRow>> ReadPublishedVersionRowsAsync(NpgsqlConnection conn, string moduleName, CancellationToken ct)
    {
        var rows = new List<PublishedRow>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT v.{Q("Id")}, v.{Q("Version")}, v.{Q("PublishedAt")} FROM {Q(PostgreSqlSql.ModuleVersions)} v " +
            $"JOIN {Q(PostgreSqlSql.Modules)} m ON v.{Q("ModuleId")} = m.{Q("Id")} " +
            $"WHERE m.{Q("Name")} = @n AND v.{Q("State")} = 'Published'";
        cmd.Parameters.AddWithValue("@n", moduleName);

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        while (await rdr.ReadAsync(ct))
        {
            var version = SemVersion.Parse(rdr.GetString(1), SemVersionStyles.Strict);
            DateTimeOffset? publishedAt = rdr.IsDBNull(2) ? null : DateTimeOffset.Parse(rdr.GetString(2));
            rows.Add(new PublishedRow(rdr.GetInt64(0), version, publishedAt));
        }
        return rows;
    }

    static async Task<ModuleMetadata> LoadModuleAsync(NpgsqlConnection conn, long versionId, string moduleName, string versionString, CancellationToken ct)
    {
        var objects = await LoadObjectsAsync(conn, versionId, ct);
        var extensions = await LoadExtensionsAsync(conn, versionId, ct);
        var version = SemVersion.Parse(versionString, SemVersionStyles.Strict);
        return new ModuleMetadata(moduleName, version, objects, extensions);
    }

    static async Task<List<ObjectMetadata>> LoadObjectsAsync(NpgsqlConnection conn, long versionId, CancellationToken ct)
    {
        var objectRows = new List<(long Id, string Key, string Table)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Q("Id")}, {Q("Key")}, {Q("TableName")} FROM {Q(PostgreSqlSql.Objects)} WHERE {Q("ModuleVersionId")} = @v ORDER BY {Q("Ordinal")}";
            cmd.Parameters.AddWithValue("@v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                objectRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var objects = new List<ObjectMetadata>(objectRows.Count);
        foreach (var (id, key, table) in objectRows)
        {
            var fields = await LoadFieldsAsync(conn, PostgreSqlSql.Fields, PostgreSqlSql.ObjectOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, PostgreSqlSql.Relations, PostgreSqlSql.ObjectOwner, id, ct);
            objects.Add(new ObjectMetadata(key, table, fields, relations));
        }
        return objects;
    }

    static async Task<List<ObjectExtensionMetadata>> LoadExtensionsAsync(NpgsqlConnection conn, long versionId, CancellationToken ct)
    {
        var extensionRows = new List<(long Id, string TargetModule, string TargetObject)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Q("Id")}, {Q("TargetModule")}, {Q("TargetObject")} FROM {Q(PostgreSqlSql.ObjectExtensions)} WHERE {Q("ModuleVersionId")} = @v ORDER BY {Q("Ordinal")}";
            cmd.Parameters.AddWithValue("@v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                extensionRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var extensions = new List<ObjectExtensionMetadata>(extensionRows.Count);
        foreach (var (id, targetModule, targetObject) in extensionRows)
        {
            var fields = await LoadFieldsAsync(conn, PostgreSqlSql.ExtensionFields, PostgreSqlSql.ExtensionOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, PostgreSqlSql.ExtensionRelations, PostgreSqlSql.ExtensionOwner, id, ct);
            extensions.Add(new ObjectExtensionMetadata(targetModule, targetObject, fields, relations));
        }
        return extensions;
    }

    static async Task<List<FieldMetadata>> LoadFieldsAsync(NpgsqlConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
    {
        var list = new List<FieldMetadata>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT {Q("Name")}, {Q("Type")}, {Q("Nullable")}, {Q("IsFilterable")}, {Q("IsSortable")}, {Q("StorageType")} FROM {Q(table)} WHERE {Q(ownerColumn)} = @o ORDER BY {Q("Ordinal")}";
        cmd.Parameters.AddWithValue("@o", ownerId);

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

    static async Task<List<RelationMetadata>> LoadRelationsAsync(NpgsqlConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
    {
        var list = new List<RelationMetadata>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT {Q("FromEntity")}, {Q("ToEntity")}, {Q("Kind")}, {Q("ForeignKey")} FROM {Q(table)} WHERE {Q(ownerColumn)} = @o ORDER BY {Q("Ordinal")}";
        cmd.Parameters.AddWithValue("@o", ownerId);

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

    static async Task ExecAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    static async Task<object?> ExecScalarAsync(NpgsqlConnection conn, NpgsqlTransaction? tx, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is DBNull ? null : result;
    }
}
