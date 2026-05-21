using NCode.Metadata.Abstractions.Ir;

namespace NCode.Metadata.Abstractions.Migration;

/// <summary>
/// Reconciles a data store's physical schema with an IR model. Implementations are
/// provider-specific and own their own connection; the publisher depends on this
/// abstraction so it stays free of any database dependency.
/// </summary>
public interface ISchemaMigrator
{
    /// <summary>
    /// Ensures the backing store's tables and columns match <paramref name="ir"/>,
    /// applying any additive changes (create table / add column).
    /// </summary>
    Task<MigrationResult> EnsureSchemaAsync(IrModel ir, CancellationToken cancellationToken = default);
}
