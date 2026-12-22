using System.Collections.Immutable;
using Avalonia.Controls;

namespace tndrft.Avalonia.Docking;

public enum PanelHostingMode
{
    Workspace,
    FixedTabSlot
}

[Flags]
public enum WorkspacePanelCapabilities
{
    None = 0,
    CanMove = 1 << 0,
    CanHide = 1 << 1,
    CanClose = 1 << 2,
    CanJoinTabGroup = 1 << 3,
    CanCollapseContent = 1 << 4,
    IsRequired = 1 << 5,
    IsWorkspaceEdgeBand = 1 << 6
}

public sealed record PanelDefinition
{
    public PanelDefinition(string id, string title, double minimumWidth = 160, double minimumHeight = 120)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (!double.IsFinite(minimumWidth) || minimumWidth <= 0)
            throw new PanelHostingContractException("Panel minimum width must be finite and positive.");
        if (!double.IsFinite(minimumHeight) || minimumHeight <= 0)
            throw new PanelHostingContractException("Panel minimum height must be finite and positive.");

        Id = id;
        Title = title;
        MinimumWidth = minimumWidth;
        MinimumHeight = minimumHeight;
    }

    public string Id { get; }
    public string Title { get; }
    public double MinimumWidth { get; }
    public double MinimumHeight { get; }
}

public sealed record PanelHostingPolicy
{
    private static readonly ImmutableArray<WorkspaceDockPlacement> FixedPlacements =
        [WorkspaceDockPlacement.Center];

    public PanelHostingPolicy(
        PanelHostingMode mode,
        WorkspaceDockPlacement defaultPlacement,
        IEnumerable<WorkspaceDockPlacement> allowedPlacements,
        WorkspacePanelCapabilities capabilities,
        double defaultProportion = 1)
    {
        ArgumentNullException.ThrowIfNull(allowedPlacements);
        var placements = allowedPlacements.Distinct().ToImmutableArray();
        if (placements.IsDefaultOrEmpty || !placements.Contains(defaultPlacement))
            throw new PanelHostingContractException("The default placement must be allowed by the hosting policy.");
        if (!double.IsFinite(defaultProportion) || defaultProportion <= 0)
            throw new PanelHostingContractException("Panel default proportion must be finite and positive.");
        if (mode == PanelHostingMode.FixedTabSlot && capabilities != WorkspacePanelCapabilities.None)
            throw new PanelHostingContractException("Fixed panel policies cannot grant workspace capabilities.");
        if (capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            && (mode != PanelHostingMode.Workspace
                || placements.Any(placement => placement is not (WorkspaceDockPlacement.Left
                    or WorkspaceDockPlacement.Right
                    or WorkspaceDockPlacement.Top
                    or WorkspaceDockPlacement.Bottom))))
        {
            throw new PanelHostingContractException(
                "Workspace edge-band panels can only use workspace edge placements.");
        }

        Mode = mode;
        DefaultPlacement = defaultPlacement;
        AllowedPlacements = placements;
        Capabilities = capabilities;
        DefaultProportion = defaultProportion;
    }

    public PanelHostingMode Mode { get; }
    public WorkspaceDockPlacement DefaultPlacement { get; }
    public ImmutableArray<WorkspaceDockPlacement> AllowedPlacements { get; }
    public WorkspacePanelCapabilities Capabilities { get; }
    public double DefaultProportion { get; }

    public WorkspacePanelCapabilities EffectiveCapabilities(WorkspacePanelCapabilities hostCapabilities)
        => Capabilities & hostCapabilities;

    internal bool AllowsMoveTo(WorkspaceDockPlacement placement)
        => Mode == PanelHostingMode.Workspace
            && Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove)
            && AllowedPlacements.Contains(placement)
            && (placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right
                    or WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom
                || placement == WorkspaceDockPlacement.Center
                    && Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup));

    public static PanelHostingPolicy Fixed()
        => new(
            PanelHostingMode.FixedTabSlot,
            WorkspaceDockPlacement.Center,
            FixedPlacements,
            WorkspacePanelCapabilities.None);
}

public sealed class PanelInstance
{
    public PanelInstance(
        PanelDefinition definition,
        Control content,
        IDisposable lifetime,
        Control? headerAction = null)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Content = content ?? throw new ArgumentNullException(nameof(content));
        Lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
        HeaderAction = headerAction;
    }

    public PanelDefinition Definition { get; }
    public Control Content { get; }
    public IDisposable Lifetime { get; }
    public Control? HeaderAction { get; }
}

public sealed record PanelRegistration
{
    public PanelRegistration(PanelInstance instance, PanelHostingPolicy policy)
    {
        Instance = instance ?? throw new ArgumentNullException(nameof(instance));
        Policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    public PanelInstance Instance { get; }
    public PanelHostingPolicy Policy { get; }

    public string PanelId => Instance.Definition.Id;
    public string Title => Instance.Definition.Title;
    public double MinWidth => Instance.Definition.MinimumWidth;
    public double MinHeight => Instance.Definition.MinimumHeight;
    public WorkspaceDockPlacement DefaultPlacement => Policy.DefaultPlacement;
    public double Proportion => Policy.DefaultProportion;
    public WorkspacePanelCapabilities Capabilities => Policy.Capabilities;
}

public sealed class PanelHostingContractException : InvalidOperationException
{
    public PanelHostingContractException(string message) : base(message) { }
}

public static class PanelLifetime
{
    public static IDisposable External { get; } = new ExternalLifetime();

    private sealed class ExternalLifetime : IDisposable
    {
        public void Dispose() { }
    }
}
