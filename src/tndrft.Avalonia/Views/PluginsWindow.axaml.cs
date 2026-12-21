using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Controls;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Contracts;

namespace tndrft.Avalonia.Views;

public sealed partial class PluginsWindow : FixedPanelHostWindow
{
    private const string InstalledPanelId = "installed";
    private readonly IPluginCatalog _catalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private bool _rebuilding;
    private string? _selectedPluginId;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public PluginsWindow(
        IPluginCatalog catalog,
        IErrorHandler errors,
        IMessageService messages)
    {
        _catalog = catalog;
        _errors = errors;
        _messages = messages;
        _searchTimer.Tick += OnSearchTimerTick;
        Closed += (_, _) => _searchTimer.Stop();
        InitializeComponent();
        var content = PanelContent
            ?? throw new PanelHostingContractException("Plug-in management panel content is not configured.");
        PanelHost.AddPanel(new PanelRegistration(
            new PanelInstance(
                new PanelDefinition(InstalledPanelId, "Installed plug-ins"),
                content,
                PanelLifetime.External),
            PanelHostingPolicy.Fixed()));
        PanelHost.SelectPanel(InstalledPanelId);
        RebuildRows();
    }

    private void RebuildRows()
    {
        _rebuilding = true;
        try
        {
            PluginRows.Items.Clear();
            foreach (var entry in FilterEntries(_catalog.Entries, SearchBox.Text))
            {
                var enabled = new CheckBox
                {
                    IsChecked = entry.ConfiguredEnabled,
                    Tag = entry.Metadata.Id,
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                };
                enabled.IsCheckedChanged += OnEnabledChanged;

                var row = new Grid
                {
                    ColumnDefinitions = ColumnDefinitions.Parse("60,*,90,125,70")
                };
                row.Classes.Add("plugin-details-row");
                row.Tag = entry.Metadata.Id;
                var enabledCell = new Border { Child = enabled };
                enabledCell.Classes.Add("plugin-details-cell");
                row.Children.Add(enabledCell);
                row.Children.Add(Cell(entry.Metadata.Name, 1));
                row.Children.Add(Cell(entry.Origin.ToString(), 2));
                row.Children.Add(Cell(entry.Metadata.Author, 3));
                row.Children.Add(Cell(entry.Metadata.Version.ToString(), 4, isLast: true));
                PluginRows.Items.Add(row);
                if (entry.Metadata.Id == _selectedPluginId) PluginRows.SelectedItem = row;
            }

            if (PluginRows.SelectedItem is null && PluginRows.ItemCount > 0)
                PluginRows.SelectedIndex = 0;
            UpdateSelectedDetails();
            RestartMessage.IsVisible = _catalog.Entries.Any(entry => entry.RestartRequired);
        }
        finally
        {
            _rebuilding = false;
        }
    }

    internal static IEnumerable<PluginCatalogEntry> FilterEntries(
        IReadOnlyList<PluginCatalogEntry> entries, string? query)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (string.IsNullOrWhiteSpace(query)) return entries;
        var term = query.Trim();
        return entries.Where(entry =>
            entry.Metadata.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
            entry.Metadata.Id.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnSearchTimerTick(object? sender, EventArgs e)
    {
        _searchTimer.Stop();
        RebuildRows();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_rebuilding) return;
        _selectedPluginId = (PluginRows.SelectedItem as Grid)?.Tag as string;
        UpdateSelectedDetails();
    }

    private void UpdateSelectedDetails()
    {
        var entry = _catalog.Entries.FirstOrDefault(item => item.Metadata.Id ==
            ((PluginRows.SelectedItem as Grid)?.Tag as string));
        _selectedPluginId = entry?.Metadata.Id;
        SelectedPluginState.Text = entry is null
            ? "No plug-in selected"
            : $"{entry.Metadata.Name} · {entry.State} · {entry.Origin}";
        SelectedPluginSource.Text = entry?.PackagePath ?? string.Empty;
        SelectedPluginDiagnostic.Text = entry?.Diagnostic ?? (entry is null ? string.Empty :
            $"{entry.Metadata.Author} · version {entry.Metadata.Version}");
    }

    private static Border Cell(string text, int column, bool isLast = false)
    {
        var cell = new Border
        {
            Child = new TextBlock
            {
                Text = text,
                VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis
            }
        };
        cell.Classes.Add("plugin-details-cell");
        if (isLast) cell.Classes.Add("last");
        Grid.SetColumn(cell, column);
        return cell;
    }

    private async void OnEnabledChanged(object? sender, RoutedEventArgs e)
    {
        if (_rebuilding || sender is not CheckBox { Tag: string pluginId, IsChecked: bool enabled }) return;
        try
        {
            var entry = _catalog.Entries.First(item => item.Metadata.Id == pluginId);
            if (enabled && entry.Origin == PluginOrigin.External && !entry.ConfiguredEnabled)
            {
                var trusted = await _messages.ConfirmAsync(
                    $"Enable '{entry.Metadata.Name}'?\n\n{entry.PackagePath}\n\nThis code runs with your user permissions. Continue only if you trust its source.",
                    "Trust plug-in");
                if (!trusted)
                {
                    RebuildRows();
                    return;
                }
            }
            await _catalog.SetEnabledAsync(pluginId, enabled);
            RebuildRows();
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            _errors.Report(exception, $"save setting for plug-in '{pluginId}'");
            RebuildRows();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
