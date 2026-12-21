namespace tndrft.Avalonia.Docking;

public sealed class WorkspacePersistenceException : IOException
{
    public WorkspacePersistenceException(string message) : base(message) { }
    public WorkspacePersistenceException(string message, Exception innerException)
        : base(message, innerException) { }
}
