using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.Composition;

/// <summary>
/// Adapts host-owned capabilities to the stable SDK without exposing the
/// mutable service provider or Domain/Application types to a V2 plug-in.
/// </summary>
internal sealed class MerdPluginContextFactory(
    DocumentSession session,
    AssetService assets,
    IMerdEditorPluginChannel editor,
    IMerdPluginValueSettingsStore settings,
    IErrorHandler errors,
    IDiagnosticLog diagnosticLog,
    IClock clock)
{
    public PluginContext Create(string pluginId)
        => new(
            pluginId,
            new DocumentHost(session),
            new EditorHost(pluginId, session, editor),
            new AssetHost(session, assets),
            new SettingsHost(pluginId, settings),
            new Logger(pluginId, errors, diagnosticLog),
            new Clock(clock),
            CancellationToken.None);

    private sealed class DocumentHost(DocumentSession session) : IPluginDocumentHost
    {
        public Guid? CurrentPageId => session.CurrentPageNodeId;

        public ValueTask<PluginOperationResult> ExecuteAsync(
            PluginCommand command,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return command.Name switch
            {
                "document.mark-dirty" => Complete(session.MarkDirty),
                "document.select-page" => SelectPage(command),
                _ => ValueTask.FromResult(PluginOperationResult.Failure(
                    $"Unsupported document command '{command.Name}'."))
            };
        }

        private ValueTask<PluginOperationResult> SelectPage(PluginCommand command)
        {
            if (!command.Arguments.TryGetValue("pageId", out var value)
                || !Guid.TryParse(value, out var pageId))
            {
                return ValueTask.FromResult(PluginOperationResult.Failure(
                    "The document command requires a valid 'pageId'."));
            }
            var result = session.SelectPage(pageId);
            return ValueTask.FromResult(result.Succeeded
                ? PluginOperationResult.Success()
                : PluginOperationResult.Failure(result.Error ?? "The page could not be selected."));
        }

        private static ValueTask<PluginOperationResult> Complete(Action action)
        {
            action();
            return ValueTask.FromResult(PluginOperationResult.Success());
        }
    }

    private sealed class EditorHost(
        string pluginId,
        DocumentSession session,
        IMerdEditorPluginChannel editor) : IPluginEditorHost
    {
        public bool IsPageSelected => editor.IsAttached && session.CurrentPageNodeId is not null;

        public ValueTask<PluginOperationResult> SendAsync(
            PluginEditorCommand command,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var payload = new JsonObject();
            foreach (var (key, value) in command.Arguments)
            {
                payload[key] = value;
            }
            editor.Send(pluginId, command.Name, payload);
            return ValueTask.FromResult(PluginOperationResult.Success());
        }
    }

    private sealed class AssetHost(DocumentSession session, AssetService assets) : IPluginAssetHost
    {
        public ValueTask<PluginAssetInfo?> FindAsync(
            Guid assetId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var asset = session.Snapshot.Project.FindAsset(assetId);
            return ValueTask.FromResult(asset is null
                ? null
                : new PluginAssetInfo(asset.Id, asset.FileName, asset.MediaType, asset.Data.Length, asset.Sha256));
        }

        public async ValueTask<PluginOperationResult<Guid>> ImportAsync(
            string path,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var asset = await assets.AddFileAsync(path, cancellationToken).ConfigureAwait(false);
                return PluginOperationResult.Success(asset.Id);
            }
            catch (Exception exception) when (ExceptionPolicy.IsRecoverable(exception))
            {
                return PluginOperationResult.Failure<Guid>(exception.Message);
            }
        }
    }

    private sealed class SettingsHost(
        string pluginId,
        IMerdPluginValueSettingsStore settings) : IPluginSettings
    {
        public ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => new(settings.GetValueAsync(pluginId, key, cancellationToken));

        public ValueTask SetAsync(string key, string? value, CancellationToken cancellationToken = default)
            => new(settings.SetValueAsync(pluginId, key, value, cancellationToken));
    }

    private sealed class Logger(
        string pluginId,
        IErrorHandler errors,
        IDiagnosticLog diagnosticLog) : IPluginLogger
    {
        public void Debug(string message) => Write("debug", message);
        public void Info(string message) => Write("info", message);
        public void Warn(string message) => Write("warning", message);

        public void LogError(Exception exception, string message)
            => errors.Report(exception, $"plug-in '{pluginId}': {message}", notifyUser: false);

        private void Write(string level, string message)
            => diagnosticLog.Write(
                new PluginLogEntryException($"[{level}] plug-in '{pluginId}': {message}"),
                "plug-in SDK log");
    }

    private sealed class Clock(IClock clock) : IPluginClock
    {
        public DateTimeOffset UtcNow => clock.UtcNow;
    }

    private sealed class PluginLogEntryException(string message) : Exception(message);
}
