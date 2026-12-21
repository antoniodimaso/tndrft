namespace tndrft.Infrastructure.Storage;

public sealed class ArtifactCleanupException(string path, Exception innerException)
    : IOException($"The temporary artifact '{path}' could not be removed.", innerException)
{
    public string ArtifactPath { get; } = path;
}
