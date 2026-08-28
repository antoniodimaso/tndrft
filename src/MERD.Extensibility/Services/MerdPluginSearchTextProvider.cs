using MERD.Application.Abstractions;
using MERD.Extensibility.Registry;
using MERD.Kernel;

namespace MERD.Extensibility.Services;

public sealed class MerdPluginSearchTextProvider(
    IReadOnlyMerdPluginRegistry plugins,
    IErrorHandler? errors = null) : IPluginSearchTextProvider
{
    public string? GetBlockText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
    {
        if (!plugins.TryGetDocumentBlock(pluginId, typeId, out var registration)
            || registration?.Contribution.SearchText is null) return null;
        try
        {
            return registration.Contribution.SearchText(
                MERD.Domain.Blocks.PluginBlock.Create(Guid.NewGuid(), pluginId, typeId, schemaVersion, payload));
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, $"index plug-in block '{pluginId}:{typeId}'", notifyUser: false);
            return null;
        }
    }

    public string? GetInlineText(string pluginId, string typeId, int schemaVersion, PluginPayload payload)
    {
        if (!plugins.TryGetInlineContent(pluginId, typeId, out var registration)
            || registration?.Contribution.SearchText is null) return null;
        try
        {
            return registration.Contribution.SearchText(
                MERD.Domain.Blocks.PluginInlineContent.Create(pluginId, typeId, schemaVersion, payload));
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            errors?.Report(exception, $"index plug-in inline content '{pluginId}:{typeId}'", notifyUser: false);
            return null;
        }
    }
}
