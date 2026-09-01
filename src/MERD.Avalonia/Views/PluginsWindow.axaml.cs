using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using MERD.Application.Abstractions;
using MERD.Avalonia.Controls;
using MERD.Avalonia.Docking;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;

namespace MERD.Avalonia.Views;

public sealed partial class PluginsWindow : FixedPanelHostWindow
{
    private const string InstalledPanelId = "installed";
    private readonly IPluginCatalog _catalog;
    private readonly IErrorHandler _errors;
    private readonly IMessageService _messages;
    private readonly Action? _onLoadOrderChanged;
    private bool _rebuilding;

    public PluginsWindow(
        IPluginCatalog catalog,
        IErrorHandler errors,
        IMessageService messages,
        Action? onLoadOrderChanged = null)
    {
        _catalog = catalog;
        _errors = errors;
        _messages = messages;
        _onLoadOrderChanged = onLoadOrderChanged;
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
            PluginRows.Children.Clear();
            foreach (var entry in _catalog.Entries)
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
                    ColumnDefinitions = ColumnDefinitions.Parse("70,*,100,170,100,140"),
                    Margin = new Thickness(8, 7)
                };
                row.Tag = entry.Metadata.Id;
                row.Children.Add(enabled);
                row.Children.Add(Cell(entry.Metadata.Name, 1));
                row.Children.Add(Cell(entry.Origin.ToString(), 2));
                row.Children.Add(Cell(entry.Metadata.Author, 3));
                row.Children.Add(Cell(entry.Metadata.Version.ToString(), 4));
                row.Children.Add(CreateLoadOrderControl(entry.Metadata.Id, entry.LoadOrder));
                DragDrop.SetAllowDrop(row, true);
                DragDrop.AddDragOverHandler(row, OnRowDragOver);
                DragDrop.AddDropHandler(row, OnRowDrop);
                row.PointerPressed += OnRowPointerPressed;
                ToolTip.SetTip(row, entry.Diagnostic ?? $"State: {entry.State}");
                PluginRows.Children.Add(row);
                PluginRows.Children.Add(new Separator());
            }

            if (_catalog.Entries.Count == 0)
            {
                PluginRows.Children.Add(new TextBlock
                {
                    Text = "No plug-ins found.",
                    Margin = new Thickness(12),
                    Foreground = UiThemeService.GetBrush("MutedTextBrush")
                });
            }
            RestartMessage.IsVisible = _catalog.Entries.Any(entry => entry.RestartRequired);
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private static TextBlock Cell(string text, int column)
    {
        var cell = new TextBlock { Text = text, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
        Grid.SetColumn(cell, column);
        return cell;
    }

    private StackPanel CreateLoadOrderControl(string pluginId, int loadOrder)
    {
        var up = new Button
        {
            Content = "↑",
            Tag = pluginId,
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            IsEnabled = loadOrder > 1
        };
        ToolTip.SetTip(up, "Move plug-in up");
        up.Click += async (_, _) => await MoveByAsync(pluginId, -1);

        var down = new Button
        {
            Content = "↓",
            Tag = pluginId,
            Width = 28,
            Height = 26,
            Padding = new Thickness(0),
            IsEnabled = loadOrder < _catalog.Entries.Count
        };
        ToolTip.SetTip(down, "Move plug-in down");
        down.Click += async (_, _) => await MoveByAsync(pluginId, 1);

        var buttons = new StackPanel
        {
            Orientation = global::Avalonia.Layout.Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
        };
        buttons.Children.Add(new TextBlock
        {
            Text = loadOrder.ToString(CultureInfo.InvariantCulture),
            Width = 32,
            TextAlignment = global::Avalonia.Media.TextAlignment.Center,
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
        });
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        Grid.SetColumn(buttons, 5);
        return buttons;
    }

    private async void OnRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Grid row
            || _rebuilding
            || row.Tag is not string pluginId
            || !e.GetCurrentPoint(row).Properties.IsLeftButtonPressed
            || e.Source is Button
            || e.Source is CheckBox)
        {
            return;
        }

        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(pluginId));
            await DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Move);
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            _errors.Report(exception, $"reorder plug-in '{pluginId}'", notifyUser: false);
        }
    }

    private void OnRowDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Grid { Tag: string targetId }
            || e.DataTransfer.TryGetText() is not string sourceId
            || string.Equals(sourceId, targetId, StringComparison.Ordinal))
        {
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private async void OnRowDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Grid { Tag: string targetId }
            || e.DataTransfer.TryGetText() is not string sourceId
            || string.Equals(sourceId, targetId, StringComparison.Ordinal))
        {
            return;
        }

        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
        await MoveBeforeAsync(sourceId, targetId);
    }

    private async Task MoveByAsync(string pluginId, int offset)
    {
        var orderedIds = _catalog.Entries.Select(entry => entry.Metadata.Id).ToList();
        var currentIndex = orderedIds.IndexOf(pluginId);
        var targetIndex = currentIndex + offset;
        if (currentIndex < 0 || targetIndex < 0 || targetIndex >= orderedIds.Count) return;

        (orderedIds[currentIndex], orderedIds[targetIndex]) =
            (orderedIds[targetIndex], orderedIds[currentIndex]);
        await ApplyLoadOrderAsync(orderedIds);
    }

    private async Task MoveBeforeAsync(string sourceId, string targetId)
    {
        var orderedIds = _catalog.Entries.Select(entry => entry.Metadata.Id).ToList();
        var sourceIndex = orderedIds.IndexOf(sourceId);
        var targetIndex = orderedIds.IndexOf(targetId);
        if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex) return;

        orderedIds.RemoveAt(sourceIndex);
        targetIndex = orderedIds.IndexOf(targetId);
        orderedIds.Insert(targetIndex, sourceId);
        await ApplyLoadOrderAsync(orderedIds);
    }

    private async Task ApplyLoadOrderAsync(IReadOnlyList<string> orderedIds)
    {
        try
        {
            await _catalog.SetLoadOrderAsync(orderedIds);
            _onLoadOrderChanged?.Invoke();
            RebuildRows();
        }
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            _errors.Report(exception, "save plug-in load order");
            RebuildRows();
        }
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
