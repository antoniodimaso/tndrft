using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using MERD.Avalonia.Docking;

namespace MERD.Avalonia.Controls;

internal sealed partial class FixedPanelTabHost : UserControl
{
    private string? _reportedPanelId;

    public static readonly StyledProperty<object?> PanelContentProperty =
        AvaloniaProperty.Register<FixedPanelTabHost, object?>(nameof(PanelContent));

    public FixedPanelTabHost() => InitializeComponent();

    public object? PanelContent
    {
        get => GetValue(PanelContentProperty);
        set => SetValue(PanelContentProperty, value);
    }

    internal ObservableCollection<FixedPanelTab> Panels { get; } = [];
    internal string? SelectedPanelId => (PanelTabs.SelectedItem as FixedPanelTab)?.Id;
    internal WorkspacePanelHeader Header => PanelHeader;

    internal event EventHandler<FixedPanelSelectionChangedEventArgs>? PanelSelectionChanged;

    internal void AddPanel(FixedPanelTab panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (Panels.Any(candidate => string.Equals(candidate.Id, panel.Id, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Fixed panel '{panel.Id}' is already registered.");
        Panels.Add(panel);
    }

    internal void SelectPanel(string panelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        PanelTabs.SelectedItem = Panels.SingleOrDefault(
            panel => string.Equals(panel.Id, panelId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Fixed panel '{panelId}' is not registered.");
        PublishSelection(panelId);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PanelTabs.SelectedItem is FixedPanelTab panel)
            PublishSelection(panel.Id);
    }

    private void PublishSelection(string panelId)
    {
        if (string.Equals(_reportedPanelId, panelId, StringComparison.Ordinal)) return;
        _reportedPanelId = panelId;
        PanelSelectionChanged?.Invoke(this, new FixedPanelSelectionChangedEventArgs(panelId));
    }
}

internal sealed record FixedPanelTab
{
    public FixedPanelTab(string id, string title, Control? headerAction = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Id = id;
        Title = title;
        HeaderAction = headerAction;
    }

    public string Id { get; }
    public string Title { get; }
    public Control? HeaderAction { get; }
}

internal sealed class FixedPanelSelectionChangedEventArgs(string panelId) : EventArgs
{
    public string PanelId { get; } = panelId;
}
