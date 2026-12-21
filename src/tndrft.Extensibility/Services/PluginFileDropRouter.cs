using tndrft.Application.Abstractions;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;

namespace tndrft.Extensibility.Services;

public sealed class PluginFileDropRouter(
    IReadOnlyPluginRegistry plugins,
    IErrorHandler errors) : IFileDropRouter
{
    public bool CanHandle(string path)
        => Find(path) is not null;

    public async ValueTask<bool> HandleAsync(string path, CancellationToken cancellationToken = default)
    {
        var handler = Find(path);
        if (handler is null) return false;

        try
        {
            await handler.Contribution.HandleAsync(path, cancellationToken);
            return true;
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, $"handle dropped file with '{handler.Contribution.Id}'");
            return true;
        }
    }

    private RegisteredContribution<HostFileDropContribution>? Find(string path)
    {
        var extension = Path.GetExtension(path);
        if (string.IsNullOrWhiteSpace(extension)) return null;
        return plugins.FileDropHandlers.FirstOrDefault(item =>
            item.Contribution.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }
}
