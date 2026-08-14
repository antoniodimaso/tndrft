using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Editor.Contracts;

namespace MERD.Avalonia.Editor;

/// <summary>Serializes, queues, sends and observes messages crossing the WebView boundary.</summary>
internal sealed class EditorMessageTransport(
    IErrorHandler errors,
    EditorPendingMessageQueue pending,
    EditorPageSession pageSession,
    EditorWebViewLifecycle lifecycle,
    EditorUiTaskRunner tasks,
    SemaphoreSlim sendLock,
    EditorRecoveryCoordinator recovery,
    Func<bool> isDisposed)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public void Send(EditorEnvelope envelope)
    {
        if (isDisposed()) return;
        EnsureEnvelopeSize(envelope);
        if (!lifecycle.IsReady || lifecycle.WebView is null
            || envelope.Type == EditorMessageTypes.PluginMessage && !pageSession.IsDocumentReady)
        {
            if (envelope.Type is not EditorMessageTypes.Focus)
            {
                try
                {
                    pending.Enqueue(envelope, pageSession.Generation);
                }
                catch (InvalidOperationException exception)
                {
                    errors.Report(exception, $"queue editor message '{envelope.Type}'");
                    throw;
                }
            }
            return;
        }

        Track(SendCoreAsync(envelope), envelope.Type);
    }

    public async Task SendCoreAsync(
        EditorEnvelope envelope,
        int? expectedGeneration = null,
        CancellationToken cancellationToken = default)
    {
        var generation = expectedGeneration ?? pageSession.Generation;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(EditorProtocol.OperationTimeout);
        var lockTaken = false;
        try
        {
            await sendLock.WaitAsync(timeout.Token).ConfigureAwait(true);
            lockTaken = true;
            if (isDisposed()
                || generation != pageSession.Generation
                || !lifecycle.IsReady
                || lifecycle.WebView is null)
            {
                return;
            }

            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            if (json.Length > EditorProtocol.MaxMessageCharacters)
            {
                throw new InvalidDataException("The editor message exceeds the allowed size.");
            }

            var script = $"window.merdHost && window.merdHost.receive({json});";
            await lifecycle.WebView.InvokeScript(script).WaitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            recovery.RecoverFromTimeout();
            throw new TimeoutException("The editor did not respond in time.", exception);
        }
        finally
        {
            if (lockTaken) sendLock.Release();
        }
    }

    public void Track(Task task, string messageType)
    {
        var notifyUser = messageType is EditorMessageTypes.InsertContent
            or EditorMessageTypes.ExecuteCommand
            or EditorMessageTypes.PluginMessage;
        tasks.Run(task, $"send '{messageType}' to editor", notifyUser);
    }

    public async Task FlushPendingAsync()
    {
        while (lifecycle.IsReady && pending.TryDequeue(out var queued))
        {
            if (queued.Envelope.Type == EditorMessageTypes.PluginMessage && !pageSession.IsDocumentReady)
            {
                pending.Enqueue(queued.Envelope, queued.Generation);
                return;
            }
            if (queued.Generation != pageSession.Generation) continue;
            await SendCoreAsync(queued.Envelope, queued.Generation).ConfigureAwait(true);
        }
    }

    public void Clear() => pending.Clear();

    public static void EnsureEnvelopeSize(EditorEnvelope envelope)
    {
        if (JsonSerializer.Serialize(envelope, JsonOptions).Length > EditorProtocol.MaxMessageCharacters)
        {
            throw new InvalidDataException("The editor message exceeds the allowed size.");
        }
    }
}
