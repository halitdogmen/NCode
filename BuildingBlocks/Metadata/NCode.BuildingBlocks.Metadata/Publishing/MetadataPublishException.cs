namespace NCode.Metadata.Publishing;

/// <summary>
/// Thrown when a publish cannot proceed — e.g. there is no draft, or the draft's version
/// is not greater than the latest published version.
/// </summary>
public sealed class MetadataPublishException : Exception
{
    public MetadataPublishException(string message) : base(message) { }

    public MetadataPublishException(string message, Exception innerException) : base(message, innerException) { }
}
