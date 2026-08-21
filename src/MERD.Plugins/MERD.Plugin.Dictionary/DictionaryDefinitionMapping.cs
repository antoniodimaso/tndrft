using System.Text.Json.Nodes;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Dictionary;

internal static class DictionaryDefinitionMapping
{
    public static PluginPayload ToEditor(PluginContentValue content)
    {
        var term = content.Data["term"]?.GetValue<string>() ?? content.Fallback?.Label ?? "Definition";
        var node = new JsonObject
        {
            ["type"] = "definitionBlock",
            ["attrs"] = new JsonObject { ["blockId"] = content.Id.ToString("D"), ["term"] = term },
            ["content"] = content.Data["blocks"]?.DeepClone() ?? new JsonArray()
        };
        return PluginPayload.FromJsonObject(node);
    }

    public static PluginContentValue FromEditor(PluginPayload editorNode)
    {
        var node = editorNode.ToJsonObject();
        var attrs = node["attrs"] as JsonObject;
        var term = attrs?["term"]?.GetValue<string>()?.Trim() ?? "Definition";
        var blocks = node["content"]?.DeepClone() as JsonArray ?? [];
        var payload = PluginPayload.FromJsonObject(new JsonObject { ["term"] = term, ["blocks"] = blocks });
        return new PluginContentValue(Guid.Empty, payload, [], new PluginFallback(term), null);
    }
}
