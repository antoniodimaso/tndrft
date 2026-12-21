using System.Collections.Immutable;
using System.Text.Json;
using tndrft.Kernel;

namespace tndrft.Plugin.Dictionary;

public static class DictionaryEditorProtocol
{
    public const int ContractVersion = 1;
    public static PluginMessageId EntryActivated { get; } = PluginMessageId.Parse("entryActivated");
    public static PluginMessageId EntriesRequested { get; } = PluginMessageId.Parse("entriesRequested");
    public static PluginMessageId DefinitionsChanged { get; } = PluginMessageId.Parse("definitionsChanged");
    public static PluginMessageId SetEntries { get; } = PluginMessageId.Parse("setEntries");
    public static PluginMessageId FocusDefinition { get; } = PluginMessageId.Parse("focusDefinition");

    public static PluginPayload Encode<T>(T message)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(message, SerializerOptions));

    public static bool TryDecode<T>(PluginPayload payload, out T? message)
    {
        try
        {
            message = payload.Deserialize<T>(SerializerOptions);
            return message is not null;
        }
        catch (JsonException)
        {
            message = default;
            return false;
        }
    }

    private static JsonSerializerOptions SerializerOptions { get; } = new(JsonSerializerDefaults.Web);
}

public sealed record DictionaryEntryActivated(Guid BlockId, Guid PageId);
public sealed record DictionaryEntriesRequested(Guid PageId);
public sealed record DictionaryDefinitionChanged(Guid BlockId, string Term, string Content);
public sealed record DictionaryDefinitionsChanged(
    Guid PageId,
    ImmutableArray<DictionaryDefinitionChanged> Definitions);
public sealed record DictionaryEditorEntry(Guid BlockId, string Term);
public sealed record DictionarySetEntries(ImmutableArray<DictionaryEditorEntry> Entries);
public sealed record DictionaryFocusDefinition(Guid BlockId, Guid PageId);
