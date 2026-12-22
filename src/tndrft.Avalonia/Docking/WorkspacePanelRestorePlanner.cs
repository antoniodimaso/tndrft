namespace tndrft.Avalonia.Docking;

internal abstract record PanelRestorePlan(WorkspaceDockPlacement Placement)
{
    internal sealed record Join(string GroupId, int TabIndex, WorkspaceDockPlacement Placement)
        : PanelRestorePlan(Placement);

    internal sealed record Split(string GroupId, string TargetNodeId, WorkspaceDockPlacement Edge,
        double Proportion, WorkspaceDockPlacement Placement) : PanelRestorePlan(Placement);
}

internal static class WorkspacePanelRestorePlanner
{
    internal static WorkspacePanelRestoreSlot? Capture(
        WorkspaceLayoutNode root, WorkspaceLayoutState layout, string panelId,
        WorkspaceDockPlacement placement, double width, double height)
    {
        var location = FindGroup(root, group => group.PanelIds.Contains(panelId));
        if (location is null) return null;

        var (group, parent, index) = location;
        int tabIndex = group.PanelIds.IndexOf(panelId);
        foreach (int reserved in HiddenTabIndexes(root, layout, group.NodeId))
        {
            if (reserved > tabIndex) break;
            tabIndex++;
        }

        // Use the split that actually owns the group. A tab can be designated Center
        // while its group lives inside a horizontal or vertical split.
        if (parent is null)
            return new WorkspacePanelRestoreSlot(group.NodeId, tabIndex, placement, group.Proportion, width, height);

        bool after = index > 0;
        var neighbor = parent.Children[after ? index - 1 : index + 1];
        var sibling = FindGroup(neighbor, _ => true)?.Group.PanelIds[0];
        var edge = (parent.Orientation, after) switch
        {
            (WorkspaceDockOrientation.Horizontal, true) => WorkspaceDockPlacement.Right,
            (WorkspaceDockOrientation.Horizontal, false) => WorkspaceDockPlacement.Left,
            (WorkspaceDockOrientation.Vertical, true) => WorkspaceDockPlacement.Bottom,
            _ => WorkspaceDockPlacement.Top
        };
        return new WorkspacePanelRestoreSlot(group.NodeId, tabIndex, edge, group.Proportion,
            width, height, sibling, after, neighbor.NodeId);
    }

    internal static PanelRestorePlan Plan(
        WorkspaceLayoutNode root, WorkspaceLayoutState layout, WorkspacePanelLayoutRecord panel,
        Func<WorkspacePanelGroupNode, bool> canJoin)
    {
        var slot = panel.RestoreSlot;
        var placement = panel.LastDockedPlacement;
        if (slot is not null)
        {
            var group = FindGroup(root, group => group.NodeId == slot.GroupId)?.Group;
            if (group is not null)
            {
                if (!canJoin(group))
                    throw new PanelHostingContractException($"Workspace group '{group.NodeId}' cannot accept a restored tab.");
                int hiddenBefore = HiddenTabIndexes(root, layout, group.NodeId).Count(index => index < slot.TabIndex);
                int position = Math.Clamp(slot.TabIndex - hiddenBefore, 0, group.PanelIds.Length);
                return new PanelRestorePlan.Join(group.NodeId, position, placement);
            }

            if (slot.Placement != WorkspaceDockPlacement.Center)
            {
                var neighbor = FindSavedNeighbor(root, slot);
                var edge = slot.Placement is WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom
                    ? slot.InsertAfterSibling ? WorkspaceDockPlacement.Bottom : WorkspaceDockPlacement.Top
                    : slot.InsertAfterSibling ? WorkspaceDockPlacement.Right : WorkspaceDockPlacement.Left;
                // A former neighbor may itself be hidden or removed. In that case the
                // saved group still opens at its recorded edge of the current workspace.
                return new PanelRestorePlan.Split(slot.GroupId, neighbor?.NodeId ?? root.NodeId,
                    neighbor is null ? slot.Placement : edge, slot.Proportion, placement);
            }
        }

        var workspaceGroup = FindGroup(root, canJoin)?.Group;
        if (placement == WorkspaceDockPlacement.Center)
        {
            if (workspaceGroup is null)
                throw new PanelHostingContractException("The workspace has no compatible panel group.");
            return new PanelRestorePlan.Join(workspaceGroup.NodeId, workspaceGroup.PanelIds.Length, placement);
        }

        return new PanelRestorePlan.Split(slot?.GroupId ?? $"tndrft.workspace.group.{panel.PanelId}",
            workspaceGroup?.NodeId ?? root.NodeId, placement, slot?.Proportion ?? panel.Proportion, placement);
    }

    private static WorkspaceLayoutNode? FindSavedNeighbor(WorkspaceLayoutNode root, WorkspacePanelRestoreSlot slot)
    {
        if (slot.SiblingPanelId is not { } siblingId) return null;
        if (slot.AdjacentNodeId is { } nodeId && FindAdjacentNode(root, nodeId, siblingId) is { } adjacent)
            return adjacent;
        return FindGroup(root, group => group.PanelIds.Contains(siblingId))?.Group;
    }

    private static WorkspaceLayoutNode? FindAdjacentNode(WorkspaceLayoutNode node, string nodeId, string anchorPanelId)
    {
        if (node.NodeId == nodeId && FindGroup(node, group => group.PanelIds.Contains(anchorPanelId)) is not null)
            return node;
        if (node is WorkspaceSplitNode split)
        {
            foreach (var child in split.Children)
                if (FindAdjacentNode(child, nodeId, anchorPanelId) is { } match) return match;
        }
        return null;
    }

    private static IEnumerable<int> HiddenTabIndexes(WorkspaceLayoutNode root, WorkspaceLayoutState layout, string groupId)
        => layout.Panels.Where(panel => panel.RestoreSlot?.GroupId == groupId
                && FindGroup(root, group => group.PanelIds.Contains(panel.PanelId)) is null)
            .Select(panel => panel.RestoreSlot!.TabIndex).Distinct().Order();

    private static GroupLocation? FindGroup(WorkspaceLayoutNode node, Func<WorkspacePanelGroupNode, bool> matches,
        WorkspaceSplitNode? parent = null, int index = 0)
    {
        if (node is WorkspacePanelGroupNode group)
            return matches(group) ? new GroupLocation(group, parent, index) : null;

        if (node is WorkspaceSplitNode split)
        {
            for (int child = 0; child < split.Children.Length; child++)
            {
                if (FindGroup(split.Children[child], matches, split, child) is { } location) return location;
            }
        }
        return null;
    }

    private sealed record GroupLocation(WorkspacePanelGroupNode Group, WorkspaceSplitNode? Parent, int Index);
}
