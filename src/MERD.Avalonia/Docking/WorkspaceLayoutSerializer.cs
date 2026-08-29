using System.Text.Json;

namespace MERD.Avalonia.Docking;

public sealed class WorkspaceLayoutSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        PropertyNameCaseInsensitive = true
    };

    public static string Serialize(WorkspaceLayoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Validate(state);
        return JsonSerializer.Serialize(state, JsonOptions);
    }

    public static bool TryDeserialize(string json, out WorkspaceLayoutState? state)
    {
        state = null;
        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (ContainsLegacyWorkspaceProperty(document.RootElement)) return false;
            var candidate = JsonSerializer.Deserialize<WorkspaceLayoutState>(json, JsonOptions);
            if (candidate is null || candidate.SchemaVersion != WorkspaceLayoutState.CurrentSchemaVersion)
            {
                return false;
            }

            Validate(candidate);
            state = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static bool ContainsLegacyWorkspaceProperty(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals("floatingWindows", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("documentDock", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("splitToWindow", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (ContainsLegacyWorkspaceProperty(property.Value)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (ContainsLegacyWorkspaceProperty(item)) return true;
            }
        }
        return false;
    }

    private static void Validate(WorkspaceLayoutState state)
    {
        if (state.SchemaVersion != WorkspaceLayoutState.CurrentSchemaVersion)
        {
            throw new InvalidDataException("Unsupported workspace layout schema version.");
        }

        var panels = state.Panels
            .Select(panel => panel.PanelId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .ToArray();
        if (panels.Length != state.Panels.Length
            || panels.Distinct(StringComparer.Ordinal).Count() != panels.Length)
        {
            throw new InvalidDataException("Workspace panels must have unique identifiers.");
        }

        var knownPanels = panels.ToHashSet(StringComparer.Ordinal);
        var referencedPanels = new HashSet<string>(StringComparer.Ordinal);
        ValidateNode(state.Root, knownPanels, referencedPanels);
    }

    private static void ValidateNode(
        WorkspaceLayoutNode node,
        ISet<string> panels,
        ISet<string> referencedPanels)
    {
        if (string.IsNullOrWhiteSpace(node.NodeId) || !double.IsFinite(node.Proportion) || node.Proportion <= 0)
        {
            throw new InvalidDataException("Workspace layout node is invalid.");
        }

        switch (node)
        {
            case WorkspaceSplitNode split:
                if (split.Children.IsDefaultOrEmpty)
                {
                    throw new InvalidDataException("Workspace splits must contain children.");
                }
                foreach (var child in split.Children) ValidateNode(child, panels, referencedPanels);
                break;
            case WorkspacePanelGroupNode tabs:
                if (tabs.PanelIds.IsDefaultOrEmpty
                    || tabs.PanelIds.Any(id => !panels.Contains(id))
                    || tabs.PanelIds.Distinct(StringComparer.Ordinal).Count() != tabs.PanelIds.Length
                    || (tabs.ActivePanelId is not null && !tabs.PanelIds.Contains(tabs.ActivePanelId, StringComparer.Ordinal))
                    || tabs.PanelIds.Any(id => !referencedPanels.Add(id)))
                {
                    throw new InvalidDataException("Workspace tab group is invalid.");
                }
                break;
            default:
                throw new InvalidDataException("Unknown workspace layout node.");
        }
    }

}
