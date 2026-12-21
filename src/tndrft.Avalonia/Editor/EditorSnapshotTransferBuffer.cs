using System.Text;
using System.Text.Json.Nodes;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorSnapshotTransferBuffer(int maximumTransfers, int maximumCharacters)
{
    private readonly Dictionary<string, StringBuilder> _transfers = new(StringComparer.Ordinal);
    private int _totalCharacters;

    public void Clear()
    {
        _transfers.Clear();
        _totalCharacters = 0;
    }

    public void Begin(JsonNode? payload)
    {
        var transferId = RequiredTransferId(payload);
        if (_transfers.Count >= maximumTransfers && !_transfers.ContainsKey(transferId))
        {
            throw new InvalidDataException("The editor started too many snapshot transfers.");
        }
        if (_transfers.ContainsKey(transferId))
        {
            throw new InvalidDataException("The editor snapshot transfer already exists.");
        }
        _transfers.Add(transferId, new StringBuilder());
    }

    public void Append(JsonNode? payload)
    {
        var transferId = RequiredTransferId(payload);
        var chunk = (payload as JsonObject)?["chunk"]?.GetValue<string>()
            ?? throw new InvalidDataException("The editor snapshot transfer is missing a chunk.");
        if (!_transfers.TryGetValue(transferId, out var buffer))
        {
            throw new InvalidDataException("The editor snapshot transfer is unknown.");
        }
        if (chunk.Length > maximumCharacters
            || buffer.Length > maximumCharacters - chunk.Length
            || _totalCharacters > maximumCharacters - chunk.Length)
        {
            _transfers.Remove(transferId);
            _totalCharacters -= buffer.Length;
            throw new InvalidDataException("The editor snapshot transfer is too large.");
        }
        buffer.Append(chunk);
        _totalCharacters += chunk.Length;
    }

    public JsonNode Commit(JsonNode? payload)
    {
        var transferId = RequiredTransferId(payload);
        if (!_transfers.Remove(transferId, out var buffer))
        {
            throw new InvalidDataException("The editor snapshot transfer is unknown.");
        }
        _totalCharacters -= buffer.Length;
        return JsonNode.Parse(buffer.ToString())
            ?? throw new InvalidDataException("The editor snapshot transfer is empty.");
    }

    private static string RequiredTransferId(JsonNode? payload)
        => (payload as JsonObject)?["transferId"]?.GetValue<string>() is { Length: > 0 } transferId
            ? transferId
            : throw new InvalidDataException("The editor transfer identifier is missing.");
}
