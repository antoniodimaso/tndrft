using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using tndrft.Avalonia.Docking;

namespace tndrft.Avalonia.Controls;

internal sealed partial class FixedPanelTabHost : UserControl
{
    private string? _reportedPanelId;

    public static readonly DirectProperty<FixedPanelTabHost, Control?> SelectedPanelContentProperty =
        AvaloniaProperty.RegisterDirect<FixedPanelTabHost, Control?>(
            nameof(SelectedPanelContent), host => host.SelectedPanelContent);

    private Control? _selectedPanelContent;

    public FixedPanelTabHost() => InitializeComponent();

    public Control? SelectedPanelContent
    {
        get => _selectedPanelContent;
        private set => SetAndRaise(SelectedPanelContentProperty, ref _selectedPanelContent, value);
    }

    internal ObservableCollection<PanelRegistration> Panels { get; } = [];
    internal string? SelectedPanelId
        => (PanelTabs.SelectedItem as PanelRegistration)?.Instance.Definition.Id;
    internal PanelHeader Header => PanelHeader;

    internal event EventHandler<FixedPanelSelectionChangedEventArgs>? PanelSelectionChanged;

    internal void AddPanel(PanelRegistration panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        if (panel.Policy.Mode != PanelHostingMode.FixedTabSlot)
            throw new PanelHostingContractException("Fixed panel hosts accept only fixed-slot policies.");
        var panelId = panel.Instance.Definition.Id;
        if (Panels.Any(candidate => string.Equals(
                candidate.Instance.Definition.Id,
                panelId,
                StringComparison.Ordinal)))
            throw new InvalidOperationException($"Fixed panel '{panelId}' is already registered.");
        Panels.Add(panel);
    }

    internal void SelectPanel(string panelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        var panel = Panels.SingleOrDefault(
            panel => string.Equals(panel.Instance.Definition.Id, panelId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Fixed panel '{panelId}' is not registered.");
        SelectedPanelContent = panel.Instance.Content;
        PanelTabs.SelectedItem = panel;
        PublishSelection(panelId);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (PanelTabs.SelectedItem is PanelRegistration panel)
        {
            SelectedPanelContent = panel.Instance.Content;
            PublishSelection(panel.Instance.Definition.Id);
        }
    }

    private void PublishSelection(string panelId)
    {
        if (string.Equals(_reportedPanelId, panelId, StringComparison.Ordinal)) return;
        _reportedPanelId = panelId;
        PanelSelectionChanged?.Invoke(this, new FixedPanelSelectionChangedEventArgs(panelId));
    }
}

internal sealed class FixedPanelSelectionChangedEventArgs(string panelId) : EventArgs
{
    public string PanelId { get; } = panelId;
}
