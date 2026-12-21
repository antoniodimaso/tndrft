using tndrft.Editor.Contracts;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorPendingMessageQueue(int capacity)
{
    private readonly Queue<PendingEditorMessage> _messages = new();

    public void Enqueue(EditorEnvelope envelope, int generation)
    {
        if (envelope.Type is EditorMessageTypes.SetTheme or EditorMessageTypes.SetZoom)
        {
            Retain(message => message.Envelope.Type != envelope.Type);
        }
        else if (envelope.Type is EditorMessageTypes.Clear)
        {
            _messages.Clear();
        }

        if (_messages.Count >= capacity)
        {
            throw new InvalidOperationException(
                "The editor message queue is full. No previously queued operation was discarded.");
        }
        _messages.Enqueue(new PendingEditorMessage(envelope, generation));
    }

    public bool TryDequeue(out PendingEditorMessage message)
        => _messages.TryDequeue(out message!);

    public bool TryPeek(out PendingEditorMessage message)
    {
        if (_messages.TryPeek(out var pending))
        {
            message = pending;
            return true;
        }

        message = null!;
        return false;
    }

    public bool Contains(string messageType)
        => _messages.Any(message => message.Envelope.Type == messageType);

    public int PrepareForRecovery(int nextGeneration)
    {
        var originalCount = _messages.Count;
        Retain(message => message.Envelope.Type is
            EditorMessageTypes.SetTheme or EditorMessageTypes.SetZoom or EditorMessageTypes.Clear,
            nextGeneration);
        return originalCount - _messages.Count;
    }

    public void Clear() => _messages.Clear();

    private void Retain(Func<PendingEditorMessage, bool> predicate, int? generation = null)
    {
        var retained = _messages.Where(predicate).ToArray();
        _messages.Clear();
        foreach (var message in retained)
        {
            _messages.Enqueue(generation is { } value ? message with { Generation = value } : message);
        }
    }
}

internal sealed record PendingEditorMessage(EditorEnvelope Envelope, int Generation);
