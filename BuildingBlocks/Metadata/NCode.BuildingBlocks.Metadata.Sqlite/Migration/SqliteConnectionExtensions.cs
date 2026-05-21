using Microsoft.Data.Sqlite;

namespace NCode.Metadata.Sqlite.Migration;

/// <summary>Convenience extensions for <see cref="SqliteConnection"/>.</summary>
public static class SqliteConnectionExtensions
{
    /// <summary>
    /// Opens the connection, retrying up to three times with exponential backoff when the
    /// failure is a transient busy/locked error (see <see cref="SchemaMigrator.IsTransientError"/>).
    /// Non-transient failures are thrown immediately.
    /// </summary>
    public static SqliteConnection OpenWithRetry(this SqliteConnection conn)
    {
        const int maxRetries = 3;
        var delay = TimeSpan.FromMilliseconds(50);

        for (int i = 0; i < maxRetries; i++)
        {
            try
            {
                conn.Open();
                return conn;
            }
            catch (SqliteException ex) when (SchemaMigrator.IsTransientError(ex) && i < maxRetries - 1)
            {
                Thread.Sleep(delay);
                delay *= 2;
            }
        }

        conn.Open();
        return conn;
    }
}
