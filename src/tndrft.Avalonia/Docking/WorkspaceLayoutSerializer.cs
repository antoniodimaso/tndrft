using System.Collections.Immutable;
using System.Text.Json;

namespace tndrft.Avalonia.Docking;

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
            if (candidate is null)
            {
                return false;
            }

            candidate = candidate.SchemaVersion switch
            {
                // Schemas 6 and 7 already used the generic split/group tree.
                // Schema 8 adds the expanded proportion used by collapsible panels;
                // absent values are reconstructed from the registered descriptor.
                6 or 7 or 8 or 9 => MigrateLegacyEdgeBands(candidate),
                WorkspaceLayoutState.CurrentSchemaVersion => candidate,
                _ => null
            };
            if (candidate is null) return false;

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

    private static WorkspaceLayoutState MigrateLegacyEdgeBands(WorkspaceLayoutState state)
        => state with
        {
            SchemaVersion = WorkspaceLayoutState.CurrentSchemaVersion,
            Panels = state.Panels
                .Select(panel => panel.Capabilities.HasFlag(
                        WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                    ? panel with
                    {
                        LastDockedPlacement = panel.LastDockedPlacement == WorkspaceDockPlacement.Bottom
                            ? WorkspaceDockPlacement.Bottom
                            : WorkspaceDockPlacement.Top
                    }
                    : panel)
                .ToImmutableArray()
        };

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
        foreach (var panel in state.Panels)
        {
            if (!double.IsFinite(panel.Proportion)
                || panel.Proportion <= 0
                || !double.IsFinite(panel.ExpandedProportion)
                || panel.ExpandedProportion < 0)
            {
                throw new InvalidDataException("Workspace panel expanded proportion is invalid.");
            }
            if (panel.RestoreSlot is not { } slot) continue;
            if (string.IsNullOrWhiteSpace(slot.GroupId)
                || (slot.AdjacentNodeId is { } adjacent && string.IsNullOrWhiteSpace(adjacent))
                || slot.TabIndex < 0
                || slot.Placement is not (WorkspaceDockPlacement.Left
                    or WorkspaceDockPlacement.Right
                    or WorkspaceDockPlacement.Top
                    or WorkspaceDockPlacement.Bottom
                    or WorkspaceDockPlacement.Center)
                || !double.IsFinite(slot.Proportion)
                || slot.Proportion <= 0
                || !double.IsFinite(slot.Width)
                || slot.Width <= 0
                || !double.IsFinite(slot.Height)
                || slot.Height <= 0
                || (slot.SiblingPanelId is { } sibling
                    && (!knownPanels.Contains(sibling)
                        || string.Equals(sibling, panel.PanelId, StringComparison.Ordinal))))
            {
                throw new InvalidDataException("Workspace panel restore slot is invalid.");
            }
        }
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
