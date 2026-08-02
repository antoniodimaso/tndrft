using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Services;

public sealed class MerdFileDropRouter(
    IReadOnlyMerdPluginRegistry plugins,
    IServiceProvider services,
    IErrorHandler errors) : IMerdFileDropRouter
{
    public bool CanHandle(string path)
        => Find(path) is not null;

    public async ValueTask<bool> HandleAsync(string path, CancellationToken cancellationToken = default)
    {
        var handler = Find(path);
        if (handler is null) return false;

        try
        {
            await handler.Contribution.HandleAsync(services, path, cancellationToken);
            return true;
        }
        catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
        {
            errors.Report(exception, $"handle dropped file with '{handler.Contribution.Id}'");
            return true;
        }
    }

    private RegisteredContribution<MerdFileDropContribution>? Find(string path)
    {
        var extension = Path.GetExtension(path);
        if (string.IsNullOrWhiteSpace(extension)) return null;
        return plugins.FileDropHandlers.FirstOrDefault(item =>
            item.Contribution.Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
    }
}
