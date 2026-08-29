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

        ValidateNode(state.Root, panels.ToHashSet(StringComparer.Ordinal));
        foreach (var window in state.FloatingWindows)
        {
            ValidateNode(window.Layout, panels.ToHashSet(StringComparer.Ordinal));
            if (!IsValidDimension(window.Width) || !IsValidDimension(window.Height)
                || !double.IsFinite(window.X) || !double.IsFinite(window.Y))
            {
                throw new InvalidDataException("Workspace floating window bounds are invalid.");
            }
        }
    }

    private static void ValidateNode(WorkspaceLayoutNode node, ISet<string> panels)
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
                foreach (var child in split.Children) ValidateNode(child, panels);
                break;
            case WorkspaceTabGroupNode tabs:
                if (tabs.PanelIds.IsDefaultOrEmpty
                    || tabs.PanelIds.Any(id => !panels.Contains(id))
                    || tabs.PanelIds.Distinct(StringComparer.Ordinal).Count() != tabs.PanelIds.Length
                    || (tabs.ActivePanelId is not null && !tabs.PanelIds.Contains(tabs.ActivePanelId, StringComparer.Ordinal)))
                {
                    throw new InvalidDataException("Workspace tab group is invalid.");
                }
                break;
            default:
                throw new InvalidDataException("Unknown workspace layout node.");
        }
    }

    private static bool IsValidDimension(double value)
        => double.IsFinite(value) && value >= 80 && value <= 10000;
}
