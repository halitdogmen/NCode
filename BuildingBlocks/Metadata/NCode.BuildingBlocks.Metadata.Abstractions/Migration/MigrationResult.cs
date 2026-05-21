namespace NCode.Metadata.Abstractions.Migration;

/// <summary>
/// Outcome of an <see cref="ISchemaMigrator.EnsureSchemaAsync"/> run. When the live
/// schema already matches the IR, <see cref="Changed"/> is <c>false</c> and no
/// statements are executed.
/// </summary>
/// <param name="Changed">Whether any schema change was applied.</param>
/// <param name="OperationCount">Number of DDL statements executed (0 when unchanged).</param>
/// <param name="Hash">The IR content hash that is now recorded for change detection.</param>
/// <param name="Operations">The exact SQL statements that were executed, in order; empty when unchanged.</param>
public sealed record MigrationResult(
    bool Changed,
    int OperationCount,
    string Hash,
    IReadOnlyList<string> Operations = null!)
{
    /// <inheritdoc cref="MigrationResult(bool, int, string, IReadOnlyList{string})"/>
    public IReadOnlyList<string> Operations { get; init; } = Operations ?? [];
}
