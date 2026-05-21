using Microsoft.Data.SqlClient;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.SqlServer.Sql;
using Semver;

namespace NCode.Metadata.SqlServer.Modules;

/// <summary>
/// SQL Server-backed <see cref="IMetadataStore"/>. Stores module metadata in normalized,
/// <c>__Meta_</c>-prefixed tables (DDL from <see cref="SqlServerSql"/>), separate by name
/// from the dynamic entity tables. Enum values are persisted by name and the module
/// version by its canonical SemVer string.
/// </summary>
public sealed class SqlServerMetadataStore : IMetadataStore
{
    private readonly string _connectionString;

    /// <summary>Creates a store over <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public SqlServerMetadataStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    static string Q(string identifier) => SqlServerSql.Quote(identifier);

    /// <inheritdoc />
    public async Task EnsureStoreSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        foreach (var statement in SqlServerSql.StoreSchemaStatements())
            await ExecAsync(conn, null, statement, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListModuleNamesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var names = new List<string>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Q("Name")} FROM {Q(SqlServerSql.Modules)} ORDER BY {Q("Name")}";
        await using var rdr = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await rdr.ReadAsync(cancellationToken))
            names.Add(rdr.GetString(0));
        return names;
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetDraftAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var row = await GetVersionRowAsync(conn, moduleName, ModuleState.Draft, cancellationToken);
        return row is null ? null : await LoadModuleAsync(conn, row.Value.Id, moduleName, row.Value.Version, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SaveDraftAsync(ModuleMetadata draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, draft.Name, cancellationToken);
        await DeleteDraftGraphAsync(conn, tx, moduleId, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, draft, ModuleState.Draft, publishedAt: null, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ModuleMetadata?> GetLatestPublishedAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        await using var conn = new SqlConnection(_connectionString);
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

        await using var conn = new SqlConnection(_connectionString);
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

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);

        var versions = await ReadPublishedVersionRowsAsync(conn, moduleName, cancellationToken);
        var match = versions.FirstOrDefault(v => SemVersion.PrecedenceComparer.Compare(v.Version, version) == 0);
        return match is null ? null : await LoadModuleAsync(conn, match.Id, moduleName, match.Version.ToString(), cancellationToken);
    }

    /// <inheritdoc />
    public async Task AddPublishedAsync(ModuleMetadata published, DateTimeOffset publishedAt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(published);

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);

        var moduleId = await GetOrCreateModuleIdAsync(conn, tx, published.Name, cancellationToken);
        await InsertVersionGraphAsync(conn, tx, moduleId, published, ModuleState.Published, publishedAt, cancellationToken);

        await tx.CommitAsync(cancellationToken);
    }

    // ─── write helpers ──────────────────────────────────────────────────────

    static async Task<long> GetOrCreateModuleIdAsync(SqlConnection conn, SqlTransaction tx, string name, CancellationToken ct)
    {
        var existing = await ExecScalarAsync(conn, tx, $"SELECT {Q("Id")} FROM {Q(SqlServerSql.Modules)} WHERE {Q("Name")} = @name", ct, ("@name", name));
        if (existing is long id)
            return id;

        await ExecAsync(conn, tx, $"INSERT INTO {Q(SqlServerSql.Modules)} ({Q("Name")}) VALUES (@name)", ct, ("@name", name));
        return (long)(await ExecScalarAsync(conn, tx, SqlServerSql.LastIdentitySql, ct))!;
    }

    static async Task DeleteDraftGraphAsync(SqlConnection conn, SqlTransaction tx, long moduleId, CancellationToken ct)
    {
        const string draft = nameof(ModuleState.Draft);
        string Versions(string state) => $"SELECT {Q("Id")} FROM {Q(SqlServerSql.ModuleVersions)} WHERE {Q("ModuleId")} = @m AND {Q("State")} = '{state}'";
        string OwnerIds(string ownerTable, string state) =>
            $"SELECT o.{Q("Id")} FROM {Q(ownerTable)} o JOIN {Q(SqlServerSql.ModuleVersions)} v ON o.{Q("ModuleVersionId")} = v.{Q("Id")} WHERE v.{Q("ModuleId")} = @m AND v.{Q("State")} = '{state}'";

        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.ExtensionRelations)} WHERE {Q(SqlServerSql.ExtensionOwner)} IN ({OwnerIds(SqlServerSql.ObjectExtensions, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.ExtensionFields)} WHERE {Q(SqlServerSql.ExtensionOwner)} IN ({OwnerIds(SqlServerSql.ObjectExtensions, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.ObjectExtensions)} WHERE {Q("ModuleVersionId")} IN ({Versions(draft)})", ct, ("@m", moduleId));

        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.Relations)} WHERE {Q(SqlServerSql.ObjectOwner)} IN ({OwnerIds(SqlServerSql.Objects, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.Fields)} WHERE {Q(SqlServerSql.ObjectOwner)} IN ({OwnerIds(SqlServerSql.Objects, draft)})", ct, ("@m", moduleId));
        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.Objects)} WHERE {Q("ModuleVersionId")} IN ({Versions(draft)})", ct, ("@m", moduleId));

        await ExecAsync(conn, tx, $"DELETE FROM {Q(SqlServerSql.ModuleVersions)} WHERE {Q("ModuleId")} = @m AND {Q("State")} = '{draft}'", ct, ("@m", moduleId));
    }

    static async Task InsertVersionGraphAsync(SqlConnection conn, SqlTransaction tx, long moduleId, ModuleMetadata module, ModuleState state, DateTimeOffset? publishedAt, CancellationToken ct)
    {
        await ExecAsync(conn, tx,
            $"INSERT INTO {Q(SqlServerSql.ModuleVersions)} ({Q("ModuleId")}, {Q("Version")}, {Q("State")}, {Q("CreatedAt")}, {Q("PublishedAt")}) VALUES (@m, @v, @s, @c, @p)", ct,
            ("@m", moduleId), ("@v", module.Version.ToString()), ("@s", state.ToString()),
            ("@c", DateTimeOffset.UtcNow.ToString("O")), ("@p", (object?)publishedAt?.ToString("O") ?? DBNull.Value));
        var versionId = (long)(await ExecScalarAsync(conn, tx, SqlServerSql.LastIdentitySql, ct))!;

        var objectOrdinal = 0;
        foreach (var obj in module.Objects)
        {
            await ExecAsync(conn, tx,
                $"INSERT INTO {Q(SqlServerSql.Objects)} ({Q("ModuleVersionId")}, {Q("Key")}, {Q("TableName")}, {Q("Ordinal")}) VALUES (@v, @k, @t, @o)", ct,
                ("@v", versionId), ("@k", obj.Key), ("@t", obj.Table), ("@o", objectOrdinal++));
            var objectId = (long)(await ExecScalarAsync(conn, tx, SqlServerSql.LastIdentitySql, ct))!;

            await InsertFieldsAsync(conn, tx, SqlServerSql.Fields, SqlServerSql.ObjectOwner, objectId, obj.Fields, ct);
            await InsertRelationsAsync(conn, tx, SqlServerSql.Relations, SqlServerSql.ObjectOwner, objectId, obj.Relations, ct);
        }

        var extensionOrdinal = 0;
        foreach (var ext in module.Extensions)
        {
            await ExecAsync(conn, tx,
                $"INSERT INTO {Q(SqlServerSql.ObjectExtensions)} ({Q("ModuleVersionId")}, {Q("TargetModule")}, {Q("TargetObject")}, {Q("Ordinal")}) VALUES (@v, @tm, @to, @o)", ct,
                ("@v", versionId), ("@tm", ext.TargetModule), ("@to", ext.TargetObject), ("@o", extensionOrdinal++));
            var extensionId = (long)(await ExecScalarAsync(conn, tx, SqlServerSql.LastIdentitySql, ct))!;

            await InsertFieldsAsync(conn, tx, SqlServerSql.ExtensionFields, SqlServerSql.ExtensionOwner, extensionId, ext.Fields, ct);
            await InsertRelationsAsync(conn, tx, SqlServerSql.ExtensionRelations, SqlServerSql.ExtensionOwner, extensionId, ext.Relations, ct);
        }
    }

    static async Task InsertFieldsAsync(SqlConnection conn, SqlTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<FieldMetadata> fields, CancellationToken ct)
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

    static async Task InsertRelationsAsync(SqlConnection conn, SqlTransaction tx, string table, string ownerColumn, long ownerId, IReadOnlyList<RelationMetadata> relations, CancellationToken ct)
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

    static async Task<(long Id, string Version)?> GetVersionRowAsync(SqlConnection conn, string moduleName, ModuleState state, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT TOP 1 v.{Q("Id")}, v.{Q("Version")} FROM {Q(SqlServerSql.ModuleVersions)} v " +
            $"JOIN {Q(SqlServerSql.Modules)} m ON v.{Q("ModuleId")} = m.{Q("Id")} " +
            $"WHERE m.{Q("Name")} = @n AND v.{Q("State")} = @s";
        cmd.Parameters.AddWithValue("@n", moduleName);
        cmd.Parameters.AddWithValue("@s", state.ToString());

        await using var rdr = await cmd.ExecuteReaderAsync(ct);
        if (!await rdr.ReadAsync(ct))
            return null;
        return (rdr.GetInt64(0), rdr.GetString(1));
    }

    sealed record PublishedRow(long Id, SemVersion Version, DateTimeOffset? PublishedAt);

    static async Task<List<PublishedRow>> ReadPublishedVersionRowsAsync(SqlConnection conn, string moduleName, CancellationToken ct)
    {
        var rows = new List<PublishedRow>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            $"SELECT v.{Q("Id")}, v.{Q("Version")}, v.{Q("PublishedAt")} FROM {Q(SqlServerSql.ModuleVersions)} v " +
            $"JOIN {Q(SqlServerSql.Modules)} m ON v.{Q("ModuleId")} = m.{Q("Id")} " +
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

    static async Task<ModuleMetadata> LoadModuleAsync(SqlConnection conn, long versionId, string moduleName, string versionString, CancellationToken ct)
    {
        var objects = await LoadObjectsAsync(conn, versionId, ct);
        var extensions = await LoadExtensionsAsync(conn, versionId, ct);
        var version = SemVersion.Parse(versionString, SemVersionStyles.Strict);
        return new ModuleMetadata(moduleName, version, objects, extensions);
    }

    static async Task<List<ObjectMetadata>> LoadObjectsAsync(SqlConnection conn, long versionId, CancellationToken ct)
    {
        var objectRows = new List<(long Id, string Key, string Table)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Q("Id")}, {Q("Key")}, {Q("TableName")} FROM {Q(SqlServerSql.Objects)} WHERE {Q("ModuleVersionId")} = @v ORDER BY {Q("Ordinal")}";
            cmd.Parameters.AddWithValue("@v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                objectRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var objects = new List<ObjectMetadata>(objectRows.Count);
        foreach (var (id, key, table) in objectRows)
        {
            var fields = await LoadFieldsAsync(conn, SqlServerSql.Fields, SqlServerSql.ObjectOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, SqlServerSql.Relations, SqlServerSql.ObjectOwner, id, ct);
            objects.Add(new ObjectMetadata(key, table, fields, relations));
        }
        return objects;
    }

    static async Task<List<ObjectExtensionMetadata>> LoadExtensionsAsync(SqlConnection conn, long versionId, CancellationToken ct)
    {
        var extensionRows = new List<(long Id, string TargetModule, string TargetObject)>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = $"SELECT {Q("Id")}, {Q("TargetModule")}, {Q("TargetObject")} FROM {Q(SqlServerSql.ObjectExtensions)} WHERE {Q("ModuleVersionId")} = @v ORDER BY {Q("Ordinal")}";
            cmd.Parameters.AddWithValue("@v", versionId);
            await using var rdr = await cmd.ExecuteReaderAsync(ct);
            while (await rdr.ReadAsync(ct))
                extensionRows.Add((rdr.GetInt64(0), rdr.GetString(1), rdr.GetString(2)));
        }

        var extensions = new List<ObjectExtensionMetadata>(extensionRows.Count);
        foreach (var (id, targetModule, targetObject) in extensionRows)
        {
            var fields = await LoadFieldsAsync(conn, SqlServerSql.ExtensionFields, SqlServerSql.ExtensionOwner, id, ct);
            var relations = await LoadRelationsAsync(conn, SqlServerSql.ExtensionRelations, SqlServerSql.ExtensionOwner, id, ct);
            extensions.Add(new ObjectExtensionMetadata(targetModule, targetObject, fields, relations));
        }
        return extensions;
    }

    static async Task<List<FieldMetadata>> LoadFieldsAsync(SqlConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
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

    static async Task<List<RelationMetadata>> LoadRelationsAsync(SqlConnection conn, string table, string ownerColumn, long ownerId, CancellationToken ct)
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

    static async Task ExecAsync(SqlConnection conn, SqlTransaction? tx, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var p in parameters)
            cmd.Parameters.AddWithValue(p.Name, p.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    static async Task<object?> ExecScalarAsync(SqlConnection conn, SqlTransaction? tx, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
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
