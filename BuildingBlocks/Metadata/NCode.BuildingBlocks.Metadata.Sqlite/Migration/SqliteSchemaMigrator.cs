using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Migration;

namespace NCode.Metadata.Sqlite.Migration;

/// <summary>
/// SQLite-backed <see cref="ISchemaMigrator"/>. Binds a connection string to the static
/// <see cref="SchemaMigrator"/> engine so callers (e.g. the publisher) can migrate
/// without knowing the provider.
/// </summary>
public sealed class SqliteSchemaMigrator : ISchemaMigrator
{
    private readonly string _connectionString;

    /// <summary>Creates a migrator targeting the database at <paramref name="connectionString"/>.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="connectionString"/> is null or whitespace.</exception>
    public SqliteSchemaMigrator(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    /// <inheritdoc />
    public Task<MigrationResult> EnsureSchemaAsync(IrModel ir, CancellationToken cancellationToken = default)
        => SchemaMigrator.EnsureSchemaAsync(ir, _connectionString, cancellationToken);
}
