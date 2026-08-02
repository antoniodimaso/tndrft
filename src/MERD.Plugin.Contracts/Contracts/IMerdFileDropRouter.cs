namespace MERD.Extensibility.Contracts;

public interface IMerdFileDropRouter
{
    bool CanHandle(string path);
    ValueTask<bool> HandleAsync(string path, CancellationToken cancellationToken = default);
}
