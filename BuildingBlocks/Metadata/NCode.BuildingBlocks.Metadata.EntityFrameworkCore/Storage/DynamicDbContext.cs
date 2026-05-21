using System.Data;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NCode.Metadata.Abstractions.Ir;

namespace NCode.Metadata.EntityFrameworkCore.Storage;

/// <summary>
/// A dynamic DbContext that uses a shared type entity for each IR entity.
/// This allows EF Core to query entities whose schema is defined at runtime.
///
/// <para>Warning: Querying dynamic entities with <c>Set&lt;Dictionary&lt;string, object&gt;&gt;(name)</c>
/// requires EF Core 8.0+ and has limitations compared to strongly-typed entities.</para>
/// </summary>
public sealed class DynamicDbContext : DbContext
{
    private const string KeyName = "Id";

    private readonly IrModel _ir;

    /// <summary>
    /// Creates a new <see cref="DynamicDbContext"/>.
    /// </summary>
    /// <param name="options">The DbContext options.</param>
    /// <param name="ir">The IR model defining the entity schemas.</param>
    /// <exception cref="ArgumentNullException">Thrown when options or ir is null.</exception>
    public DynamicDbContext(DbContextOptions<DynamicDbContext> options, IrModel ir) : base(options)
    {
        ArgumentNullException.ThrowIfNull(ir);
        _ir = ir;
    }

    /// <summary>
    /// Gets the IR model for this context.
    /// </summary>
    public IrModel IrModel => _ir;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // EF caches the built model per context type by default. Because this single
        // context type serves many runtime schemas, swap in a cache key that varies with
        // the IR — otherwise the first schema's model would be reused for every instance.
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, DynamicModelCacheKeyFactory>();
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        foreach (var (_, entity) in _ir.Entities)
        {
            var entityBuilder = mb.SharedTypeEntity<Dictionary<string, object>>(entity.Name);
            entityBuilder.ToTable(entity.Table);

            var hasIdField = false;
            foreach (var field in entity.Fields)
            {
                var property = entityBuilder.IndexerProperty(field.ClrType, field.Name);

                if (!field.Nullable)
                    property.IsRequired();

                if (string.Equals(field.Name, KeyName, StringComparison.OrdinalIgnoreCase))
                    hasIdField = true;
            }

            // The schema migrator always materializes an "Id" primary key; declare a
            // matching key property here so the EF model stays consistent even when
            // the metadata doesn't list "Id" explicitly.
            if (!hasIdField)
                entityBuilder.IndexerProperty<long>(KeyName);

            entityBuilder.HasKey(KeyName);
        }
    }

    /// <summary>
    /// Returns an IQueryable for the specified entity name.
    /// </summary>
    /// <param name="entityName">The entity name as defined in the IR.</param>
    /// <returns>An IQueryable for the entity.</returns>
    /// <exception cref="InvalidOperationException">Thrown when entity is not found in the IR.</exception>
    public IQueryable<Dictionary<string, object>> Query(string entityName)
    {
        if (!_ir.Entities.ContainsKey(entityName))
            throw new InvalidOperationException($"Entity '{entityName}' is not defined in the IR model.");

        return Set<Dictionary<string, object>>(entityName);
    }

    /// <summary>
    /// Returns an IQueryable for the specified entity name, or null if not found.
    /// </summary>
    public IQueryable<Dictionary<string, object>>? TryQuery(string entityName)
    {
        if (!_ir.Entities.ContainsKey(entityName))
            return null;

        return Set<Dictionary<string, object>>(entityName);
    }

    /// <summary>
    /// Executes a parameterized SQL query against the specified entity.
    /// </summary>
    /// <param name="entityName">The entity name as defined in the IR.</param>
    /// <param name="sql">
    /// The SQL command text. NEVER interpolate untrusted input into this string —
    /// pass values through <paramref name="parameters"/> so they are bound safely.
    /// </param>
    /// <param name="parameters">Named parameters bound to the command (e.g. "@id" → value).</param>
    /// <param name="cancellationToken">Token to cancel the operation.</param>
    public async Task<IReadOnlyList<Dictionary<string, object>>> ExecuteQueryAsync(
        string entityName,
        string sql,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        _ = _ir.TryGetEntity(entityName)
            ?? throw new InvalidOperationException($"Entity '{entityName}' is not defined in the IR model.");

        var results = new List<Dictionary<string, object>>();
        var connection = Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;

        if (openedHere)
            await Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;

            if (parameters is not null)
            {
                foreach (var (name, value) in parameters)
                {
                    var parameter = command.CreateParameter();
                    parameter.ParameterName = name;
                    parameter.Value = value ?? DBNull.Value;
                    command.Parameters.Add(parameter);
                }
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var columnNames = Enumerable.Range(0, reader.FieldCount)
                .Select(reader.GetName)
                .ToList();

            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < columnNames.Count; i++)
                    row[columnNames[i]] = reader.IsDBNull(i) ? null! : reader.GetValue(i);
                results.Add(row);
            }
        }
        finally
        {
            if (openedHere)
                await Database.CloseConnectionAsync();
        }

        return results;
    }

    /// <summary>
    /// Produces a model cache key that varies with the IR's structure, so contexts built
    /// over different schemas get distinct cached models while identical schemas share one.
    /// </summary>
    private sealed class DynamicModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime)
            => context is DynamicDbContext dynamic
                ? (context.GetType(), Signature(dynamic._ir), designTime)
                : (context.GetType(), designTime);

        static string Signature(IrModel ir)
        {
            var sb = new StringBuilder();
            foreach (var entity in ir.Entities.Values.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                sb.Append(entity.Name).Append(':').Append(entity.Table).Append('|');
                foreach (var field in entity.Fields)
                    sb.Append(field.Name).Append('=').Append(field.ClrType.FullName)
                      .Append(field.Nullable ? '?' : '!').Append(';');
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}