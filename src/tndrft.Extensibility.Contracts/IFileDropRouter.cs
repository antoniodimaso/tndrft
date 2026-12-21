namespace tndrft.Extensibility.Contracts;

public interface IFileDropRouter
{
    bool CanHandle(string path);
    ValueTask<bool> HandleAsync(string path, CancellationToken cancellationToken = default);
}
